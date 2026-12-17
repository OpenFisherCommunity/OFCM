package gateway

import (
	"context"
	"encoding/json"

	"rf4server/internal/tunnel"
)

// SetServerEventSink receives overlay-neutral events pushed by gameserver.
func (m *TunnelManager) SetServerEventSink(sink func(tunnel.ServerEvent)) {
	m.eventMu.Lock()
	m.eventSink = sink
	m.eventMu.Unlock()
}

func (m *TunnelManager) dispatchServerEvent(payload []byte) {
	var event tunnel.ServerEvent
	if err := json.Unmarshal(payload, &event); err != nil {
		m.log.Warn("忽略无法解析的 gameserver 事件", "err", err)
		return
	}
	if event.UserID <= 0 || event.Event == "" {
		m.log.Warn("忽略字段不完整的 gameserver 事件", "userId", event.UserID, "event", event.Event)
		return
	}
	m.eventMu.RLock()
	sink := m.eventSink
	m.eventMu.RUnlock()
	if sink == nil {
		return
	}
	defer func() {
		if recovered := recover(); recovered != nil {
			m.log.Error("gameserver 事件 sink panic", "err", recovered)
		}
	}()
	sink(event)
}

// takeRPC removes only the matching attempt. Both a reply and deferred
// cancellation can run after another caller has retried the same request.
func (m *TunnelManager) takeRPC(id string, attempt uint64) chan tunnel.RPCResponse {
	m.rpcMu.Lock()
	defer m.rpcMu.Unlock()
	calls := m.rpcCalls[id]
	// Previous servers returned zero. Never guess between concurrent calls.
	if attempt == 0 && len(calls) == 1 {
		for only := range calls {
			attempt = only
		}
	}
	channel := calls[attempt]
	delete(calls, attempt)
	if len(calls) == 0 {
		delete(m.rpcCalls, id)
	}
	return channel
}

// RequestRPC sends an overlay-neutral RPC request to gameserver and waits for
// the matching response over the existing authenticated tunnel.
func (m *TunnelManager) RequestRPC(ctx context.Context, request tunnel.RPCRequest) (tunnel.RPCResponse, error) {
	channel := make(chan tunnel.RPCResponse, 1)
	m.rpcMu.Lock()
	m.rpcSeq++
	attempt := m.rpcSeq
	calls := m.rpcCalls[request.ID]
	if calls == nil {
		calls = make(map[uint64]chan tunnel.RPCResponse)
		m.rpcCalls[request.ID] = calls
	}
	calls[attempt] = channel
	m.rpcMu.Unlock()
	defer m.takeRPC(request.ID, attempt)

	payload, err := json.Marshal(request)
	if err != nil {
		return tunnel.RPCResponse{}, err
	}
	conn, err := m.getConn()
	if err != nil {
		return tunnel.RPCResponse{}, err
	}
	if err := conn.WriteRecord(tunnel.TypeRPCRequest, attempt, payload); err != nil {
		return tunnel.RPCResponse{}, err
	}
	select {
	case response := <-channel:
		return response, nil
	case <-conn.Done():
		return tunnel.RPCResponse{}, tunnel.ErrClosed
	case <-ctx.Done():
		return tunnel.RPCResponse{}, ctx.Err()
	}
}
