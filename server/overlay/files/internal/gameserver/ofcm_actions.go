package gameserver

import (
	"context"
	"encoding/json"
	"fmt"
	"strings"

	"rf4server/internal/proto"
	"rf4server/internal/tunnel"
)

// OfcmPreflightDecision is the generic map-request preflight result consumed
// by the core gameserver. The concrete policy is supplied by an overlay.
type OfcmPreflightDecision struct {
	Allow  bool
	Reason string
	Body   []byte
}

// OfcmEventSink is an optional overlay hook. Core request dispatch only knows
// these generic lifecycle and preflight operations.
type OfcmEventSink interface {
	OnSessionOpened(userID int64, sessionID uint64, contentHash string)
	OnSessionClosed(userID int64, sessionID uint64)
	OnRequest(userID int64, cmd string, body []byte)
	BeforeRequest(userID int64, cmd string, body []byte) OfcmPreflightDecision
}

// ServerActionExecutor executes a trusted overlay action. The core server does
// not import the concrete action protocol or Mod loader.
type ServerActionExecutor interface {
	ExecuteServerAction(ctx context.Context, modID string, actionType string, payload json.RawMessage) error
}

type ServerRPCExecutor interface {
	ExecuteServerRPC(ctx context.Context, request tunnel.RPCRequest) (json.RawMessage, error)
}

func (s *Server) SetOfcmEventSink(sink OfcmEventSink) {
	s.ofcmMu.Lock()
	s.ofcmEvents = sink
	s.ofcmMu.Unlock()
}

func (s *Server) SetActionExecutor(executor ServerActionExecutor) {
	s.ofcmMu.Lock()
	s.actionExecutor = executor
	s.ofcmMu.Unlock()
}

func (s *Server) SetRPCExecutor(executor ServerRPCExecutor) {
	s.ofcmMu.Lock()
	s.rpcExecutor = executor
	s.ofcmMu.Unlock()
}

func (s *Server) ExecuteServerAction(ctx context.Context, modID, actionType string, payload json.RawMessage) error {
	return s.executeServerAction(ctx, modID, actionType, payload)
}

func (s *Server) executeServerAction(ctx context.Context, modID, actionType string, payload json.RawMessage) error {
	s.ofcmMu.RLock()
	executor := s.actionExecutor
	s.ofcmMu.RUnlock()
	if executor == nil {
		return fmt.Errorf("server action executor unavailable")
	}
	return executor.ExecuteServerAction(ctx, modID, actionType, payload)
}

func (s *Server) emitOfcmSessionOpened(sess *Session) {
	if sess == nil {
		return
	}
	s.ofcmMu.RLock()
	sink := s.ofcmEvents
	s.ofcmMu.RUnlock()
	if sink != nil {
		contentHash := ""
		if sess.Metadata != nil {
			contentHash = sess.Metadata.ContentHash
		}
		sink.OnSessionOpened(sess.Userid, sess.ID, contentHash)
	}
}

func (s *Server) emitOfcmSessionClosed(sess *Session) {
	if sess == nil {
		return
	}
	s.ofcmMu.RLock()
	sink := s.ofcmEvents
	s.ofcmMu.RUnlock()
	if sink != nil {
		sink.OnSessionClosed(sess.Userid, sess.ID)
	}
}

func (s *Server) ofcmPreflight(ctx *Ctx) OfcmPreflightDecision {
	if ctx == nil || ctx.Sess == nil {
		return OfcmPreflightDecision{Allow: true}
	}
	switch ctx.Key() {
	case "1/12", "1/13", "1/14":
	default:
		return OfcmPreflightDecision{Allow: true}
	}
	s.ofcmMu.RLock()
	sink := s.ofcmEvents
	s.ofcmMu.RUnlock()
	if sink == nil {
		return OfcmPreflightDecision{Allow: true}
	}
	return sink.BeforeRequest(ctx.Sess.Userid, ctx.Key(), append([]byte(nil), ctx.Body...))
}

func (s *Server) emitOfcmRequest(ctx *Ctx) {
	if ctx == nil || ctx.Sess == nil {
		return
	}
	s.ofcmMu.RLock()
	sink := s.ofcmEvents
	s.ofcmMu.RUnlock()
	if sink != nil {
		sink.OnRequest(ctx.Sess.Userid, ctx.Key(), append([]byte(nil), ctx.Body...))
	}
}

// GrantModItem is the narrow server-side bridge used by a trusted overlay.
// It keeps inventory mutation and client item-tree pushes inside core.
func (s *Server) GrantModItem(ctx context.Context, userID int64, itemID, container string, count int64) error {
	if userID <= 0 || strings.TrimSpace(itemID) == "" || count <= 0 || count > 10000 {
		return fmt.Errorf("invalid grantItem request")
	}
	if container == "" {
		container = "backpack"
	}
	switch container {
	case "backpack", "rig", "house":
	default:
		return fmt.Errorf("grantItem container not allowed: %s", container)
	}
	items, err := s.grantItemUnits(ctx, userID, strings.TrimSpace(itemID), container, count)
	if err != nil {
		return err
	}
	for _, sess := range s.sessionsForUID(userID) {
		for _, item := range items {
			if tree, treeErr := s.ItemToTree(ctx, item); treeErr == nil {
				sess.Push(4, 22, proto.Args(proto.S("61"), tree))
			}
		}
	}
	return nil
}

// ConsumeModItem is the narrow server-side bridge used by a trusted overlay.
func (s *Server) ConsumeModItem(ctx context.Context, userID int64, guid string, count int64) error {
	if userID <= 0 || strings.TrimSpace(guid) == "" || count <= 0 || count > 10000 {
		return fmt.Errorf("invalid consumeItem request")
	}
	row, err := s.DB.GetItemByGUID(ctx, strings.TrimSpace(guid))
	if err != nil || row == nil || row.UID != userID {
		return fmt.Errorf("consumeItem target not owned by user")
	}
	took, err := s.consumeItemQtyErr(ctx, row, count)
	if err != nil {
		return fmt.Errorf("consumeItem failed: %w", err)
	}
	if took <= 0 {
		return fmt.Errorf("consumeItem failed: no items consumed")
	}
	for _, sess := range s.sessionsForUID(userID) {
		sess.Push4_21([]string{row.GUID})
		if row.Qty > 0 {
			if tree, treeErr := s.ItemToTree(ctx, row); treeErr == nil {
				sess.Push(4, 22, proto.Args(proto.S("61"), tree))
			}
		}
	}
	return nil
}

// PublishOfcmEvent pushes an overlay-neutral event to every active session of one user.
func (s *Server) PublishOfcmEvent(userID int64, modID, eventName string, payload json.RawMessage) error {
	return s.PublishOfcmEventContext(context.Background(), userID, modID, eventName, payload)
}

// PublishOfcmEventContext routes an OFCM event through the shared RF4SS event
// hook so action cancellation and per-tunnel delivery stay in one place.
func (s *Server) PublishOfcmEventContext(ctx context.Context, userID int64, modID, eventName string, payload json.RawMessage) error {
	if userID <= 0 {
		return fmt.Errorf("invalid OFCM event user")
	}
	eventName = strings.TrimSpace(eventName)
	modID = strings.TrimSpace(modID)
	if eventName == "" || len(eventName) > 128 || len(modID) > 256 {
		return fmt.Errorf("invalid OFCM event identity")
	}
	if len(payload) == 0 {
		payload = json.RawMessage(`{}`)
	}
	if len(payload) > 64<<10 {
		return fmt.Errorf("OFCM event payload too large")
	}
	sessions := s.sessionsForUID(userID)
	if len(sessions) == 0 {
		return fmt.Errorf("OFCM event target is offline: %d", userID)
	}
	event := tunnel.ServerEvent{UserID: userID, ModID: modID, Event: eventName, Payload: payload}
	return s.PublishServerEventContext(ctx, event)
}

// SendModChat is the narrow server-side bridge used by a trusted overlay.
func (s *Server) SendModChat(userID int64, message string) error {
	message = strings.TrimSpace(message)
	if userID <= 0 || message == "" || len(message) > 1024 {
		return fmt.Errorf("invalid chat request")
	}
	for _, sess := range s.sessionsForUID(userID) {
		sess.pushSystemChat(message)
	}
	return nil
}
