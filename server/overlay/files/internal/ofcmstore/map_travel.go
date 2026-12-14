package ofcmstore

import (
	"context"
	"database/sql"
	"encoding/json"
	"fmt"
	"strings"

	"rf4server/internal/gameserver/assets"
	"rf4server/internal/ofcmcontent"
	"rf4server/internal/store"
)

func validateMapTravel(d ofcmcontent.ContentDefinition) (*ofcmcontent.MapTravel, error) {
	dest, err := ofcmcontent.ParseMapTravel(d.Properties, d.Data)
	if err != nil {
		return nil, fmt.Errorf("map %s: %w", d.ID, err)
	}
	props, _ := json.Marshal(d.Properties)
	m := store.OfcmContentMatch{PropertiesJSON: string(props), DataJSON: string(d.Data)}
	if err := store.ValidateOfcmWater(string(d.Data), m.MapLocationKey()); err != nil {
		return nil, fmt.Errorf("map %s: %w", d.ID, err)
	}
	if dest == nil {
		return nil, nil
	}
	originals, err := assets.MapDefinitions()
	if err != nil {
		return nil, err
	}
	if _, ok := originals[dest.TemplateLevelKey]; !ok {
		return nil, fmt.Errorf("map %s: unknown travel template %q", d.ID, dest.TemplateLevelKey)
	}
	for k := range originals {
		if strings.EqualFold(k, dest.LevelKey) || strings.EqualFold(k, dest.SceneName) {
			return nil, fmt.Errorf("map %s: reserved original map key %q", d.ID, k)
		}
	}
	for _, key := range []string{dest.LevelKey, dest.SceneName} {
		if strings.EqualFold(key, "loc1_01") || strings.EqualFold(key, "lvl2_01") {
			return nil, fmt.Errorf("map %s: reserved original scene %q", d.ID, key)
		}
	}
	return dest, nil
}

func installMapTravel(ctx context.Context, tx *sql.Tx, d ofcmcontent.ContentDefinition, dest *ofcmcontent.MapTravel) error {
	_, err := tx.ExecContext(ctx, `INSERT INTO ofcm_map_travel(mod_id,map_id,level_key,scene_name,template_key,default_spot)
        VALUES(?,?,?,?,?,?)`, d.OwnerModID, d.ID, dest.LevelKey, dest.SceneName, dest.TemplateLevelKey, dest.DefaultSpot)
	return err
}

// Service links come from server content and must resolve before installation
// replaces any earlier version. A legacy interaction alone is just a prompt.
func validateMapServices(d ofcmcontent.ContentDefinition, travel bool, shops map[string]ofcmcontent.ContentDefinition) error {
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
		var shelf struct {
			Items []json.RawMessage `json:"items"`
		}
		if json.Unmarshal(shop.Data, &shelf) != nil || shelf.Items == nil {
			return fmt.Errorf("map %s POI %s: shop %s requires data.items", d.ID, p.ID, shop.ID)
		}
	}
	return nil
}
