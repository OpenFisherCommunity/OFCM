// Package assets exposes the pinned server's read-only map templates to the
// package installer and game server without maintaining a second map list.
package assets

import (
	_ "embed"
	"encoding/json"
	"fmt"
	"sync"
)

//go:embed map_defs.json
var mapDefsJSON []byte

// MapDefinitions returns shared immutable templates. Decode before modifying.
var MapDefinitions = sync.OnceValues(func() (map[string]json.RawMessage, error) {
	var raw struct {
		Maps map[string]json.RawMessage `json:"maps"`
	}
	if err := json.Unmarshal(mapDefsJSON, &raw); err != nil {
		return nil, fmt.Errorf("map_defs.json: %w", err)
	}
	return raw.Maps, nil
})
