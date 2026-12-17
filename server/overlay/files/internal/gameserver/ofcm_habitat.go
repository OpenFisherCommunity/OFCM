package gameserver

import (
	"context"
	"encoding/json"
	"fmt"
	"math"
	"time"

	"rf4server/internal/store"
)

// The catalog owns the fish. A water owns only its local abundance and
// environmental response. Legacy rosters without habitat entries still work.
type fishHabitat struct {
	provider   string
	Source     string
	DepthM     []float64
	Activity   []float64
	RainFactor float64
}

func (w *islandWater) validateHabitats() error {
	if len(w.habitats) == 0 {
		return nil
	}
	if len(w.roster) > 256 || len(w.roster) != len(w.habitats) {
		return fmt.Errorf("incomplete_water_habitats")
	}
	for _, row := range w.roster {
		p := w.habitats[row.FishKey]
		if (p.Source != "native" && p.Source != "pack") || len(p.DepthM) != 2 || p.DepthM[0] < 0 ||
			p.DepthM[1] <= p.DepthM[0] || p.DepthM[1] > 300 || len(p.Activity) != 6 ||
			p.RainFactor < 0.1 || p.RainFactor > 5 {
			return fmt.Errorf("invalid_water_habitat: %s", row.FishKey)
		}
		for _, value := range p.Activity {
			if value < 0.05 || value > 5 {
				return fmt.Errorf("invalid_water_activity: %s", row.FishKey)
			}
		}
		reachable := false
		for _, area := range w.Zones {
			if area.Weights[row.FishKey] > 0 {
				reachable = true
				break
			}
		}
		if !reachable {
			return fmt.Errorf("unreachable_water_species: %s", row.FishKey)
		}
	}
	return nil
}

// Resolve once before publishing the visit. A typo, a disabled mod or a
// collision must never silently select a different profile for a cast.
func (w *islandWater) bindSpecies(ctx context.Context, db *store.DB, uid int64, m store.OfcmContentMatch) error {
	if len(w.habitats) == 0 {
		return nil
	}
	profiles := make(map[string]store.OfcmFishProfile)
	diets := make(map[string][]string)
	for _, row := range w.roster {
		key := row.FishKey
		// Observed extrema may be NULL for sea fish. Both stock sampling
		// paths can use grade lines; existence alone reserves the name.
		var native, measured bool
		if err := db.SQL.QueryRowContext(ctx, `
			SELECT COUNT(*) > 0, COUNT(CASE WHEN min_g > 0 AND max_g >= min_g THEN 1 END) > 0
			FROM species_weight WHERE fish_key=?`, key).Scan(&native, &measured); err != nil {
			return err
		}
		profile, custom, err := db.OfcmFishProfile(ctx, uid, key)
		if err != nil {
			return err
		}
		if w.habitats[key].Source == "native" {
			if !native || custom {
				return fmt.Errorf("invalid_native_species: %s", key)
			}
			if !measured {
				q, t, b := db.GradeLines(ctx, key)
				if q == nil || t == nil || b == nil || *q <= 0 || *q >= *t || *t >= *b {
					return fmt.Errorf("missing_native_weight_model: %s", key)
				}
			}
			continue
		}
		provider := w.habitats[key].provider
		validOwner := profile.ModID == m.ModID && profile.ContentHash == m.ContentHash
		if provider != "" {
			var props struct {
				Export string `json:"exportFish"`
			}
			validOwner = provider != m.ModID && provider == profile.ModID && json.Unmarshal([]byte(profile.PropertiesJSON), &props) == nil && props.Export == "true"
		}
		if native || !custom || !validOwner ||
			profile.MinWeightG <= 0 || profile.MaxWeightG < profile.MinWeightG {
			return fmt.Errorf("invalid_pack_species: %s (%s, provider %s)", key, m.ModID, provider)
		}
		profiles[key] = profile
		diets[key] = declaredBaits(profile)
	}
	w.profiles = profiles
	w.diets = diets
	return nil
}

type habitatSample struct{ depth, hour, rain float64 }

func (w *islandWater) conditions(c fishRollContext, h *islandHabitat) habitatSample {
	now := c.now
	if now.IsZero() {
		now = time.Now()
	}
	at := float64(now.Unix()-worldDayEpochUnix)/realSecPerGameHour + float64(now.Nanosecond())/float64(time.Second)/realSecPerGameHour
	sample := habitatSample{depth: h.DepthM, hour: at - 24*math.Floor(at/24)}
	if w.Grid != nil {
		sample.depth = w.Grid.sample(c.x, c.z)
	}
	if w.Climate != nil {
		if hour, ok := w.Climate.around(at).at(at); ok {
			sample.rain = hour.rain
		}
	}
	return sample
}

// Blend adjacent four-hour anchors, including 20:00 -> midnight. A fish
// off its preferred shelf stays possible; a zone weight of zero excludes it.
func (p fishHabitat) factor(s habitatSample) float64 {
	i := int(s.hour / 4)
	a := s.hour/4 - float64(i)
	daily := (1-a)*p.Activity[i] + a*p.Activity[(i+1)%6]
	gap := max(0, p.DepthM[0]-s.depth, s.depth-p.DepthM[1])
	shelf := 0.12 + 0.88/(1+gap*gap)
	return daily * shelf * (1 + s.rain*(p.RainFactor-1))
}
