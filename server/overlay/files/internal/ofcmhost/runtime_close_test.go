package ofcmhost

import (
	"context"
	"encoding/json"
	"errors"
	"sync"
	"sync/atomic"
	"testing"
	"time"

	"rf4server/internal/config"
	"rf4server/internal/gameserver"
	"rf4server/internal/logging"
	"rf4server/internal/ofcmplugin"
	"rf4server/internal/tunnel"
)

type actionProbe func(context.Context, json.RawMessage) error

func (p actionProbe) ExecuteServerAction(ctx context.Context, _ string, _ string, payload json.RawMessage) error {
	return p(ctx, payload)
}

func newDrainRuntime(t *testing.T, parent context.Context, action actionProbe) (*Runtime, Sidecar) {
	t.Helper()
	sidecar := newHookSidecar(t)
	for _, capability := range []string{"state.write", "rpc.handle", "timer.schedule"} {
		sidecar.Capabilities[capability] = true
	}
	srv := gameserver.NewServer(config.Game{}, logging.Discard(), nil)
	srv.SetActionExecutor(action)
	rt := NewRuntime(parent, srv, []Sidecar{sidecar}, logging.Discard())
	t.Cleanup(rt.Close)
	return rt, sidecar
}

func TestRuntimeCloseDrainsActions(t *testing.T) {
	for _, mode := range []string{"event", "timer", "rpc", "parent"} {
		t.Run(mode, func(t *testing.T) {
			parent, stop := context.WithCancel(t.Context())
			defer stop()
			started, cancelled, release := make(chan struct{}), make(chan struct{}), make(chan struct{})
			var calls atomic.Int32
			rt, sidecar := newDrainRuntime(t, parent, func(ctx context.Context, payload json.RawMessage) error {
				if calls.Add(1) != 1 {
					return nil
				}
				close(started)
				select {
				case <-ctx.Done():
					close(cancelled)
				case <-release:
					return errors.New("abandoned")
				}
				<-release
				return ctx.Err()
			})
			resume := sync.OnceFunc(func() { close(release) })
			defer resume()
			// The longest legal timer must not delay shutdown.
			rt.scheduleTimer(sidecar, ofcmplugin.Action{Payload: json.RawMessage(`{"delayMs":86400000,"event":"test.timer"}`)})
			var rpcDone chan error
			switch mode {
			case "timer":
				rt.scheduleTimer(sidecar, ofcmplugin.Action{Payload: json.RawMessage(`{"delayMs":100,"event":"test.timer","payload":{"tick":1}}`)})
			case "rpc":
				rpcDone = make(chan error, 1)
				go func() {
					_, err := rt.ExecuteRPC(t.Context(), tunnel.RPCRequest{ModID: sidecar.ModID, Method: "test", ID: "call"})
					rpcDone <- err
				}()
			default:
				rt.dispatch("test.action", map[string]int{"value": 1})
			}
			select {
			case <-started:
			case <-time.After(3 * time.Second):
				t.Fatal("action did not start")
			}
			closed := make(chan struct{})
			if mode == "parent" {
				stop()
			} else {
				go func() { defer close(closed); rt.Close() }()
			}
			select {
			case <-cancelled:
			case <-time.After(2 * time.Second):
				t.Fatal("action did not receive cancellation")
			}
			if mode == "parent" {
				go func() { defer close(closed); rt.Close() }()
			}
			select {
			case <-closed:
				t.Fatal("Close returned while action was using host resources")
			default:
			}
			resume()
			select {
			case <-closed:
			case <-time.After(2 * time.Second):
				t.Fatal("Close did not cancel the long timer or drain the action")
			}
			if rpcDone != nil {
				if err := <-rpcDone; !errors.Is(err, context.Canceled) {
					t.Fatalf("cancelled rpc result: %v", err)
				}
			}
			if calls.Load() != 1 {
				t.Fatalf("ran %d actions after cancellation", calls.Load())
			}
			if _, err := rt.ExecuteRPC(t.Context(), tunnel.RPCRequest{ModID: sidecar.ModID, Method: "test"}); !errors.Is(err, context.Canceled) {
				t.Fatalf("late rpc: %v", err)
			}
			if d := rt.BeforeRequest(gameserver.RequestInfo{Command: "1/13"}); !d.Reject {
				t.Fatalf("accepted preflight after Close: %+v", d)
			}
			rt.Close()
		})
	}
}

func TestRuntimeCloseRacesWithTimerRegistration(t *testing.T) {
	rt, sidecar := newDrainRuntime(t, t.Context(), func(ctx context.Context, _ json.RawMessage) error { return nil })
	start := make(chan struct{})
	var group sync.WaitGroup
	for range 12 {
		group.Go(func() {
			<-start
			for range 30 {
				rt.scheduleTimer(sidecar, ofcmplugin.Action{Payload: json.RawMessage(`{"delayMs":86400000,"event":"test.timer"}`)})
			}
		})
	}
	for range 4 {
		group.Go(func() { <-start; rt.Close() })
	}
	close(start)
	group.Wait()
	if rt.begin() {
		rt.tasks.Done()
		t.Fatal("admitted work after close")
	}
}
