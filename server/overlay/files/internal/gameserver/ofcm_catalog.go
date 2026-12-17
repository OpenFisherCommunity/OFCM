package gameserver

import (
	"context"
	"time"

	"rf4server/internal/store"
)

// Realtime inventory can beat the HTTP catalog request. Wait once, outside
// database transactions. On timeout keep unbound items out of all responses;
// an optional mod must not prevent loading an otherwise native backpack.
func (s *Session) awaitOfcmInventory() {
	if s.Metadata == nil || s.Metadata.LoginEpoch <= 0 {
		return
	}
	s.ofcmCatalogOnce.Do(func() {
		ctx, cancel := context.WithTimeout(context.Background(), 4*time.Second)
		defer cancel()
		ctx = store.WithLoginCatalog(ctx, s.Metadata.LoginEpoch)
		for {
			pending, err := s.Srv.DB.LoginCatalogPending(ctx, s.Userid)
			if err != nil || !pending {
				return
			}
			select {
			case <-s.Done():
				return
			case <-ctx.Done():
				return
			case <-time.After(35 * time.Millisecond):
			}
		}
	})
}
