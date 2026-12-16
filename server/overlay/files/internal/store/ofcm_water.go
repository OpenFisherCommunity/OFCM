package store

import (
	"context"
	"database/sql"
	"fmt"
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
	rects := parseOfcmWaterRects(data["waterRects"], mapKey)
	if len(rects) == 0 {
		rects = parseOfcmWaterRects(data["waterBounds"], mapKey)
	}
	if len(rects) > 0 {
		return rects, true, nil
	}

	// Older content files may put the rectangles on the map properties object.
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
		if _, ok := entry["x"].(float64); !ok {
			continue
		}
		if _, ok := entry["z"].(float64); !ok {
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

// ValidateOfcmWater rejects partial footprints at install time. A typo must
// not silently move a rectangle to the coordinate origin.
func ValidateOfcmWater(raw, key string) error {
	data := parseOfcmJSONObject(raw)
	for _, name := range []string{"waterRects", "waterBounds"} {
		value, exists := data[name]
		if !exists {
			continue
		}
		if scoped, ok := value.(map[string]any); ok {
			matches := 0
			for name, rows := range scoped {
				if strings.EqualFold(name, key) {
					matches++
					value = rows
				}
			}
			if matches != 1 {
				return fmt.Errorf("%s needs one entry for %q", name, key)
			}
		}
		rows, ok := value.([]any)
		if !ok {
			return fmt.Errorf("%s must be an array", name)
		}
		for i, row := range rows {
			if len(parseOfcmWaterRects([]any{row}, key)) != 1 {
				return fmt.Errorf("%s[%d] requires finite x,z and positive sx,sz", name, i)
			}
		}
	}
	return nil
}
