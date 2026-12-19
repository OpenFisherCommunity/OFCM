package gameserver

import (
	"context"
	"errors"
	"testing"

	"rf4server/internal/config"
	"rf4server/internal/logging"
	"rf4server/internal/tunnel"
)

func TestPublishServerEventContextCancelsBlockedGateway(t *testing.T) {
	gatewayConn, serverConn := ofcmTunnelPair(t)
	t.Cleanup(func() { _ = gatewayConn.Close() })
	t.Cleanup(func() { _ = serverConn.Close() })

	srv := NewServer(config.Game{}, logging.Discard(), nil)
	sess := newSession(srv, 42, "token", 1000001, serverConn)
	sess.admitted.Store(true)
	srv.mu.Lock()
	srv.sessions[sess.ID] = sess
	srv.mu.Unlock()

	ctx, cancel := context.WithCancel(t.Context())
	cancel()
	err := srv.PublishServerEventContext(ctx, tunnel.ServerEvent{
		UserID: 1000001,
		Event:  "ofcm.notification",
	})
	if !errors.Is(err, context.Canceled) {
		t.Fatalf("event cancellation: %v", err)
	}
}
