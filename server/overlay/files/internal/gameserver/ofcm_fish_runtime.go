package gameserver

import (
	"context"
	"math"

	"rf4server/internal/store"
)

func (s *Server) ofcmFishProfile(
	ctx context.Context,
	userID int64,
	fishKey string,
) (store.OfcmFishProfile, bool) {
	if s == nil || s.DB == nil || userID <= 0 || fishKey == "" {
		return store.OfcmFishProfile{}, false
	}
	// Mixed rosters pin both positive and native (negative) lookups. Do not
	// rejoin the content tables on every bait, grade and size lookup.
	if owner, ok := s.ofcmWaters.Load(userID); ok {
		if w := owner.(*Session).ofcmVisit().Water; w != nil && w.profiles != nil {
			if _, listed := w.habitats[fishKey]; listed {
				profile, custom := w.profiles[fishKey]
				return profile, custom
			}
		}
	}
	profile, found, err := s.DB.OfcmFishProfile(ctx, userID, fishKey)
	return profile, err == nil && found
}

// The fallback weight model and settlement share defaults for omitted lines.
func ofcmGradeLines(profile store.OfcmFishProfile) (int64, int64, int64) {
	f1 := profile.TrophyLineG
	if f1 <= 0 {
		f1 = profile.TrophyWeightG
	}
	if f1 <= 0 {
		f1 = 1600
	}
	f2 := profile.SuperTrophyLineG
	if f2 <= f1 {
		f2 = f1 * 5 / 3
	}
	f0 := profile.TrophyWeightG
	if f0 <= 0 {
		f0 = int64(math.Round(float64(f1) * 0.173))
	}
	return f0, f1, f2
}

func ofcmSettleStatics(profile store.OfcmFishProfile) [6]int64 {
	f0, f1, f2 := ofcmGradeLines(profile)
	return [6]int64{
		f0,
		f1,
		f2,
		int64(math.Round(float64(f2) * 1.25)),
		int64(math.Round(float64(f2) * 1.1)),
		int64(math.Round(float64(f2) * 1.2)),
	}
}

// Only explicitly authored fish have a hard display-weight interval. Native
// fish in the same water keep the stock gear, ratio and hunt models.
type ofcmSizeRange struct{ minG, maxG int64 }

func (s *Server) ofcmSize(c fishRollContext, key string) ofcmSizeRange {
	if w := s.ofcmWaterFor(c.uid, c.loc); w != nil {
		if p, ok := w.profiles[key]; ok {
			return ofcmSizeRange{p.MinWeightG, p.MaxWeightG}
		}
	}
	return ofcmSizeRange{}
}

// Intersect before sampling instead of clamping catches to the limit: a
// clamped tail would give the same maximum-weight record to many players.
func (r ofcmSizeRange) bounds(lo, hi, scale, capG float64) (float64, float64) {
	if r.maxG <= 0 {
		return lo, hi
	}
	upper := float64(r.maxG)
	if capG > 0 {
		upper = min(upper, math.Floor(capG))
	}
	return max(lo, float64(r.minG)/scale), min(hi, upper/scale)
}

// Gear and lure floors are part of the same law for sampling and inspection.
func (s *Server) ofcmSizeLines(c fishRollContext, key string, l *cachedGradeLines) {
	if size := s.ofcmSize(c, key); size.maxG > 0 {
		l.ofcmSize = size
		l.minG = &l.ofcmSize.minG
	}
}
