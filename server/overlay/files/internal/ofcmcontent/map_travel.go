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
	return &dest, nil
}
