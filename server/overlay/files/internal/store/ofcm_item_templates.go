package store

import (
	"context"
	"database/sql"
	"encoding/json"
	"fmt"
	"slices"
	"strings"
)

// Resolve only this pack and the static catalog, never another player's binding.
// Keep the manifest, hash input and caller's item order intact.
func resolveOfcmItemTemplates(ctx context.Context, tx *sql.Tx, input []OfcmItemDef) ([]OfcmItemDef, error) {
	items := slices.Clone(input)
	byID := make(map[string]*OfcmItemDef, len(items))
	for i := range items {
		item := &items[i]
		item.ItemID = strings.TrimSpace(item.ItemID)
		if item.ItemID == "" {
			return nil, fmt.Errorf("ofcm item has empty id")
		}
		if byID[item.ItemID] != nil {
			return nil, fmt.Errorf("duplicate ofcm item in content pack: %s", item.ItemID)
		}
		byID[item.ItemID] = item
	}

	// Each item has at most one parent. Finish its chain from the root down.
	// A resolved item has no pending template, so siblings reuse its result.
	seen := make(map[string]bool)
	var chain []*OfcmItemDef
	budget := 1024 * (32 << 10) // Maximum aggregate attribute bytes in a normalized request.
	for i := range items {
		chain = chain[:0]
		for item := &items[i]; item != nil && item.TemplateSystemID != ""; item = byID[item.TemplateSystemID] {
			if seen[item.ItemID] {
				return nil, fmt.Errorf("circular OFCM item template: %s", item.ItemID)
			}
			seen[item.ItemID] = true
			chain = append(chain, item)
		}
		for j := len(chain) - 1; j >= 0; j-- {
			item := chain[j]
			var base string
			parent := byID[item.TemplateSystemID]
			if parent != nil {
				base = parent.AttrsJSON
			} else {
				err := tx.QueryRowContext(ctx, "SELECT COALESCE(attrs_json,'') FROM item_def WHERE item_id=?", item.TemplateSystemID).Scan(&base)
				if err != nil && err != sql.ErrNoRows {
					return nil, err
				}
			}
			item.TemplateSystemID = ""
			if base == "" {
				continue
			}
			// Decode into the same map: a child replaces whole top-level values.
			var attrs map[string]json.RawMessage
			if json.Unmarshal([]byte(base), &attrs) != nil || attrs == nil {
				return nil, fmt.Errorf("invalid template attributes for %s", item.ItemID)
			}
			if item.AttrsJSON != "" && (json.Unmarshal([]byte(item.AttrsJSON), &attrs) != nil || attrs == nil) {
				return nil, fmt.Errorf("invalid overrides for %s", item.ItemID)
			}
			merged, err := json.Marshal(attrs)
			if err != nil {
				return nil, err
			}
			if parent != nil {
				budget -= len(merged)
				if budget < 0 {
					return nil, fmt.Errorf("expanded in-pack item attributes exceed 32 MiB")
				}
			}
			item.AttrsJSON = string(merged)
		}
	}
	return items, nil
}
