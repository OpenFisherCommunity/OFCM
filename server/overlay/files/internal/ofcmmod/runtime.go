package ofcmmod

import (
	"encoding/json"
	"fmt"
	"regexp"
	"slices"

	"rf4server/internal/ofcmcontent"
)

var currentAPI = regexp.MustCompile(`^0\.9(?:\.[0-9]+){0,2}$`)

// Derive built-in capabilities from the trusted server files. A client
// cannot enable maps, services or shops by adding names to its handshake.
func packageRuntime(m *Manifest, defs []ofcmcontent.ContentDefinition) (*ofcmcontent.RuntimeRequirements, error) {
	var r ofcmcontent.RuntimeRequirements
	if m.RequiresRuntime != nil {
		r.Client = slices.Clone(m.RequiresRuntime.Client)
		r.Server = slices.Clone(m.RequiresRuntime.Server)
	}
	both := func(key string) {
		if !slices.Contains(r.Client, key) {
			r.Client = append(r.Client, key)
		}
		if !slices.Contains(r.Server, key) {
			r.Server = append(r.Server, key)
		}
	}
	current := currentAPI.MatchString(m.APIVersion)
	for _, row := range defs {
		switch row.Kind {
		case "item":
			if row.Properties["exportItem"] == "true" {
				both("placement.item@1")
			}
		case "fish":
			// 0.8 already supports fish references between packages.
			if current && row.Properties["exportFish"] == "true" {
				both("placement.fish@1")
			}
		case "map":
			var data struct {
				Travel       struct{ Mode string }
				WaterRuntime struct{ Transport, Services *json.RawMessage }
			}
			if json.Unmarshal(row.Data, &data) != nil || data.Travel.Mode != "independent" {
				continue
			}
			both("map.primary@1")
			if !slices.Contains(r.Server, "water.habitat@1") {
				r.Server = append(r.Server, "water.habitat@1")
			}
			if data.WaterRuntime.Services != nil {
				both("water.services@1")
			}
			if data.WaterRuntime.Transport != nil {
				both("vehicle.seat@1")
			}
		}
	}
	if len(r.Client)+len(r.Server) == 0 {
		return nil, nil
	}
	if !current {
		return nil, fmt.Errorf("%s: requiresRuntime needs apiVersion 0.9.0", m.ID)
	}
	if len(r.Server) > 0 && (m.Server == nil || !m.Server.Enabled) {
		return nil, fmt.Errorf("%s: requiresRuntime.server requires an enabled server part", m.ID)
	}
	features, err := r.Normalize()
	if err != nil {
		return nil, fmt.Errorf("%s: %w", m.ID, err)
	}
	return &features, nil
}
