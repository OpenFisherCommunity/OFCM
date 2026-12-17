package ofcmgateway

import (
	"encoding/json"
	"fmt"
	"strings"

	"rf4server/internal/ofcmcontent"
	"rf4server/internal/store"
)

// A factory slot in the stock catalogue contains a complete part, not just
// its ID. Expand only declared references, preserving the exact integer bits
// used for floating-point attributes. Never resolve a template from a
// different player's active pack or share mutable maps between definitions.
func expandFactoryItems(items []ofcmcontent.ItemDefinition, content []ofcmcontent.ContentDefinition, lookup func(string) (*store.ItemDef, error)) ([]*store.ItemDef, error) {
	type attrs = map[string]json.RawMessage
	owners := make(map[string]string)
	for _, def := range content {
		if def.Kind == "item" {
			owners[def.ID] = def.OwnerModID
		}
	}
	byID := make(map[string]*ofcmcontent.ItemDefinition, len(items))
	for i := range items {
		byID[items[i].SystemID] = &items[i]
	}
	pending := map[string]bool{}
	ready := map[string]*store.ItemDef{}
	var resolve func(string, int) (*store.ItemDef, error)
	resolve = func(id string, depth int) (*store.ItemDef, error) {
		if depth > 12 || pending[id] {
			return nil, fmt.Errorf("invalid factory part chain at %s", id)
		}
		if def := ready[id]; def != nil {
			return def, nil
		}
		item := byID[id]
		if item == nil {
			d, e := lookup(id)
			if e != nil || d == nil || d.ContentHash != "" {
				return nil, fmt.Errorf("missing factory part %s", id)
			}
			return d, nil
		}
		pending[id] = true
		defer delete(pending, id)
		merged := attrs{}
		brand := item.Brand
		if item.TemplateSystemID != "" {
			// An extension may itself be a template. Expand its installed
			// parts first, so descendants inherit the completed definition.
			base, err := resolve(item.TemplateSystemID, depth)
			if err != nil || base == nil || base.ContentHash != "" || base.Category != item.CategoryID {
				return nil, fmt.Errorf("invalid template %s for %s", item.TemplateSystemID, id)
			}
			if brand == "" {
				brand = base.Brand
			}
			if base.AttrsJSON != "" && (json.Unmarshal([]byte(base.AttrsJSON), &merged) != nil || merged == nil) {
				return nil, fmt.Errorf("invalid template attributes for %s", id)
			}
		}
		var fields attrs
		if len(item.ServerAttributes) > 0 && json.Unmarshal(item.ServerAttributes, &fields) != nil {
			return nil, fmt.Errorf("invalid attributes for %s", id)
		}
		added := 0
		for key, value := range fields {
			var ref struct {
				ID       string `json:"nhjofmmmngl"`
				Category int64  `json:"mgkfaekpnoj"`
			}
			if item.TemplateSystemID == "" || len(value) == 0 || value[0] != '{' || json.Unmarshal(value, &ref) != nil || ref.ID == "" {
				merged[key] = value
				continue
			}
			var slot struct {
				Category int64 `json:"mgkfaekpnoj"`
			}
			orig, exists := merged[key]
			if !exists || json.Unmarshal(orig, &slot) != nil {
				return nil, fmt.Errorf("invalid factory slot %s.%s", id, key)
			}
			ref.ID = strings.TrimSpace(ref.ID)
			if strings.HasPrefix(ref.ID, "@") {
				owner := owners[item.ID]
				localID, err := ofcmcontent.ResolveSystemID(owner, ref.ID)
				if err != nil || owner == "" || byID[localID] == nil || owners[byID[localID].ID] != owner {
					return nil, fmt.Errorf("missing local part %s for %s.%s", ref.ID, id, key)
				}
				ref.ID = localID
			}
			part, err := resolve(ref.ID, depth+1)
			if err != nil {
				return nil, err
			}
			if part == nil || (slot.Category == 0 && ref.Category == 0) || (slot.Category != 0 && slot.Category != part.Category) || (ref.Category != 0 && ref.Category != part.Category) {
				return nil, fmt.Errorf("invalid part %s for %s.%s", ref.ID, id, key)
			}
			added += len(part.AttrsJSON)
			if added > 256<<10 {
				return nil, fmt.Errorf("factory parts too large for %s", id)
			}
			var body attrs
			if json.Unmarshal([]byte(part.AttrsJSON), &body) != nil || body == nil {
				return nil, fmt.Errorf("invalid factory part %s", ref.ID)
			}
			body["nhjofmmmngl"], _ = json.Marshal(part.ItemID)
			body["mgkfaekpnoj"], _ = json.Marshal(part.Category)
			body["lleaklpfafc"], _ = json.Marshal(part.Brand)
			// Extension numeric IDs are player bindings, never template constants.
			if byID[ref.ID] == nil {
				body["iofbjlaadfg"], _ = json.Marshal(part.NumericID)
			}
			merged[key], err = json.Marshal(body)
			if err != nil {
				return nil, err
			}
		}
		blob, err := json.Marshal(merged)
		if err != nil {
			return nil, err
		}
		def := &store.ItemDef{ItemID: id, Category: item.CategoryID, Brand: brand, AttrsJSON: string(blob)}
		ready[id] = def
		return def, nil
	}
	out := make([]*store.ItemDef, 0, len(items))
	for _, item := range items {
		def, err := resolve(item.SystemID, 0)
		if err != nil {
			return nil, err
		}
		out = append(out, def)
	}
	return out, nil
}
