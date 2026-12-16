package ofcmcontent

import (
	"fmt"
	"math"
	"strings"
)

// WaterRect is the XZ-plane water footprint declared by an OFCM map.
type WaterRect struct {
	X  float64
	Z  float64
	SX float64
	SZ float64
}

// ParseWaterRects reads stored footprints, skipping invalid rows in legacy data.
func ParseWaterRects(value any, mapKey string) []WaterRect {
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
	rects := make([]WaterRect, 0, len(values))
	for _, raw := range values {
		if rect, ok := parseWaterRect(raw); ok {
			rects = append(rects, rect)
		}
	}
	return rects
}

// Both inputs are decoded by encoding/json. Missing coordinates are distinct from zero.
func parseWaterRect(raw any) (WaterRect, bool) {
	entry, _ := raw.(map[string]any)
	x, hasX := entry["x"].(float64)
	z, hasZ := entry["z"].(float64)
	sx, _ := entry["sx"].(float64)
	sz, _ := entry["sz"].(float64)
	if !hasX || !hasZ || sx <= 0 || sz <= 0 {
		return WaterRect{}, false
	}
	for _, v := range []float64{x, z, sx, sz} {
		if math.IsNaN(v) || math.IsInf(v, 0) {
			return WaterRect{}, false
		}
	}
	return WaterRect{X: x, Z: z, SX: sx, SZ: sz}, true
}

// New packages must provide complete footprints, even for the fallback field.
func validateMapWater(data map[string]any, key string) error {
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
			if _, ok := parseWaterRect(row); !ok {
				return fmt.Errorf("%s[%d] requires finite x,z and positive sx,sz", name, i)
			}
		}
	}
	return nil
}
