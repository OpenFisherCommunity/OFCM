package store

import (
	"context"
	"database/sql"
	"math"
	"strings"
	"time"
)

// OfcmWaterRect is the XZ-plane water footprint declared by an OFCM map.
type OfcmWaterRect struct {
	X  float64
	Z  float64
	SX float64
	SZ float64
}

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
	err := d.SQL.QueryRowContext(ctx, `
		WITH current AS (
		  SELECT content_hash,mods_json FROM gw_ofcm_binding
		   WHERE userid=? AND accepted=1 AND expires_at>=?
		)
		SELECT d.data_json,d.properties_json
		  FROM ofcm_content_definition d
		  LEFT JOIN current b ON 1=1
		  LEFT JOIN ofcm_mod_install mi ON mi.mod_id=d.mod_id
		 WHERE lower(d.kind)='map'
		   AND (
		     lower(COALESCE(json_extract(d.properties_json,'$.serverLocationKey'),''))=lower(?)
		     OR lower(COALESCE(json_extract(d.properties_json,'$.mapKey'),''))=lower(?)
		     OR lower(COALESCE(json_extract(d.properties_json,'$.sceneName'),''))=lower(?)
		     OR lower(COALESCE(json_extract(d.data_json,'$.serverLocationKey'),''))=lower(?)
		     OR lower(COALESCE(json_extract(d.data_json,'$.mapKey'),''))=lower(?)
		     OR lower(d.content_id)=lower(?)
		   )
		   AND (
		     COALESCE(mi.enabled,1)=1
		     AND lower(COALESCE(json_extract(mi.manifest_json,'$.scope'),'player'))='global'
		     OR (COALESCE(mi.enabled,1)=1 AND EXISTS (
		       SELECT 1 FROM json_each(COALESCE(b.mods_json,'[]')) j
		        WHERE lower(COALESCE(json_extract(j.value,'$.id'),''))=lower(d.mod_id)
		     ))
		   )
		 ORDER BY CASE
		            WHEN d.content_hash=COALESCE(NULLIF(mi.contract_hash,''),NULLIF(mi.server_hash,''),'#') THEN 0
		            WHEN d.content_hash=COALESCE(b.content_hash,'') THEN 1
		            ELSE 2
		          END,
		          d.updated_at DESC
		 LIMIT 1`,
		userID, float64(time.Now().Unix()),
		mapKey, mapKey, mapKey, mapKey, mapKey, mapKey).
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
	rects := parseOfcmWaterRects(data["waterRects"], mapKey)
	if len(rects) == 0 {
		rects = parseOfcmWaterRects(data["waterBounds"], mapKey)
	}
	if len(rects) > 0 {
		return rects, true, nil
	}

	// Older content files may put the rectangles on the map properties object.
	properties := parseOfcmJSONObject(propertiesJSON)
	rects = parseOfcmWaterRects(properties["waterRects"], mapKey)
	if len(rects) == 0 {
		rects = parseOfcmWaterRects(properties["waterBounds"], mapKey)
	}
	return rects, len(rects) > 0, nil
}

func parseOfcmWaterRects(value any, mapKey string) []OfcmWaterRect {
	if object, ok := value.(map[string]any); ok {
		if scoped, exists := object[mapKey]; exists {
			value = scoped
		} else {
			for key, scoped := range object {
				if strings.EqualFold(key, mapKey) {
					value = scoped
					break
				}
			}
		}
	}

	values, ok := value.([]any)
	if !ok {
		return nil
	}
	rects := make([]OfcmWaterRect, 0, len(values))
	for _, raw := range values {
		entry, ok := raw.(map[string]any)
		if !ok {
			continue
		}
		rect := OfcmWaterRect{
			X:  ofcmFloat(entry["x"]),
			Z:  ofcmFloat(entry["z"]),
			SX: ofcmFloat(entry["sx"]),
			SZ: ofcmFloat(entry["sz"]),
		}
		if rect.SX <= 0 || rect.SZ <= 0 ||
			math.IsNaN(rect.X) || math.IsNaN(rect.Z) ||
			math.IsNaN(rect.SX) || math.IsNaN(rect.SZ) ||
			math.IsInf(rect.X, 0) || math.IsInf(rect.Z, 0) ||
			math.IsInf(rect.SX, 0) || math.IsInf(rect.SZ, 0) {
			continue
		}
		rects = append(rects, rect)
	}
	return rects
}

func ofcmFloat(value any) float64 {
	switch typed := value.(type) {
	case float64:
		return typed
	case float32:
		return float64(typed)
	case int:
		return float64(typed)
	case int64:
		return float64(typed)
	}
	return 0
}
