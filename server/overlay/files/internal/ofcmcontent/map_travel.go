package ofcmcontent

import (
	"bytes"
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
	var dest MapTravel
	dec := json.NewDecoder(bytes.NewReader(raw))
	dec.DisallowUnknownFields()
	if err := dec.Decode(&dest); err != nil {
		return nil, fmt.Errorf("invalid map travel: %w", err)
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
		var rows []struct {
			Spot *uint32 `json:"spot"`
			ID   string  `json:"poiId"`
		}
		var points []struct {
			ID   string `json:"id"`
			Kind string `json:"kind"`
		}
		dec := json.NewDecoder(bytes.NewReader(bindings))
		dec.DisallowUnknownFields()
		if dec.Decode(&rows) != nil || rows == nil || len(rows) > 0 && json.Unmarshal(fields["pointsOfInterest"], &points) != nil {
			return nil, fmt.Errorf("invalid spotSpawns or missing pointsOfInterest")
		}
		seen := map[uint32]bool{}
		for _, row := range rows {
			matches := 0
			for _, poi := range points {
				if strings.EqualFold(poi.ID, row.ID) && poi.Kind == "spawn" {
					matches++
				}
			}
			if row.Spot == nil || seen[*row.Spot] || strings.TrimSpace(row.ID) == "" || matches != 1 {
				return nil, fmt.Errorf("invalid or duplicate spotSpawns entry for %q", row.ID)
			}
			seen[*row.Spot] = true
		}
		if len(rows) > 0 && !seen[dest.DefaultSpot] {
			return nil, fmt.Errorf("spotSpawns missing defaultSpot %d", dest.DefaultSpot)
		}
	}
	return &dest, nil
}
