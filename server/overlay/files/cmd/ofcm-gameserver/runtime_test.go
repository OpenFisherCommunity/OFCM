package main

import (
	"context"
	"encoding/json"
	"net"
	"path/filepath"
	"testing"
	"time"

	"rf4server/internal/config"
	"rf4server/internal/gamehost"
	"rf4server/internal/gameserver"
	"rf4server/internal/gateway"
	"rf4server/internal/logging"
	"rf4server/internal/ofcmschema"
	"rf4server/internal/store"
	"rf4server/internal/tunnel"
)

// Exercise the startup wiring over the tunnel. Calling ExecuteServerRPC directly
// would skip the registration that declarative packs depend on.
func TestBuiltinRPCWithoutSidecars(t *testing.T) {
	db, err := store.Open(filepath.Join(t.TempDir(), "ofcm.db"))
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { _ = db.Close() })
	if err := db.Migrate(); err != nil {
		t.Fatal(err)
	}
	if err := ofcmschema.Apply(context.Background(), db.SQL); err != nil {
		t.Fatal(err)
	}

	log := logging.Discard()
	cfg := config.Game{Tunnel: config.Tunnel{PSK: "test-local-shop"}}
	srv := gameserver.NewServer(cfg, log, nil)
	srv.SetDB(db)
	hooks := gameHooks(t.TempDir(), log)
	runtime := gamehost.Runtime{Server: srv, DB: db}
	for _, hook := range []func(context.Context, gamehost.Runtime) (func(), error){hooks.ConfigureRuntime, hooks.BeforeServe} {
		cleanup, err := hook(t.Context(), runtime)
		if cleanup != nil {
			t.Cleanup(cleanup)
		}
		if err != nil {
			t.Fatal(err)
		}
	}
	tm := startRPCTunnel(t, srv, cfg)
	ctx, cancel := context.WithTimeout(context.Background(), 5*time.Second)
	defer cancel()
	for _, tc := range []struct {
		method, payload, want string
	}{
		{"ofcm.shop.buy", `{"shopId":"example.bay.shop","itemId":"example.bay.float","quantity":1}`, "shop_not_found"},
		{"ofcm.map.teleport", `{"mapId":"example.bay.lake","spot":0}`, "map_not_found"},
	} {
		t.Run(tc.method, func(t *testing.T) {
			response, err := tm.RequestRPC(ctx, tunnel.RPCRequest{
				ID: tc.method, UserID: 1, ModID: "example.bay", Method: tc.method,
				Payload: json.RawMessage(tc.payload),
			})
			if err != nil {
				t.Fatal(err)
			}
			// An unbound player must reach the handler and fail its content lookup.
			if response.OK || response.Error != tc.want {
				t.Fatalf("want %s, got %+v", tc.want, response)
			}
		})
	}
}

func startRPCTunnel(t *testing.T, srv *gameserver.Server, cfg config.Game) *gateway.TunnelManager {
	t.Helper()
	ln, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	done := make(chan struct{})
	go func() {
		defer close(done)
		_ = srv.Serve(ln)
	}()
	t.Cleanup(func() {
		ln.Close()
		<-done
	})
	tm := gateway.NewTunnelManager(ln.Addr().String(), cfg.Tunnel.PSK, logging.Discard(), nil, nil)
	t.Cleanup(tm.Close)
	return tm
}

type rpcAttempts chan chan json.RawMessage

func (a rpcAttempts) ExecuteServerRPC(ctx context.Context, req tunnel.RPCRequest) (json.RawMessage, error) {
	if req.ID != "order-1" {
		return json.RawMessage(`"unexpected order ID"`), nil
	}
	reply := make(chan json.RawMessage, 1)
	select {
	case a <- reply:
	case <-ctx.Done():
		return nil, ctx.Err()
	}
	select {
	case result := <-reply:
		return result, nil
	case <-ctx.Done():
		return nil, ctx.Err()
	}
}

func TestTunnelRPCOverlappingRetries(t *testing.T) {
	cfg := config.Game{Tunnel: config.Tunnel{PSK: "local-retry-test"}}
	attempts := make(rpcAttempts)
	srv := gameserver.NewServer(cfg, logging.Discard(), nil)
	srv.SetRPCExecutor(attempts)
	manager := startRPCTunnel(t, srv, cfg)
	ctx, cancel := context.WithTimeout(context.Background(), 4*time.Second)
	defer cancel()
	start := func(callCtx context.Context) (chan json.RawMessage, chan tunnel.RPCResponse) {
		t.Helper()
		got := make(chan tunnel.RPCResponse, 1)
		go func() {
			resp, err := manager.RequestRPC(callCtx, tunnel.RPCRequest{ID: "order-1", UserID: 42, Method: "ofcm.shop.buy"})
			if err != nil {
				resp.Error = err.Error()
			}
			got <- resp
		}()
		select {
		case reply := <-attempts:
			return reply, got
		case r := <-got:
			t.Fatalf("unexpected early response: %+v", r)
		case <-ctx.Done():
			t.Fatal(ctx.Err())
		}
		return nil, nil
	}
	expect := func(response chan tunnel.RPCResponse, value string) {
		t.Helper()
		r := <-response
		if !r.OK || r.ID != "order-1" || string(r.Result) != value {
			t.Fatalf("want %s for order-1, got %+v", value, r)
		}
	}
	first, original := start(ctx)
	later, retry := start(ctx)
	later <- json.RawMessage("2")
	expect(retry, "2")
	first <- json.RawMessage("1")
	expect(original, "1")

	// Cancelling one call must leave its overlapping retry subscribed.
	short, stop := context.WithCancel(ctx)
	defer stop()
	stale, abandoned := start(short)
	current, waiting := start(ctx)
	stop()
	if r := <-abandoned; r.Error != context.Canceled.Error() {
		t.Fatalf("cancelled call: %+v", r)
	}
	stale <- json.RawMessage("3")
	current <- json.RawMessage("4")
	expect(waiting, "4")
}
