package gameserver

import (
	"context"
	"math"

	"rf4server/internal/store"
)

func (s *Server) waterWithinForOfcm(
	ctx context.Context,
	userID int64,
	loc string,
	x, z, reach float64,
) (bool, bool) {
	if s != nil && s.DB != nil && userID > 0 {
		rects, found, err := s.DB.OfcmWaterRects(ctx, userID, loc)
		if err == nil && found {
			return ofcmWaterWithin(rects, x, z, reach), true
		}
	}
	return waterWithin(loc, x, z, reach)
}

func ofcmWaterWithin(rects []store.OfcmWaterRect, x, z, reach float64) bool {
	for _, rect := range rects {
		dx := math.Max(math.Abs(x-rect.X)-rect.SX/2, 0)
		dz := math.Max(math.Abs(z-rect.Z)-rect.SZ/2, 0)
		if math.Hypot(dx, dz) <= reach {
			return true
		}
	}
	return false
}
