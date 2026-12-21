package gameserver

import (
	"encoding/binary"
	"encoding/json"
	"errors"
	"fmt"
	"math"
	"strings"

	"rf4server/internal/ofcmcontent"
	"rf4server/internal/store"
)

// Immutable, session-owned bathymetry and habitat. No static lake table or
// global roster cache is changed by entering a community map.
type islandRect struct{ X, Z, SX, SZ float64 }
type islandRock struct{ X, Z, Radius float64 }
type islandHabitat struct {
	islandRect
	ID      string
	DepthM  float64
	Weights map[string]float64
}

// Samples come from the same TerrainData as the packaged scene. DepthCM is
// row-major int16 LE (+X, then +Z); negative values are above the surface.
type islandGrid struct {
	X, Z, Step    float64
	Width, Height int
	DepthCM       []byte
}

func (g *islandGrid) covers(b islandRect) bool {
	if g == nil || g.Width < 2 || g.Height < 2 || g.Width > 1025 || g.Height > 1025 || g.Step <= 0 || g.Step > 100 || len(g.DepthCM) != 2*g.Width*g.Height {
		return false
	}
	return g.X <= b.X-b.SX/2 && g.Z <= b.Z-b.SZ/2 &&
		g.X+float64(g.Width-1)*g.Step >= b.X+b.SX/2 && g.Z+float64(g.Height-1)*g.Step >= b.Z+b.SZ/2
}
func (g *islandGrid) sample(x, z float64) float64 {
	u, v := (x-g.X)/g.Step, (z-g.Z)/g.Step
	if !(u >= 0 && u <= float64(g.Width-1) && v >= 0 && v <= float64(g.Height-1)) {
		return 0
	}
	i, j := min(int(u), g.Width-2), min(int(v), g.Height-2)
	u -= float64(i)
	v -= float64(j)
	read := func(offset int) float64 {
		return float64(int16(binary.LittleEndian.Uint16(g.DepthCM[2*(i+j*g.Width+offset):]))) / 100
	}
	// TerrainCollider splits the square on the (0,0)-(1,1) diagonal.
	if u <= v {
		return (1-v)*read(0) + (v-u)*read(g.Width) + u*read(g.Width+1)
	}
	return (1-u)*read(0) + (u-v)*read(1) + v*read(g.Width+1)
}

func (w *islandWater) depth(x, z float64) float64 {
	h := w.at(x, z)
	if h == nil {
		return 0
	}
	if w.Grid != nil {
		return w.Grid.sample(x, z)
	}
	return h.DepthM
}

type islandWater struct {
	adminKeys []string
	base      *islandWater
	links     []store.Placement
	Transport *waterTransport
	Services  *waterServices
	Climate   *waterClimate
	roster    []store.FishRosterRow
	habitats  map[string]fishHabitat
	profiles  map[string]store.OfcmFishProfile
	diets     map[string][]string
	Grid      *islandGrid
	Version   int
	DryRects  []islandRect
	Islands   []islandRock
	Zones     []islandHabitat
	bounds    islandRect
}

func (r islandRect) valid() bool {
	return math.Abs(r.X) <= 100000 && math.Abs(r.Z) <= 100000 && r.SX > 0 && r.SX <= 5000 && r.SZ > 0 && r.SZ <= 5000
}
func (r islandRect) has(x, z float64) bool {
	return math.Abs(r.X-x) <= r.SX/2 && math.Abs(r.Z-z) <= r.SZ/2
}
func (r islandRect) contains(t islandRect) bool {
	return t.valid() && math.Abs(r.X-t.X)*2+t.SX <= r.SX && math.Abs(r.Z-t.Z)*2+t.SZ <= r.SZ
}

func readIslandWater(data string) (*islandWater, error) {
	var d struct {
		PointsOfInterest []waterCounter
		WaterRects       []islandRect
		WaterRuntime     *islandWater
		FishRoster       []struct {
			FishKey       string
			ProviderModID string `json:"providerModId"`
			Weight        float64
			Habitat       *fishHabitat
		}
		Spawn struct{ Position []float64 }
	}
	invalid := errors.New("invalid_water_runtime")
	if len(data) > ofcmcontent.MaxMapContentDataBytes || json.Unmarshal([]byte(data), &d) != nil || len(d.WaterRects) != 1 || !d.WaterRects[0].valid() {
		return nil, invalid
	}
	w := d.WaterRuntime
	if w == nil || w.Version != 1 || len(w.Zones) < 1 || len(w.Zones) > 128 || len(w.DryRects)+len(w.Islands) > 512 {
		return nil, invalid
	}
	if w.Services != nil {
		if err := w.Services.bind(d.PointsOfInterest); err != nil {
			return nil, err
		}
	} else {
		for _, poi := range d.PointsOfInterest {
			if poi.Interaction == "boatstation" {
				return nil, errors.New("invalid_water_boatstation")
			}
		}
	}
	w.bounds = d.WaterRects[0]
	if w.Transport != nil && !w.Transport.valid(w.bounds) {
		return nil, invalid
	}
	if w.Services != nil && len(w.Services.TicketItemIDs) > 0 {
		if w.Transport == nil {
			return nil, invalid
		}
		kinds := map[string]bool{}
		for _, vehicle := range w.Transport.Vehicles {
			if w.Services.TicketItemIDs[vehicle.Kind] == "" {
				return nil, invalid
			}
			kinds[vehicle.Kind] = true
		}
		if len(kinds) != len(w.Services.TicketItemIDs) {
			return nil, invalid
		}
	}
	if w.Grid != nil && !w.Grid.covers(w.bounds) {
		return nil, invalid
	}
	if len(d.Spawn.Position) != 3 || !w.bounds.has(d.Spawn.Position[0], d.Spawn.Position[2]) {
		return nil, invalid
	}
	for _, r := range w.DryRects {
		if !w.bounds.contains(r) {
			return nil, invalid
		}
	}
	for _, r := range w.Islands {
		if !w.bounds.contains(islandRect{r.X, r.Z, r.Radius * 2, r.Radius * 2}) {
			return nil, invalid
		}
	}
	species := make(map[string]bool)
	for _, row := range d.FishRoster {
		if strings.TrimSpace(row.FishKey) == "" || species[row.FishKey] || !(row.Weight > 0 && row.Weight <= 1e6) {
			return nil, invalid
		}
		species[row.FishKey] = true
		if row.ProviderModID != "" && (row.Habitat == nil || row.Habitat.Source != "pack") {
			return nil, fmt.Errorf("invalid water provider %s for %s", row.ProviderModID, row.FishKey)
		}
		if row.Habitat != nil {
			row.Habitat.provider = row.ProviderModID
			if w.habitats == nil {
				w.habitats = make(map[string]fishHabitat)
			}
			w.habitats[row.FishKey] = *row.Habitat
		}
		w.roster = append(w.roster, store.FishRosterRow{FishKey: row.FishKey, Catches: row.Weight})
	}
	seen := map[string]bool{}
	area := 0.0
	for i, z := range w.Zones {
		if !w.bounds.contains(z.islandRect) || strings.TrimSpace(z.ID) == "" || len(z.ID) > 64 || seen[z.ID] || z.DepthM < .2 || z.DepthM > 300 || len(z.Weights) == 0 {
			return nil, invalid
		}
		seen[z.ID] = true
		for k, v := range z.Weights {
			if !species[k] || v <= 0 || v > 100 {
				return nil, invalid
			}
		}
		for _, b := range w.Zones[:i] {
			if math.Abs(b.X-z.X)*2 < b.SX+z.SX && math.Abs(b.Z-z.Z)*2 < b.SZ+z.SZ {
				return nil, invalid
			}
		}
		area += z.SX * z.SZ
	}
	if math.Abs(area-w.bounds.SX*w.bounds.SZ) > 1e-6 {
		return nil, invalid
	}
	if err := w.validateHabitats(); err != nil {
		return nil, err
	}
	return w, nil
}

// Shared edges are assigned to the first declared zone. Land always wins.
func (w *islandWater) at(x, z float64) *islandHabitat {
	if w == nil || !w.bounds.has(x, z) {
		return nil
	}
	for _, r := range w.DryRects {
		if r.has(x, z) {
			return nil
		}
	}
	for _, r := range w.Islands {
		if math.Hypot(r.X-x, r.Z-z) <= r.Radius {
			return nil
		}
	}
	if w.Grid != nil && w.Grid.sample(x, z) <= 0 {
		return nil
	}
	for i := range w.Zones {
		if w.Zones[i].has(x, z) {
			return &w.Zones[i]
		}
	}
	return nil
}

// A session still owns the native travel address; only the active map
// can scope a roll. Native gear, diets and admin rules run normally.
func (s *Server) ofcmWaterFor(uid int64, loc string) *islandWater {
	if s == nil || uid <= 0 || loc == "" {
		return nil
	}
	owner, ok := s.ofcmWaters.Load(uid)
	if !ok {
		return nil
	}
	sess := owner.(*Session)
	if sess.Closed() {
		return nil
	}
	v := sess.ofcmVisit()
	if v.Key == loc {
		return v.Water
	}
	return nil
}

// Don't query the union of historical packs when a visit has pinned one
// specific definition. Each roll may freely transform its own weights.
func (w *islandWater) rows() []*store.FishRosterRow {
	rows := make([]*store.FishRosterRow, len(w.roster))
	for i, source := range w.roster {
		row := source
		rows[i] = &row
	}
	return rows
}

func (w *islandWater) candidates(c fishRollContext, keys []string, weights []float64) ([]string, []float64) {
	h := w.at(c.x, c.z)
	if h == nil || !c.hasPos || c.playerPosOnly {
		return nil, nil
	}
	ids := make([]string, 0, len(keys))
	out := make([]float64, 0, len(keys))
	var sample habitatSample
	if w.habitats != nil {
		sample = w.conditions(c, h)
	}
	for i, k := range keys {
		if factor := h.Weights[k]; factor > 0 && weights[i] > 0 {
			// Explicit pack diets apply even on servers with stock bait rules off.
			if diet := w.diets[k]; len(diet) != 0 && len(c.baits) != 0 && !matchesDiet(diet, c.baits) {
				continue
			}
			if profile, ok := w.habitats[k]; ok {
				factor *= profile.factor(sample)
			}
			ids = append(ids, k)
			out = append(out, weights[i]*factor)
		}
	}
	return ids, out
}
