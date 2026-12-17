package gameserver

import (
	"context"
	"encoding/json"
	"strings"

	"rf4server/internal/store"
)

// Stock definitions always win. Resolve a mod lure through the current
// player's numeric binding, using the donor only for the native rule syntax.
// Catches and inventory must retain the custom item ID.
func (s *Server) ruleBaitForOwner(ctx context.Context, uid int64, id string) (ruleBait, bool) {
	if base, ok := s.loadRuleBait(ctx, id); ok || uid <= 0 || !strings.Contains(id, ".") {
		return base, ok
	}
	def, err := s.DB.GetItemDefByItemID(store.WithItemOwner(ctx, uid), id)
	if err != nil || def == nil || def.ContentHash == "" || (def.Category != 17 && def.Category != 27) {
		return ruleBait{}, false
	}
	var model string
	if err = s.DB.SQL.QueryRowContext(ctx, `SELECT base.item_id FROM ofcm_item_definition d
        JOIN item_def base ON base.item_id=json_extract(d.config_json,'$.templateSystemId')
        WHERE d.content_hash=? AND d.item_id=? AND d.category=base.category`, def.ContentHash, def.ItemID).Scan(&model); err != nil {
		return ruleBait{}, false
	}
	b, ok := s.loadRuleBait(ctx, model)
	if !ok {
		return ruleBait{}, false
	}
	b.id = id
	var fields struct {
		Lure *int64 `json:"mbemakijdeh"`
		Bait *int64 `json:"fopbhlmkcpe"`
	}
	if json.Unmarshal([]byte(def.AttrsJSON), &fields) == nil {
		if fields.Lure != nil {
			b.lureType = *fields.Lure
		}
		if fields.Bait != nil {
			b.baitType = *fields.Bait
		}
	}
	return b, true
}

// The installed contract preserves the typed array. Older negotiated
// definitions only exposed the public Baits list as a CSV property.
func declaredBaits(profile store.OfcmFishProfile) []string {
	var data struct{ Baits []string }
	if json.Unmarshal([]byte(profile.DataJSON), &data) != nil || len(data.Baits) == 0 {
		var p struct{ Baits string }
		if json.Unmarshal([]byte(profile.PropertiesJSON), &p) != nil || p.Baits == "" {
			return nil
		}
		data.Baits = strings.Split(p.Baits, ",")
	}
	var result []string
	for _, raw := range data.Baits {
		if id := strings.TrimSpace(raw); id != "" {
			result = append(result, id)
		}
	}
	return result
}

func matchesDiet(diet []string, presented []string) bool {
	for _, id := range presented {
		for _, want := range diet {
			if canonicalBaitID(id) == canonicalBaitID(want) {
				return true
			}
		}
	}
	return false
}

func (s *Server) ofcmDeclaredBaits(ctx context.Context, uid int64, key string) []string {
	if owner, ok := s.ofcmWaters.Load(uid); ok {
		if w := owner.(*Session).ofcmVisit().Water; w != nil && w.profiles != nil {
			if _, listed := w.habitats[key]; listed {
				return w.diets[key]
			}
		}
	}
	profile, ok := s.ofcmFishProfile(ctx, uid, key)
	if !ok {
		return nil
	}
	return declaredBaits(profile)
}
