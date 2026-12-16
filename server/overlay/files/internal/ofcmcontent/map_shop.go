package ofcmcontent

import (
	"bytes"
	"encoding/json"
	"fmt"
	"strings"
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
	}
	return nil
}
