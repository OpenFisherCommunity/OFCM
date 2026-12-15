package main

import (
	"context"
	"encoding/json"
	"net"
	"path/filepath"
	"testing"
	"time"

	"rf4server/internal/config"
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
	defer db.Close()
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
	attachRuntime(srv, nil, log)
	ln, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	done := make(chan struct{})
	go func() {
		defer close(done)
		_ = srv.Serve(ln)
	}()
	defer func() {
		ln.Close()
		<-done
	}()
	tm := gateway.NewTunnelManager(ln.Addr().String(), cfg.Tunnel.PSK, log, nil, nil)
	defer tm.Close()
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
