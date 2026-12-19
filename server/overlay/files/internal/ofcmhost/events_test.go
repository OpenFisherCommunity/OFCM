package ofcmhost

import (
	"encoding/json"
	"errors"
	"fmt"
	"net"
	"strings"
	"testing"
	"time"

	"rf4server/internal/config"
	"rf4server/internal/gameserver"
	"rf4server/internal/logging"
	"rf4server/internal/ofcmplugin"
	"rf4server/internal/tunnel"
)

func eventGateway(t *testing.T, srv *gameserver.Server) *tunnel.Conn {
	t.Helper()
	ln, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	done := make(chan struct{})
	go func() { defer close(done); _ = srv.Serve(ln) }()
	t.Cleanup(func() { _ = ln.Close(); <-done })
	nc, err := net.DialTimeout("tcp", ln.Addr().String(), 3*time.Second)
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { _ = nc.Close() })
	peer, err := tunnel.HandshakeClient(nc, "event-test")
	if err != nil {
		t.Fatal(err)
	}
	_ = nc.SetDeadline(time.Now().Add(5 * time.Second))
	return peer
}

func TestPublishEventUsesAdmittedGateway(t *testing.T) {
	srv := gameserver.NewServer(config.Game{Tunnel: config.Tunnel{PSK: "event-test"}}, logging.Discard(), nil)
	sidecar := newHookSidecar(t)
	sidecar.Capabilities["events.publish"] = true
	rt := NewRuntime(t.Context(), srv, []Sidecar{sidecar}, logging.Discard())
	t.Cleanup(rt.Close)
	payload := json.RawMessage(`{"userId":7,"event":"  ofcm.notification  ","payload":{"message":"hello"}}`)
	action := ofcmplugin.Action{Type: "publishEvent", Payload: payload}
	if err := rt.publishEvent(sidecar, action); !errors.Is(err, gameserver.ErrEventTargetOffline) {
		t.Fatalf("offline event: %v", err)
	}
	peer := eventGateway(t, srv)
	for _, sid := range []uint64{41, 42} {
		body, err := json.Marshal(tunnel.OpenPayload{Userid: 7, Token: fmt.Sprintf("local|%d|7|test", sid), Reconnect: true})
		if err != nil {
			t.Fatal(err)
		}
		if err := peer.WriteRecord(tunnel.TypeOpen, sid, body); err != nil {
			t.Fatal(err)
		}
	}
	// PONG confirms both OPEN records were processed before publication.
	ping := func() {
		t.Helper()
		if err := peer.WriteRecord(tunnel.TypePing, 0, nil); err != nil {
			t.Fatal(err)
		}
		for {
			kind, _, _, err := peer.ReadRecord()
			if err != nil {
				t.Fatal(err)
			}
			if kind == tunnel.TypeData {
				continue
			} // normal world-clock pushes
			if kind != tunnel.TypePong {
				t.Fatalf("extra gateway record %v", kind)
			}
			return
		}
	}
	ping()
	if srv.SessionCount() != 2 {
		t.Fatalf("online sessions=%d", srv.SessionCount())
	}
	rt.executeActions(t.Context(), sidecar, "test", []ofcmplugin.Action{action})
	for {
		kind, sid, body, err := peer.ReadRecord()
		if err != nil {
			t.Fatal(err)
		}
		if kind == tunnel.TypeData {
			continue
		}
		var event tunnel.ServerEvent
		if kind != tunnel.TypeServerEvent || (sid != 41 && sid != 42) || json.Unmarshal(body, &event) != nil ||
			event.UserID != 7 || event.ModID != sidecar.ModID || event.Event != "ofcm.notification" || string(event.Payload) != `{"message":"hello"}` {
			t.Fatalf("event record: %v %d %s", kind, sid, body)
		}
		break
	}
	ping()
}

func TestPublishEventChecksManifestAndProcessBeforeRouting(t *testing.T) {
	srv := gameserver.NewServer(config.Game{}, logging.Discard(), nil)
	sidecar := newHookSidecar(t)
	rt := NewRuntime(t.Context(), srv, []Sidecar{sidecar}, logging.Discard())
	t.Cleanup(rt.Close)
	check := func(event string, raw json.RawMessage, want string) {
		t.Helper()
		body, err := json.Marshal(publishEventPayload{UserID: 7, Event: event, Payload: raw})
		if err != nil {
			t.Fatal(err)
		}
		err = rt.publishEvent(sidecar, ofcmplugin.Action{Payload: body})
		if err == nil || !strings.Contains(err.Error(), want) {
			t.Fatalf("event %q got %v, want %s", event, err, want)
		}
	}
	check("notice", nil, "events.publish")
	sidecar.Capabilities["events.publish"] = true
	check("ofcm.map.teleport", nil, "content.maps")
	sidecar.Capabilities["content.maps"] = true
	check("ofcm.map.teleport", nil, gameserver.ErrEventTargetOffline.Error())
	sidecar.Capabilities["content.items"] = true // not advertised by the process
	check("ofcm.shop.open", nil, "content.items")
	check(strings.Repeat("x", 129), nil, "identity")
	check("notice", json.RawMessage(`"`+strings.Repeat("x", 64<<10)+`"`), "too large")
}
