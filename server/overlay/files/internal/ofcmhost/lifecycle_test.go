package ofcmhost

import (
	"bufio"
	"context"
	"encoding/json"
	"os"
	"testing"
	"time"

	"rf4server/internal/config"
	"rf4server/internal/gameserver"
	"rf4server/internal/logging"
	"rf4server/internal/ofcmplugin"
	"rf4server/internal/tunnel"
)

// Use the production process transport so the test covers both the manifest
// capability check and the serialized event contract.
func newHookSidecar(t *testing.T) Sidecar {
	t.Helper()
	handshake := ofcmplugin.HandshakeRequest{ModID: "test.map", Version: "1"}
	host, err := ofcmplugin.Start(t.Context(), os.Args[0], []string{"-test.run=^TestHookSidecarProcess$"},
		append(os.Environ(), "OFCM_HOOK_HELPER=1"), handshake, os.Stderr)
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { _ = host.Close() })
	return Sidecar{ModID: handshake.ModID, Host: host, Capabilities: map[string]bool{"map.preflight": true}}
}

func TestHookSidecarProcess(t *testing.T) {
	if os.Getenv("OFCM_HOOK_HELPER") != "1" {
		return
	}
	in := bufio.NewScanner(os.Stdin)
	out := json.NewEncoder(os.Stdout)
	var seen []ofcmplugin.Event
	for in.Scan() {
		var req struct {
			ID     uint64
			Method string
			Params json.RawMessage
		}
		if json.Unmarshal(in.Bytes(), &req) != nil {
			os.Exit(2)
		}
		var response any
		switch req.Method {
		case "handshake":
			response = ofcmplugin.HandshakeResponse{Protocol: ofcmplugin.Protocol, ModID: "test.map", Version: "1", Capabilities: []string{"map.preflight", "timer.schedule", "state.write", "rpc.handle", "events.publish", "content.maps"}}
		case "event":
			var event ofcmplugin.Event
			if json.Unmarshal(req.Params, &event) != nil {
				os.Exit(3)
			}
			var result ofcmplugin.EventResult
			switch event.Name {
			case "test.action", "test.timer", "rpc":
				result.Actions = []ofcmplugin.Action{{Type: "setModState", Payload: event.Payload}, {Type: "setModState", Payload: event.Payload}}
			case "inspect":
				result.Result, _ = json.Marshal(seen)
			case "request.preflight":
				var body ofcmRequestPayload
				_ = json.Unmarshal(event.Payload, &body)
				action := ofcmplugin.Action{Type: "denyRequest", Payload: json.RawMessage(`{"reason":"blocked"}`)}
				if body.Command == "1/13" && body.UserID == 7 && body.BodyBase64 == "AQI=" {
					action = ofcmplugin.Action{Type: "overrideRequest", Payload: json.RawMessage(`{"bodyBase64":"AA=="}`)}
				}
				result.Actions = []ofcmplugin.Action{action}
			default:
				seen = append(seen, event)
			}
			response = result
		}
		if out.Encode(map[string]any{"id": req.ID, "result": response}) != nil {
			os.Exit(4)
		}
		if req.Method == "shutdown" {
			os.Exit(0)
		}
	}
	os.Exit(0)
}

func TestLifecycleHookSidecarContract(t *testing.T) {
	sidecar := newHookSidecar(t)
	srv := gameserver.NewServer(config.Game{}, logging.Discard(), nil)
	rt := NewRuntime(t.Context(), srv, []Sidecar{sidecar}, logging.Discard())
	t.Cleanup(rt.Close)
	var hook gameserver.RequestHook = rt
	var observer gameserver.SessionObserver = rt
	req := gameserver.RequestInfo{UserID: 7, Command: "24/1", Body: []byte{1, 2}}
	if d := hook.BeforeRequest(req); d.Reject || len(d.Body) != 0 {
		t.Fatalf("non-map went to preflight: %+v", d)
	}
	for _, cmd := range []string{"1/12", "1/14"} {
		req.Command = cmd
		if d := hook.BeforeRequest(req); !d.Reject || d.Reason != "blocked" {
			t.Fatalf("%s: %+v", cmd, d)
		}
	}
	req.Command = "1/13"
	if d := hook.BeforeRequest(req); d.Reject || len(d.Body) != 1 || d.Body[0] != 0 {
		t.Fatalf("override: %+v", d)
	}
	sidecar.Capabilities["map.preflight"] = false
	if d := hook.BeforeRequest(req); d.Reject || len(d.Body) != 0 {
		t.Fatalf("capability bypass: %+v", d)
	}
	info := gameserver.SessionInfo{UserID: 7, SessionID: 88, Metadata: &tunnel.SessionMetadata{ContentHash: "test-hash"}}
	observer.OnSessionOpened(info)
	hook.AfterRequest(req)
	observer.OnSessionClosed(info)
	ctx, cancel := context.WithTimeout(t.Context(), 5*time.Second)
	defer cancel()
	var events []ofcmplugin.Event
	for len(events) < 3 {
		reply, err := sidecar.Host.Dispatch(ctx, ofcmplugin.Event{Name: "inspect"})
		if err != nil {
			t.Fatal(err)
		}
		if err := json.Unmarshal(reply.Result, &events); err != nil {
			t.Fatal(err)
		}
	}
	got := map[string]string{}
	for _, event := range events {
		got[event.Name] = string(event.Payload)
	}
	if len(events) != 3 || got["session.opened"] != `{"contentHash":"test-hash","sessionId":88,"userId":7}` ||
		got["session.closed"] != `{"sessionId":88,"userId":7}` ||
		got["request"] != `{"userId":7,"command":"1/13","bodyBase64":"AQI="}` {
		t.Fatalf("events=%v", got)
	}
}
