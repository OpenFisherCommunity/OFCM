package ofcmcontent

import (
	"encoding/json"
	"fmt"
	"regexp"
	"strings"
)

// MapTravel is an explicit server registration, independent of scene-only maps.
type MapTravel struct {
	TemplateLevelKey string `json:"templateLevelKey"`
	DefaultSpot      uint32 `json:"defaultSpot"`
	LevelKey         string `json:"-"`
	SceneName        string `json:"-"`
}

var travelKey = regexp.MustCompile("^[a-zA-Z0-9_][a-zA-Z0-9_.-]{0,127}$")

func ParseMapTravel(props map[string]string, data json.RawMessage) (*MapTravel, error) {
	if len(data) == 0 {
		return nil, nil
	}
	var fields map[string]json.RawMessage
	if err := json.Unmarshal(data, &fields); err != nil {
		return nil, err
	}
	raw, ok := fields["travel"]
	if !ok {
		if _, bound := fields["spotSpawns"]; bound {
			return nil, fmt.Errorf("spotSpawns requires travel")
		}
		return nil, nil
	}
	// Go's struct decoder folds case even with DisallowUnknownFields. The
	// client and the installed route query use exact JSON property names.
	var route map[string]json.RawMessage
	if err := json.Unmarshal(raw, &route); err != nil || route == nil {
		return nil, fmt.Errorf("invalid map travel: expected an object")
	}
	var dest MapTravel
	for key, value := range route {
		switch key {
		case "templateLevelKey":
			if err := json.Unmarshal(value, &dest.TemplateLevelKey); err != nil {
				return nil, fmt.Errorf("invalid map travel templateLevelKey: %w", err)
			}
		case "defaultSpot":
			var spot *uint32
			if err := json.Unmarshal(value, &spot); err != nil || spot == nil {
				return nil, fmt.Errorf("invalid map travel defaultSpot: expected uint32")
			}
			dest.DefaultSpot = *spot
		default:
			return nil, fmt.Errorf("invalid map travel: unknown field %q", key)
		}
	}
	lookup := func(keys ...string) string {
		for _, k := range keys {
			if v := strings.TrimSpace(props[k]); v != "" {
				return v
			}
			var v string
			if json.Unmarshal(fields[k], &v) == nil && strings.TrimSpace(v) != "" {
				return strings.TrimSpace(v)
			}
		}
		return ""
	}
	dest.LevelKey = lookup("serverLocationKey", "server_location_key", "mapKey", "map_key")
	dest.SceneName = lookup("sceneName", "scene_name")
	if !travelKey.MatchString(dest.LevelKey) || !travelKey.MatchString(dest.SceneName) ||
		!travelKey.MatchString(dest.TemplateLevelKey) || strings.EqualFold(dest.LevelKey, dest.TemplateLevelKey) {
		return nil, fmt.Errorf("map travel requires a separate location key, sceneName and templateLevelKey")
	}
	if bindings, ok := fields["spotSpawns"]; ok {
		var rows []map[string]json.RawMessage
		var points []struct {
			ID   string `json:"id"`
			Kind string `json:"kind"`
		}
		if json.Unmarshal(bindings, &rows) != nil || rows == nil || len(rows) > 0 && json.Unmarshal(fields["pointsOfInterest"], &points) != nil {
			return nil, fmt.Errorf("invalid spotSpawns or missing pointsOfInterest")
		}
		seen := map[uint32]bool{}
		for i, row := range rows {
			var spot *uint32
			var id string
			if len(row) != 2 || json.Unmarshal(row["spot"], &spot) != nil || spot == nil ||
				json.Unmarshal(row["poiId"], &id) != nil || strings.TrimSpace(id) == "" {
				return nil, fmt.Errorf("invalid spotSpawns[%d]: expected uint32 spot and poiId", i)
			}
			matches := 0
			for _, poi := range points {
				if strings.EqualFold(poi.ID, id) && poi.Kind == "spawn" {
					matches++
				}
			}
			if seen[*spot] || matches != 1 {
				return nil, fmt.Errorf("invalid or duplicate spotSpawns entry for %q", id)
			}
			seen[*spot] = true
		}
		if len(rows) > 0 && !seen[dest.DefaultSpot] {
			return nil, fmt.Errorf("spotSpawns missing defaultSpot %d", dest.DefaultSpot)
		}
	}
	return &dest, nil
}
