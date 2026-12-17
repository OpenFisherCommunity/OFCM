package ofcmcontent

import (
	"encoding/json"
	"fmt"
	"regexp"
	"strings"
)

// MapTravel is an explicit server registration, independent of scene-only maps.
type MapTravel struct {
	Mode             string `json:"mode,omitempty"`
	Location         string `json:"-"`
	TemplateLevelKey string `json:"templateLevelKey"`
	DefaultSpot      uint32 `json:"defaultSpot"`
	LevelKey         string `json:"-"`
	SceneName        string `json:"-"`
}

var primaryKey = regexp.MustCompile("^level_[a-zA-Z0-9_-]{1,90}$")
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
		case "mode":
			if json.Unmarshal(value, &dest.Mode) != nil || dest.Mode != "independent" {
				return nil, fmt.Errorf("invalid map travel mode: expected independent")
			}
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
	dest.Location = dest.LevelKey
	if dest.Mode == "independent" {
		// Keep the native travel key distinct from the server's fishing area.
		dest.LevelKey = props["mapKey"]
		if _, mixed := route["templateLevelKey"]; mixed || props["hostLevel"] != "" || props["travelMode"] != "" && props["travelMode"] != "independent" {
			return nil, fmt.Errorf("independent travel cannot have a template, host or conflicting travelMode")
		}
		if !primaryKey.MatchString(dest.LevelKey) || props["sceneName"] != dest.LevelKey ||
			!travelKey.MatchString(dest.Location) || props["serverLocationKey"] != dest.Location {
			return nil, fmt.Errorf("independent travel requires properties.mapKey=sceneName (level_...) and serverLocationKey")
		}
		if fee := props["fareSilver"]; fee != "" && fee != "0" {
			return nil, fmt.Errorf("independent travel requires zero fareSilver")
		}
		if _, ok := fields["waterRuntime"]; !ok {
			return nil, fmt.Errorf("independent travel requires data.waterRuntime")
		}
	} else if !travelKey.MatchString(dest.LevelKey) || !travelKey.MatchString(dest.SceneName) ||
		!travelKey.MatchString(dest.TemplateLevelKey) || strings.EqualFold(dest.LevelKey, dest.TemplateLevelKey) {
		return nil, fmt.Errorf("map travel requires a separate location key, sceneName and templateLevelKey")
	}
	if bindings, ok := fields["spotSpawns"]; ok {
		var rows []map[string]json.RawMessage
		var points []map[string]json.RawMessage
		if json.Unmarshal(bindings, &rows) != nil || rows == nil || len(rows) > 0 && json.Unmarshal(fields["pointsOfInterest"], &points) != nil {
			return nil, fmt.Errorf("invalid spotSpawns or missing pointsOfInterest")
		}
		// The client reads exact POI keys and trims the point's values, not
		// the binding's poiId. A namesake of any kind makes a target ambiguous.
		type target struct {
			id    string
			spawn bool
		}
		targets := make([]target, 0, len(points))
		for _, point := range points {
			var id, kind string
			if json.Unmarshal(point["id"], &id) != nil || strings.TrimSpace(id) == "" {
				continue
			}
			spawn := json.Unmarshal(point["kind"], &kind) == nil && strings.TrimSpace(kind) == "spawn"
			targets = append(targets, target{strings.TrimSpace(id), spawn})
		}
		seen := map[uint32]bool{}
		for i, row := range rows {
			var spot *uint32
			var id string
			if len(row) != 2 || json.Unmarshal(row["spot"], &spot) != nil || spot == nil ||
				json.Unmarshal(row["poiId"], &id) != nil || strings.TrimSpace(id) == "" {
				return nil, fmt.Errorf("invalid spotSpawns[%d]: expected uint32 spot and poiId", i)
			}
			match := false
			for _, p := range targets {
				if !strings.EqualFold(p.id, id) {
					continue
				}
				if match || !p.spawn {
					match = false
					break
				}
				match = true
			}
			if !match {
				return nil, fmt.Errorf("spotSpawns[%d]: %q must reference one spawn POI", i, id)
			}
			if seen[*spot] {
				return nil, fmt.Errorf("spotSpawns[%d]: duplicate spot %d", i, *spot)
			}
			seen[*spot] = true
		}
		if len(rows) > 0 && !seen[dest.DefaultSpot] {
			return nil, fmt.Errorf("spotSpawns missing defaultSpot %d", dest.DefaultSpot)
		}
	}
	return &dest, nil
}
