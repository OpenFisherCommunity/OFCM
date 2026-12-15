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
