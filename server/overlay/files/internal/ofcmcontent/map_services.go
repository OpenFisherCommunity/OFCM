package ofcmcontent

import (
	"encoding/json"
	"fmt"
	"strings"
)

// Service links come from server content and must resolve before installation
// replaces any earlier version. A legacy interaction alone is just a prompt.
func validateMapServices(d ContentDefinition, travel bool, shops map[string]ContentDefinition) error {
	var data struct {
		Points []struct {
			ID         string          `json:"id"`
			Kind       string          `json:"kind"`
			Properties json.RawMessage `json:"properties"`
		} `json:"pointsOfInterest"`
	}
	if err := json.Unmarshal(d.Data, &data); err != nil {
		return fmt.Errorf("map %s pointsOfInterest: %w", d.ID, err)
	}
	checkedShops := map[string]bool{}
	seen := map[string]bool{}
	for _, p := range data.Points {
		id := strings.ToLower(strings.TrimSpace(p.ID))
		if id == "" || seen[id] {
			return fmt.Errorf("map %s: missing or duplicate POI %q", d.ID, p.ID)
		}
		seen[id] = true
		if len(p.Properties) == 0 || p.Kind != "shop" && p.Kind != "npc" {
			continue
		}
		var options struct {
			ShopID *string `json:"shopId"`
			OnMap  bool    `json:"onMap"`
		}
		if err := json.Unmarshal(p.Properties, &options); err != nil {
			return fmt.Errorf("map %s POI %s: %w", d.ID, p.ID, err)
		}
		if (options.OnMap || options.ShopID != nil) && !travel {
			return fmt.Errorf("map %s POI %s requires data.travel", d.ID, p.ID)
		}
		if options.ShopID == nil {
			continue
		}
		shop, ok := shops[*options.ShopID]
		if p.Kind != "shop" || !ok || shop.OwnerModID != d.OwnerModID {
			return fmt.Errorf("map %s POI %s requires same-Mod shop %q", d.ID, p.ID, *options.ShopID)
		}
		if checkedShops[shop.ID] {
			continue
		}
		checkedShops[shop.ID] = true
		if err := validateMapShop(shop.Data); err != nil {
			return fmt.Errorf("map %s POI %s: shop %s %w", d.ID, p.ID, shop.ID, err)
		}
	}
	return nil
}
