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
	profile, found, err := s.DB.OfcmFishProfile(ctx, userID, fishKey)
	return profile, err == nil && found
}

func ofcmSettleStatics(profile store.OfcmFishProfile) [6]int64 {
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
	return [6]int64{
		f0,
		f1,
		f2,
		int64(math.Round(float64(f2) * 1.25)),
		int64(math.Round(float64(f2) * 1.1)),
		int64(math.Round(float64(f2) * 1.2)),
	}
}
