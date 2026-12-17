package store

import (
	"context"
	"database/sql"
	"strings"
	"time"

	"rf4server/internal/ofcmcontent"
)

// OfcmWaterRect is the XZ-plane water footprint declared by an OFCM map.
type OfcmWaterRect = ofcmcontent.WaterRect

// Shared by terrain and population queries. Parameter 3 is the location.
const ofcmMapSelection = `
		WITH current AS (
		  SELECT content_hash,mods_json FROM gw_ofcm_binding
		   WHERE userid=? AND accepted=1 AND expires_at>=?
		)
		SELECT d.content_hash,d.data_json,d.properties_json
		  FROM ofcm_content_definition d
		  LEFT JOIN current b ON 1=1
		  LEFT JOIN ofcm_mod_install mi ON mi.mod_id=d.mod_id
		 WHERE lower(d.kind)='map'
		   AND (
		     lower(COALESCE(json_extract(d.properties_json,'$.serverLocationKey'),''))=lower(?3)
		     OR lower(COALESCE(json_extract(d.properties_json,'$.mapKey'),''))=lower(?3)
		     OR lower(COALESCE(json_extract(d.properties_json,'$.sceneName'),''))=lower(?3)
		     OR lower(COALESCE(json_extract(d.data_json,'$.serverLocationKey'),''))=lower(?3)
		     OR lower(COALESCE(json_extract(d.data_json,'$.mapKey'),''))=lower(?3)
		     OR lower(COALESCE(json_extract(d.properties_json,'$.server_location_key'),''))=lower(?3)
		     OR lower(COALESCE(json_extract(d.properties_json,'$.map_key'),''))=lower(?3)
		     OR lower(COALESCE(json_extract(d.data_json,'$.server_location_key'),''))=lower(?3)
		     OR lower(COALESCE(json_extract(d.data_json,'$.map_key'),''))=lower(?3)
		     OR lower(d.content_id)=lower(?3)
		   )
		   ` + ofcmVisibleDefinition + `
		 ` + ofcmDefinitionOrder + `
		 LIMIT 1`

// OfcmWaterRects resolves the active player's map-scoped water rectangles.
// The static water table remains the fallback when no OFCM rectangles exist.
func (d *DB) OfcmWaterRects(
	ctx context.Context,
	userID int64,
	mapKey string,
) ([]OfcmWaterRect, bool, error) {
	mapKey = strings.TrimSpace(mapKey)
	if d == nil || d.SQL == nil || userID <= 0 || mapKey == "" {
		return nil, false, nil
	}

	var dataJSON, propertiesJSON string
	err := d.SQL.QueryRowContext(ctx, activeContentMods+`
        SELECT d.data_json,d.properties_json
        FROM ofcm_content_definition d
        JOIN active_mods a ON a.mod_id=d.mod_id AND a.content_hash=d.content_hash
        WHERE lower(d.kind)='map'
          AND ? COLLATE NOCASE IN (
              d.content_id,
              trim(json_extract(d.properties_json,'$.serverLocationKey')), trim(json_extract(d.properties_json,'$.server_location_key')),
              trim(json_extract(d.properties_json,'$.mapKey')), trim(json_extract(d.properties_json,'$.map_key')),
              trim(json_extract(d.properties_json,'$.sceneName')), trim(json_extract(d.properties_json,'$.scene_name')),
              trim(json_extract(d.data_json,'$.serverLocationKey')), trim(json_extract(d.data_json,'$.server_location_key')),
              trim(json_extract(d.data_json,'$.mapKey')), trim(json_extract(d.data_json,'$.map_key')),
              trim(json_extract(d.data_json,'$.sceneName')), trim(json_extract(d.data_json,'$.scene_name'))
          )
        ORDER BY d.mod_id,d.content_id
        LIMIT 1`,
		userID, float64(time.Now().Unix()), mapKey).
		Scan(&dataJSON, &propertiesJSON)
	if err == sql.ErrNoRows {
		return nil, false, nil
	}
	if err != nil {
		if isMissingOfcmTable(err) {
			return nil, false, nil
		}
		return nil, false, err
	}

	data := parseOfcmJSONObject(dataJSON)
	properties := parseOfcmJSONObject(propertiesJSON)
	if canonical := mapLocationKey(data, properties); canonical != "" {
		mapKey = canonical
	}
	rects := ofcmcontent.ParseWaterRects(data["waterRects"], mapKey)
	if len(rects) == 0 {
		rects = ofcmcontent.ParseWaterRects(data["waterBounds"], mapKey)
	}
	if len(rects) > 0 {
		return rects, true, nil
	}

	// Older content files may put the rectangles on the map properties object.
	rects = ofcmcontent.ParseWaterRects(properties["waterRects"], mapKey)
	if len(rects) == 0 {
		rects = ofcmcontent.ParseWaterRects(properties["waterBounds"], mapKey)
	}
	return rects, len(rects) > 0, nil
}
