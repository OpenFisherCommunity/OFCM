package ofcmcontent

import (
	"bytes"
	"encoding/json"
	"fmt"
	"strings"
)

const (
	StateGetMethod       = "ofcm.state.get"
	StateSetMethod       = "ofcm.state.set"
	StateSnapshotEvent   = "ofcm.state.snapshot"
	CapabilityStateRead  = "state.read"
	CapabilityStateWrite = "state.write"
	MaxModStateBytes     = 64 << 10
)

// ModStateSnapshot is the server-authoritative per-player state for one Mod.
type ModStateSnapshot struct {
	ModID     string          `json:"modId"`
	Revision  int64           `json:"revision"`
	State     json.RawMessage `json:"state"`
	UpdatedAt int64           `json:"updatedAt"`
}

// ModStateSetRequest performs compare-and-swap on the player's Mod state.
type ModStateSetRequest struct {
	ExpectedRevision int64           `json:"expectedRevision"`
	State            json.RawMessage `json:"state"`
}

// NormalizeModState validates that state is a bounded JSON object.
func NormalizeModState(modID string, state json.RawMessage) (json.RawMessage, error) {
	modID = strings.TrimSpace(modID)
	if modID == "" || len(modID) > 128 {
		return nil, fmt.Errorf("invalid_mod_id")
	}
	state = bytes.TrimSpace(state)
	if len(state) == 0 || bytes.Equal(state, []byte("null")) {
		state = json.RawMessage("{}")
	}
	if len(state) > MaxModStateBytes {
		return nil, fmt.Errorf("state_too_large")
	}
	if state[0] != '{' || !json.Valid(state) {
		return nil, fmt.Errorf("state_must_be_object")
	}
	var value map[string]any
	if err := json.Unmarshal(state, &value); err != nil || value == nil {
		return nil, fmt.Errorf("state_must_be_object")
	}
	return state, nil
}
