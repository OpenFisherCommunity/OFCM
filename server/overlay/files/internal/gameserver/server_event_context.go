package gameserver

import (
	"context"
	"encoding/json"
	"errors"
	"strings"

	"rf4server/internal/tunnel"
)

// PublishServerEventContext is the context-aware companion to the upstream
// PublishServerEvent hook. It keeps the overlay on the same per-tunnel route
// while allowing a canceled Mod action to stop waiting on a slow gateway.
func (s *Server) PublishServerEventContext(ctx context.Context, event tunnel.ServerEvent) error {
	if ctx == nil {
		ctx = context.Background()
	}
	if event.UserID <= 0 || strings.TrimSpace(event.Event) == "" {
		return errors.New("invalid server event target or name")
	}
	payload, err := json.Marshal(event)
	if err != nil {
		return err
	}
	s.mu.Lock()
	targets := make(map[*tunnel.Conn]uint64)
	for _, sess := range s.sessions {
		if sess == nil || sess.Userid != event.UserID || sess.tunnel == nil || !sess.admitted.Load() || sess.Closed() {
			continue
		}
		targets[sess.tunnel] = sess.ID
	}
	s.mu.Unlock()
	if len(targets) == 0 {
		return ErrEventTargetOffline
	}
	var failures []error
	for conn, sid := range targets {
		if err := conn.WriteRecordContext(ctx, tunnel.TypeServerEvent, sid, payload); err != nil {
			failures = append(failures, err)
		}
	}
	return errors.Join(failures...)
}
