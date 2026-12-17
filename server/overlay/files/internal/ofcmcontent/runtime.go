package ofcmcontent

import (
	"bytes"
	"encoding/json"
	"fmt"
	"slices"
	"strings"
)

// Runtime names describe built-in behavior, never a permission granted to a mod.
type RuntimeRequirements struct {
	Client []string `json:"client,omitempty"`
	Server []string `json:"server,omitempty"`
}

var availableClient = []string{"content.provider@1", "content.registry@1", "map.primary@1", "placement.fish@1", "placement.item@1", "vehicle.seat@1", "water.services@1"}
var availableServer = []string{"map.primary@1", "placement.fish@1", "placement.item@1", "vehicle.seat@1", "water.habitat@1", "water.services@1"}

// Reject misspelled sides even when the parent manifest permits extensions.
func (r *RuntimeRequirements) UnmarshalJSON(data []byte) error {
	type declared RuntimeRequirements
	var value declared
	dec := json.NewDecoder(bytes.NewReader(data))
	dec.DisallowUnknownFields()
	if err := dec.Decode(&value); err != nil {
		return fmt.Errorf("requiresRuntime: %w", err)
	}
	*r = RuntimeRequirements(value)
	return nil
}

func (r RuntimeRequirements) Normalize() (RuntimeRequirements, error) {
	var out RuntimeRequirements
	for _, side := range []struct {
		name                string
		requested, provided []string
		dest                *[]string
	}{{"client", r.Client, availableClient, &out.Client}, {"server", r.Server, availableServer, &out.Server}} {
		if len(side.requested) > 32 {
			return out, fmt.Errorf("requiresRuntime.%s: too many features", side.name)
		}
		for _, v := range side.requested {
			name := strings.TrimSpace(v)
			if !slices.Contains(side.provided, name) {
				return out, fmt.Errorf("unsupported requiresRuntime.%s %q", side.name, name)
			}
			*side.dest = append(*side.dest, name)
		}
		slices.Sort(*side.dest)
		*side.dest = slices.Compact(*side.dest)
	}
	return out, nil
}

func sharedRuntime(r *RuntimeRequirements) (*RuntimeRequirements, error) {
	if r == nil {
		return nil, nil
	}
	clean, err := r.Normalize()
	if err != nil {
		return nil, err
	}
	if len(clean.Server) == 0 {
		return nil, nil
	}
	return &clean, nil
}

func matchesRuntime(a, b *RuntimeRequirements) bool {
	if a == nil || b == nil {
		return a == b
	}
	return slices.Equal(a.Client, b.Client) && slices.Equal(a.Server, b.Server)
}
