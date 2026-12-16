package ofcmcontent

import (
	"bytes"
	"cmp"
	"encoding/json"
	"fmt"
	"strings"
	"unicode"
)

// ShopPurchaseItem is the wire shape consumed when purchasing from a whole shelf.
type ShopPurchaseItem struct {
	ID          string `json:"id"`
	ItemID      string `json:"itemId"`
	SystemID    string `json:"systemId"`
	DisplayName string `json:"displayName"`
	Currency    string `json:"currency"`
	Price       int64  `json:"price"`
	Silver      int64  `json:"silver"`
	Gold        int64  `json:"gold"`
}

// PurchaseKey is the row identifier sent by the client, before legacy alias lookup.
func (item ShopPurchaseItem) PurchaseKey() string {
	return cmp.Or(strings.TrimSpace(item.ID), strings.TrimSpace(item.ItemID), strings.TrimSpace(item.SystemID))
}

// Use the same equivalence classes as strings.EqualFold in the purchase path.
// Lowercasing alone would miss pairs such as Greek sigma and final sigma.
func foldPurchaseRune(r rune) rune {
	first := r
	for next := unicode.SimpleFold(r); next != r; next = unicode.SimpleFold(next) {
		first = min(first, next)
	}
	return first
}

// The map RPC pages the exact "items" key, but purchases decode every row.
// Leave pricing and alias resolution to the authoritative purchase path.
func validateMapShop(data json.RawMessage) error {
	var doc map[string]json.RawMessage
	if err := json.Unmarshal(data, &doc); err != nil {
		return fmt.Errorf("requires data.items: %w", err)
	}
	for name := range doc {
		if name != "items" && strings.EqualFold(name, "items") {
			return fmt.Errorf("use data.items instead of data.%s", name)
		}
	}
	rows := json.NewDecoder(bytes.NewReader(doc["items"]))
	if start, err := rows.Token(); err != nil || start != json.Delim('[') {
		return fmt.Errorf("requires data.items")
	}
	seen := make(map[string]int)
	for i := 0; rows.More(); i++ {
		var raw json.RawMessage
		if err := rows.Decode(&raw); err != nil {
			return fmt.Errorf("data.items[%d]: %w", i, err)
		}
		var item *ShopPurchaseItem
		if err := json.Unmarshal(raw, &item); err != nil {
			return fmt.Errorf("data.items[%d]: %w", i, err)
		}
		if item == nil {
			return fmt.Errorf("data.items[%d]: expected object", i)
		}
		// The UI reads exact keys. Go's struct decoder also accepts "Silver",
		// which could override the price without changing the displayed amount.
		var fields map[string]json.RawMessage
		if err := json.Unmarshal(raw, &fields); err != nil {
			return fmt.Errorf("data.items[%d]: %w", i, err)
		}
		for name := range fields {
			for _, key := range []string{"id", "itemId", "systemId", "currency", "price", "silver", "gold"} {
				if name != key && strings.EqualFold(name, key) {
					return fmt.Errorf("use data.items[%d].%s instead of %s", i, key, name)
				}
			}
		}
		if key := item.PurchaseKey(); key != "" {
			folded := strings.Map(foldPurchaseRune, key)
			if prior, ok := seen[folded]; ok {
				return fmt.Errorf("data.items[%d] repeats purchase key from data.items[%d]", i, prior)
			}
			seen[folded] = i
		}
	}
	return nil
}
