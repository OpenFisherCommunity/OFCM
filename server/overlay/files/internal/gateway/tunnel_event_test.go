package gateway

import (
	"encoding/json"
	"testing"

	"rf4server/internal/logging"
	"rf4server/internal/tunnel"
)

func TestTunnelManagerDispatchesServerEvent(t *testing.T) {
	manager := &TunnelManager{log: logging.Discard()}
	var received tunnel.ServerEvent
	manager.SetServerEventSink(func(event tunnel.ServerEvent) {
		received = event
	})
	payload, err := json.Marshal(tunnel.ServerEvent{
		EventID: "evt-1", UserID: 1000001, ModID: "community.example",
		Event: "ofcm.notification", Payload: json.RawMessage(`{"message":"hello"}`), ServerTime: 42,
	})
	if err != nil {
		t.Fatal(err)
	}
	manager.dispatchServerEvent(payload)
	if received.EventID != "evt-1" || received.UserID != 1000001 || received.Event != "ofcm.notification" {
		t.Fatalf("received=%+v", received)
	}
}

func TestTunnelManagerRejectsIncompleteServerEvent(t *testing.T) {
	manager := &TunnelManager{log: logging.Discard()}
	called := false
	manager.SetServerEventSink(func(tunnel.ServerEvent) { called = true })
	manager.dispatchServerEvent([]byte(`{"event":"ofcm.notification"}`))
	if called {
		t.Fatal("incomplete server event should not reach sink")
	}
}
