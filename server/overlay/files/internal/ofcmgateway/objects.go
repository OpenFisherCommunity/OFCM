package ofcmgateway

import (
	"bytes"
	"context"
	"crypto/sha256"
	"encoding/json"
	"errors"
	"fmt"
	"strings"

	"rf4server/internal/ofcmmod"
)

const (
	objectCapability  = "content.objects"
	objectStatePrefix = "@object/v1/"
)

// A pack entitlement is a single, non-transferable object per bound player.
// These actions never create fake item_def rows or pass arbitrary fields into
// the native use dispatcher. New gameplay effects require a trusted handler.
type objectAction struct {
	ObjectID string `json:"objectId"`
	Action   string `json:"action"`
}

func (s *RPCService) actOnObject(ctx context.Context, caller RPCContext, value json.RawMessage) (json.RawMessage, error) {
	var req objectAction
	decoder := json.NewDecoder(bytes.NewReader(value))
	decoder.DisallowUnknownFields()
	if decoder.Decode(&req) != nil || requireJSONEOF(decoder) != nil ||
		req.Action == "" || req.ObjectID == "" || len(req.ObjectID) > 128 {
		return nil, errors.New("invalid_object_request")
	}
	m := caller.objectPackage.Manifest
	owner := caller.Request.ModID
	if caller.UserID <= 0 || m == nil || m.ID != owner || !strings.HasPrefix(req.ObjectID, owner+".") ||
		m.Server == nil || !m.Server.Enabled || m.Server.Runtime != "none" {
		return nil, errors.New("object_unavailable")
	}
	bound := false
	for _, mod := range caller.Binding.Mods {
		if mod.ID == owner && mod.Version == m.Version && mod.ContractHash == caller.objectPackage.ContractHash {
			bound = true
			break
		}
	}
	disabled, err := ofcmmod.LoadDisabledModIDs(s.cfg.ModsDirectory)
	if err != nil || !bound || disabled[owner] {
		return nil, errors.New("object_unavailable")
	}
	for _, dep := range m.Dependencies {
		if disabled[dep] {
			return nil, errors.New("object_unavailable")
		}
	}
	// Only read the server's installed descriptor on an actual object action.
	// Handshake payloads sharing the same ID must not select the behavior.
	pack, err := ofcmmod.LoadContent(m)
	if err != nil {
		return nil, errors.New("object_unavailable")
	}
	for _, def := range pack.Definitions {
		if def.ID != req.ObjectID || (def.Kind != "object" && def.Kind != "foundation.object") || def.OwnerModID != owner ||
			def.Properties["access"] != "pack" {
			continue
		}
		effect := def.Properties["behavior"]
		key := objectStatePrefix + fmt.Sprintf("%x", sha256.Sum256([]byte(owner+"\x00"+req.ObjectID+"\x00"+effect)))
		handler, ok := objectBehaviors[effect]
		if !ok {
			return nil, errors.New("unsupported_object_behavior")
		}
		return handler(s, ctx, caller.UserID, key, req)
	}
	return nil, errors.New("object_unavailable")
}

type objectHandler func(*RPCService, context.Context, int64, string, objectAction) (json.RawMessage, error)

// Content chooses a versioned behavior, not a function, query, or state key.
var objectBehaviors = map[string]objectHandler{
	"catch.journal.v1": (*RPCService).catchJournal,
	"catch.summary.v1": (*RPCService).catchSummary,
}
