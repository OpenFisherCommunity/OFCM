package gameserver

import (
	"context"
	"encoding/json"
	"maps"
	"slices"

	"rf4server/internal/store"
)

// Resolve both ways. A stock fish can be placed on another stock water,
// but a package cannot supply the model or weight for that native key.
func resolvePlacedFish(ctx context.Context, db *store.DB, uid int64, p store.Placement) (store.OfcmFishProfile, bool, error) {
	var none store.OfcmFishProfile
	if p.Amount < 1 || p.Amount > 100 {
		return none, false, nil
	}
	a, custom, err := db.OfcmFishProfile(ctx, uid, p.Key)
	if err != nil {
		return none, false, err
	}
	if p.Provider == store.NativeOwner {
		if custom || p.SourceHash != store.NativeCatalog || p.SourceID != p.Key {
			return none, false, nil
		}
		var ok bool
		err = db.SQL.QueryRowContext(ctx, store.NativeWeightLookup, p.Key).Scan(&ok)
		return none, ok, err
	}
	var meta struct{ ExportFish string }
	if !custom || a.ModID != p.Provider || a.ContentID != p.SourceID || a.ContentHash != p.SourceHash ||
		a.MinWeightG <= 0 || a.MaxWeightG < a.MinWeightG ||
		json.Unmarshal([]byte(a.PropertiesJSON), &meta) != nil || meta.ExportFish != "true" {
		return none, false, nil
	}
	var native bool
	err = db.SQL.QueryRowContext(ctx, "SELECT EXISTS(SELECT 1 FROM species_weight WHERE fish_key=?)", p.Key).Scan(&native)
	return a, !native, err
}

// Optional server links never alter the authored map or its required roster.
// Build a fresh snapshot when either the rules or this player's binding changes.
// In-flight readers keep an immutable view; no global species table is mutated.
func (w *islandWater) withPlacements(ctx context.Context, db *store.DB, uid int64, m store.OfcmContentMatch) (*islandWater, error) {
	links, err := store.ActivePlacements(ctx, db.SQL, uid, "fish", m.ContentID, "")
	if err != nil {
		return nil, err
	}
	var route waterRoute
	_ = json.Unmarshal([]byte(m.PropertiesJSON), &route)
	keys, err := db.OFCMNativeOverrides(ctx, route.Location, true)
	if err != nil {
		return nil, err
	}
	if slices.Equal(links, w.links) && slices.Equal(keys, w.adminKeys) {
		return w, nil
	}
	base := w
	if w.base != nil {
		base = w.base
	}
	if len(links) == 0 && len(keys) == 0 {
		return base, nil
	}
	next := *base
	next.base = base
	next.links = links
	next.adminKeys = keys
	next.roster = slices.Clone(base.roster)
	next.Zones = slices.Clone(base.Zones)
	for i, z := range next.Zones {
		next.Zones[i].Weights = maps.Clone(z.Weights)
	}
	next.profiles = maps.Clone(base.profiles)
	next.diets = maps.Clone(base.diets)
	if next.profiles == nil {
		next.profiles = make(map[string]store.OfcmFishProfile)
	}
	if next.diets == nil {
		next.diets = make(map[string][]string)
	}
	original := map[string]bool{}
	for _, row := range base.roster {
		original[row.FishKey] = true
	}
	for _, p := range links {
		if p.Owner != m.ModID || p.MapHash != m.ContentHash || original[p.Key] {
			continue
		}
		i := slices.IndexFunc(next.Zones, func(z islandHabitat) bool { return z.ID == p.Target })
		if i < 0 || p.Amount < 1 || p.Amount > 100 {
			continue
		}
		profile, valid, err := resolvePlacedFish(ctx, db, uid, p)
		if err != nil {
			return nil, err
		}
		if !valid {
			continue
		}
		if !slices.ContainsFunc(next.roster, func(row store.FishRosterRow) bool { return row.FishKey == p.Key }) {
			if len(next.roster) >= 256 {
				continue
			}
			next.roster = append(next.roster, store.FishRosterRow{FishKey: p.Key, Catches: 1})
			if p.Provider != store.NativeOwner {
				next.profiles[p.Key] = profile
				next.diets[p.Key] = declaredBaits(profile)
			}
		}
		next.Zones[i].Weights[p.Key] = float64(p.Amount)
	}
	// An explicit admin addition is lake-wide. Authored species keep their
	// original habitats and zero-weight exclusions. Manual paint/zone rules
	// still run on the merged roster, with the override weight applied once.
	for _, key := range keys {
		if original[key] {
			continue
		}
		if !slices.ContainsFunc(next.roster, func(row store.FishRosterRow) bool { return row.FishKey == key }) {
			if len(next.roster) >= 256 {
				continue
			}
			next.roster = append(next.roster, store.FishRosterRow{FishKey: key, Catches: 1})
		}
		for i := range next.Zones {
			if _, exists := next.Zones[i].Weights[key]; !exists {
				next.Zones[i].Weights[key] = 1
			}
		}
	}
	return &next, nil
}

// Keep the stock weights and existing zone rules. Only add new candidates
// after resolving the cast's own location, never to the shared roster cache.
func (s *Server) nativePlacedRoster(ctx context.Context, c fishRollContext, loc string, base []*store.FishRosterRow) ([]*store.FishRosterRow, error) {
	links, err := store.NativeFishLinks(ctx, s.DB.SQL, c.uid, loc)
	if err != nil || len(links) == 0 {
		return base, err
	}
	seen := map[string]bool{}
	for _, r := range base {
		seen[r.FishKey] = true
	}
	hits := map[string]bool{store.WholeWater: true}
	if !c.playerPosOnly {
		for _, z := range resolveFishZones(s.fishZonesFor(ctx, loc), c) {
			if z.Mode == "boost" {
				hits[store.NativeZoneID(z.ID)] = true
			}
		}
	}
	extra := map[string]*store.FishRosterRow{}
	rows := slices.Clone(base)
	for _, p := range links {
		if p.Owner != store.NativeOwner || p.MapHash != store.NativeCatalog || !hits[p.Target] || seen[p.Key] {
			continue
		}
		a, ok, err := resolvePlacedFish(ctx, s.DB, c.uid, p)
		if err != nil {
			return nil, err
		}
		if !ok {
			continue
		}
		if p.Provider != store.NativeOwner {
			if diet := declaredBaits(a); len(diet) > 0 && len(c.baits) > 0 && !matchesDiet(diet, c.baits) {
				continue
			}
		}
		if prior := extra[p.Key]; prior != nil {
			prior.Catches = max(prior.Catches, float64(p.Amount))
			continue
		}
		row := &store.FishRosterRow{FishKey: p.Key, Catches: float64(p.Amount)}
		rows = append(rows, row)
		extra[p.Key] = row
	}
	return rows, nil
}
