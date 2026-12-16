package ofcmcontent

import (
	"encoding/json"
	"fmt"
	"strings"
)

// MapPoint is the storage shape shared by server packages and partial handshakes.
// Short vectors keep the defaults used by the map registry.
type MapPoint struct {
	ID          string          `json:"id"`
	Kind        string          `json:"kind"`
	Position    []float64       `json:"position"`
	Rotation    []float64       `json:"rotation"`
	Interaction string          `json:"interaction"`
	Properties  json.RawMessage `json:"properties"`
}

// NormalizeMapServiceKind matches the client's whitespace handling for the two
// built-in services without rewriting the kind sent to custom POI handlers.
func NormalizeMapServiceKind(kind string) string {
	if k := strings.TrimSpace(kind); k == "shop" || k == "npc" {
		return k
	}
	return kind
}

// ParseMapPoints checks the shape of a single map without requiring other definitions.
func ParseMapPoints(mapID string, data json.RawMessage) ([]MapPoint, error) {
	if len(data) == 0 {
		return nil, nil
	}
	var doc struct {
		Points []json.RawMessage `json:"pointsOfInterest"`
	}
	if err := json.Unmarshal(data, &doc); err != nil {
		return nil, fmt.Errorf("map %s pointsOfInterest: %w", mapID, err)
	}
	points := make([]MapPoint, len(doc.Points))
	for i, raw := range doc.Points {
		p := &points[i]
		if err := json.Unmarshal(raw, p); err != nil {
			return nil, fmt.Errorf("map %s pointsOfInterest[%d]: %w", mapID, i, err)
		}
		if strings.TrimSpace(p.ID) == "" {
			return nil, fmt.Errorf("map %s pointsOfInterest[%d]: missing POI id", mapID, i)
		}
		p.Kind = NormalizeMapServiceKind(p.Kind)
		// Keep custom fields opaque, but require the object shape used by POI readers.
		if len(p.Properties) > 0 {
			if err := json.Unmarshal(p.Properties, &struct{}{}); err != nil {
				return nil, fmt.Errorf("map %s pointsOfInterest[%d] %s properties: %w", mapID, i, p.ID, err)
			}
		}
	}
	return points, nil
}

// Service links come from server content and must resolve before installation
// replaces any earlier version. A legacy interaction alone is just a prompt.
func validateMapServices(d ContentDefinition, travel bool, shops map[string]ContentDefinition) error {
	points, err := ParseMapPoints(d.ID, d.Data)
	if err != nil {
		return err
	}
	checkedShops := map[string]bool{}
	seen := map[string]bool{}
	for _, p := range points {
		id := strings.ToLower(strings.TrimSpace(p.ID))
		if seen[id] {
			return fmt.Errorf("map %s: duplicate POI %q", d.ID, p.ID)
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
