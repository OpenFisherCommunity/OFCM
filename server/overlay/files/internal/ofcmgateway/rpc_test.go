package ofcmgateway

import (
	"bufio"
	"bytes"
	"context"
	"encoding/json"
	"io"
	"net/http"
	"net/http/httptest"
	"path/filepath"
	"strings"
	"testing"
	"time"

	"rf4server/internal/config"
	"rf4server/internal/gateway"
	"rf4server/internal/logging"
	"rf4server/internal/ofcmcontent"
	"rf4server/internal/ofcmschema"
	"rf4server/internal/store"
)

type fakeTokenStore struct{ userID int64 }

func (f fakeTokenStore) LookupToken(context.Context, string) (gateway.TokenInfo, bool, error) {
	return gateway.TokenInfo{Userid: f.userID}, true, nil
}

func TestRPCAuthenticatesChecksCapabilityAndRateLimits(t *testing.T) {
	db, err := store.Open(filepath.Join(t.TempDir(), "rpc.db"))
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
	persistence := NewPersistence(db)
	if err := persistence.SaveOfcmBinding(context.Background(), ofcmcontent.Binding{
		UserID: 1000001, APIVersion: ofcmcontent.APIVersion, ClientID: "test",
		ContentHash: "rpc-pack", Accepted: true,
		Mods:         []ofcmcontent.Mod{{ID: "community.example", Version: "1.0.0"}},
		Capabilities: []string{"content.items", "items.grant"},
	}, 1); err != nil {
		t.Fatal(err)
	}
	handler, err := New(config.OFCM{
		Enabled: true, MaxRequestBytes: 4096, RPCRequestsPerMinute: 1, RPCTimeoutSeconds: 1,
	}, persistence, fakeTokenStore{userID: 1000001}, logging.Discard())
	if err != nil {
		t.Fatal(err)
	}
	handler.RegisterRPC("example.echo", "content.items", func(_ context.Context, _ RPCContext, payload json.RawMessage) (json.RawMessage, error) {
		return payload, nil
	})
	server := httptest.NewTLSServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if !handler.HandleHTTP(w, r) {
			http.NotFound(w, r)
		}
	}))
	t.Cleanup(server.Close)

	body := `{"apiVersion":"ofcm.v1","requestId":"1","modId":"community.example","method":"example.echo","payload":{"value":7}}`
	response := rpcRequest(t, server.Client(), server.URL, body)
	if response.StatusCode != http.StatusOK {
		t.Fatalf("status=%d", response.StatusCode)
	}
	var result ofcmcontent.RPCResponse
	if err := json.NewDecoder(response.Body).Decode(&result); err != nil {
		t.Fatal(err)
	}
	response.Body.Close()
	if !result.OK || !bytes.Contains(result.Result, []byte("value")) {
		t.Fatalf("result=%+v", result)
	}

	limited := rpcRequest(t, server.Client(), server.URL, `{"apiVersion":"ofcm.v1","method":"ofcm.ping"}`)
	if limited.StatusCode != http.StatusTooManyRequests {
		body, _ := io.ReadAll(limited.Body)
		t.Fatalf("rate status=%d body=%s", limited.StatusCode, body)
	}
	limited.Body.Close()
}

func TestRPCForwarderReceivesAuthenticatedUser(t *testing.T) {
	db, err := store.Open(filepath.Join(t.TempDir(), "rpc-forward.db"))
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
	persistence := NewPersistence(db)
	if err := persistence.SaveOfcmBinding(context.Background(), ofcmcontent.Binding{
		UserID: 1000001, APIVersion: ofcmcontent.APIVersion, ClientID: "test",
		ContentHash: "rpc-pack", Accepted: true,
		Mods:         []ofcmcontent.Mod{{ID: "community.example", Version: "1.0.0"}},
		Capabilities: []string{"content.items", "items.grant"},
	}, time.Hour); err != nil {
		t.Fatal(err)
	}
	handler, err := New(config.OFCM{
		Enabled: true, MaxRequestBytes: 4096, RPCRequestsPerMinute: 5, RPCTimeoutSeconds: 1,
	}, persistence, fakeTokenStore{userID: 1000001}, logging.Discard())
	if err != nil {
		t.Fatal(err)
	}
	var forwardedUser int64
	var forwardedMethod string
	handler.SetRPCForwarder(func(_ context.Context, userID int64, request ofcmcontent.RPCRequest) (ofcmcontent.RPCResponse, error) {
		forwardedUser = userID
		forwardedMethod = request.Method
		return ofcmcontent.RPCResponse{
			RequestID: request.RequestID, OK: true, Result: json.RawMessage(`{"forwarded":true}`),
		}, nil
	})
	server := httptest.NewTLSServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if !handler.HandleHTTP(w, r) {
			http.NotFound(w, r)
		}
	}))
	t.Cleanup(server.Close)

	response := rpcRequest(t, server.Client(), server.URL,
		`{"apiVersion":"ofcm.v1","requestId":"forward-1","modId":"community.example","method":"ofcm.shop.buy","payload":{"value":7}}`)
	if response.StatusCode != http.StatusOK {
		t.Fatalf("status=%d", response.StatusCode)
	}
	var result ofcmcontent.RPCResponse
	if err := json.NewDecoder(response.Body).Decode(&result); err != nil {
		t.Fatal(err)
	}
	response.Body.Close()
	if !result.OK || forwardedUser != 1000001 || forwardedMethod != "ofcm.shop.buy" {
		t.Fatalf("result=%+v user=%d method=%q", result, forwardedUser, forwardedMethod)
	}

	response = rpcRequest(t, server.Client(), server.URL,
		`{"apiVersion":"ofcm.v1","requestId":"grant-1","modId":"community.example","method":"ofcm.items.grant","payload":{"itemId":"community.example.item.generated","count":1}}`)
	if response.StatusCode != http.StatusOK {
		t.Fatalf("grant status=%d", response.StatusCode)
	}
	if err := json.NewDecoder(response.Body).Decode(&result); err != nil {
		t.Fatal(err)
	}
	response.Body.Close()
	if !result.OK || forwardedUser != 1000001 || forwardedMethod != "ofcm.items.grant" {
		t.Fatalf("grant result=%+v user=%d method=%q", result, forwardedUser, forwardedMethod)
	}
}

func TestBuiltInRPCsPublishValidatedEvents(t *testing.T) {
	db, err := store.Open(filepath.Join(t.TempDir(), "rpc-events.db"))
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
	now := float64(time.Now().Unix())
	if _, err := db.SQL.ExecContext(context.Background(), `
		INSERT INTO ofcm_content_definition(content_hash, content_id, mod_id, kind, display_name, properties_json, data_json, updated_at)
		VALUES(?,?,?,?,?,?,?,?)`,
		"rpc-pack", "community.map.lake", "community.example", "map", "Community Lake", `{}`, `{}`, now); err != nil {
		t.Fatal(err)
	}
	if _, err := db.SQL.ExecContext(context.Background(), `
		INSERT INTO ofcm_map_poi(content_hash, map_content_id, poi_id, kind, interaction, properties_json)
		VALUES(?,?,?,?,?,?)`, "rpc-pack", "community.map.lake", "dock", "shop", "community.shop.dock", `{"displayName":"Dock Shop","prompt":"Press E to trade"}`); err != nil {
		t.Fatal(err)
	}
	if _, err := db.SQL.ExecContext(context.Background(), `
		INSERT INTO ofcm_content_definition(content_hash, content_id, mod_id, kind, display_name, properties_json, data_json, updated_at)
		VALUES(?,?,?,?,?,?,?,?)`,
		"rpc-pack", "bait_shop", "community.example", "shop", "Bait Shop", `{}`,
		`{"items":[{"id":"worm","displayName":"Worm","price":12}]}`, now); err != nil {
		t.Fatal(err)
	}
	if _, err := db.SQL.ExecContext(context.Background(), `
		INSERT INTO ofcm_shop(content_hash, shop_id, mod_id, display_name, data_json, updated_at)
		VALUES(?,?,?,?,?,?)`, "rpc-pack", "bait_shop", "community.example", "Bait Shop", `{"items":[{"id":"worm","displayName":"Worm","price":12}]}`, now); err != nil {
		t.Fatal(err)
	}

	persistence := NewPersistence(db)
	if err := persistence.SaveOfcmBinding(context.Background(), ofcmcontent.Binding{
		UserID: 1000001, APIVersion: ofcmcontent.APIVersion, ClientID: "test",
		ContentHash: "rpc-pack", Accepted: true,
		Mods:         []ofcmcontent.Mod{{ID: "community.example", Version: "1.0.0"}},
		Capabilities: []string{"content.items", "content.maps"},
	}, time.Hour); err != nil {
		t.Fatal(err)
	}
	handler, err := New(config.OFCM{
		Enabled: true, MaxRequestBytes: 4096, RPCRequestsPerMinute: 20, RPCTimeoutSeconds: 1,
	}, persistence, fakeTokenStore{userID: 1000001}, logging.Discard())
	if err != nil {
		t.Fatal(err)
	}
	server := httptest.NewTLSServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if !handler.HandleHTTP(w, r) {
			http.NotFound(w, r)
		}
	}))
	t.Cleanup(server.Close)

	eventsRequest, err := http.NewRequest(
		http.MethodGet,
		server.URL+ofcmcontent.EventsPath,
		nil)
	if err != nil {
		t.Fatal(err)
	}
	eventsRequest.Header.Set("Authorization", "Bearer test")
	eventsResponse, err := server.Client().Do(eventsRequest)
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { _ = eventsResponse.Body.Close() })
	if eventsResponse.StatusCode != http.StatusOK {
		body, _ := io.ReadAll(eventsResponse.Body)
		t.Fatalf("events status=%d body=%s", eventsResponse.StatusCode, body)
	}
	reader := bufio.NewReader(eventsResponse.Body)

	cases := []struct {
		method string
		body   string
		event  string
	}{
		{
			method: "ofcm.map.teleport",
			body:   `{"apiVersion":"ofcm.v1","requestId":"map-1","modId":"community.example","method":"ofcm.map.teleport","payload":{"mapId":"community.map.lake"}}`,
			event:  "ofcm.map.teleport",
		},
		{
			method: "ofcm.shop.open",
			body:   `{"apiVersion":"ofcm.v1","requestId":"shop-1","modId":"community.example","method":"ofcm.shop.open","payload":{"shopId":"bait_shop"}}`,
			event:  "ofcm.shop.open",
		},
		{
			method: "ofcm.interaction.prompt",
			body:   `{"apiVersion":"ofcm.v1","requestId":"poi-1","modId":"community.example","method":"ofcm.interaction.prompt","payload":{"mapId":"community.map.lake","poiId":"dock"}}`,
			event:  "ofcm.interaction.prompt",
		},
	}
	for _, tc := range cases {
		t.Run(tc.method, func(t *testing.T) {
			response := rpcRequest(t, server.Client(), server.URL, tc.body)
			if response.StatusCode != http.StatusOK {
				t.Fatalf("status=%d", response.StatusCode)
			}
			var result ofcmcontent.RPCResponse
			if err := json.NewDecoder(response.Body).Decode(&result); err != nil {
				t.Fatal(err)
			}
			response.Body.Close()
			if !result.OK {
				t.Fatalf("result=%+v", result)
			}
			event := readOfcmSSEEvent(t, reader)
			if event.ModID != "community.example" || event.Event != tc.event || event.EventID == "" {
				t.Fatalf("event=%+v", event)
			}
			switch tc.event {
			case "ofcm.shop.open":
				if !bytes.Contains(event.Payload, []byte(`"displayName":"Bait Shop"`)) ||
					!bytes.Contains(event.Payload, []byte(`"items"`)) {
					t.Fatalf("shop payload=%s", event.Payload)
				}
			case "ofcm.interaction.prompt":
				if !bytes.Contains(event.Payload, []byte(`"interaction":"community.shop.dock"`)) ||
					!bytes.Contains(event.Payload, []byte(`"prompt":"Press E to trade"`)) {
					t.Fatalf("poi payload=%s", event.Payload)
				}
			}
		})
	}

	invalid := rpcRequest(t, server.Client(), server.URL,
		`{"apiVersion":"ofcm.v1","requestId":"map-bad","modId":"community.example","method":"ofcm.map.teleport","payload":{"mapId":"missing"}}`)
	var invalidResult ofcmcontent.RPCResponse
	if err := json.NewDecoder(invalid.Body).Decode(&invalidResult); err != nil {
		t.Fatal(err)
	}
	invalid.Body.Close()
	if invalidResult.OK || invalidResult.Error != "map_not_found" {
		t.Fatalf("invalid result=%+v", invalidResult)
	}
}

func TestRPCContentResolutionIsPlayerScoped(t *testing.T) {
	db, err := store.Open(filepath.Join(t.TempDir(), "rpc-content-isolation.db"))
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { _ = db.Close() })
	if err := db.Migrate(); err != nil {
		t.Fatal(err)
	}
	ctx := context.Background()
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	now := float64(time.Now().Unix())
	seed := func(hash, modID, displayName string) {
		if _, err := db.SQL.ExecContext(ctx, `
			INSERT INTO ofcm_content_definition(content_hash,content_id,mod_id,kind,display_name,
			                                    properties_json,data_json,updated_at)
			VALUES(?,?,?,?,?,?,?,?)`, hash, "shared.shop", modID, "shop", displayName, `{}`, `{}`, now); err != nil {
			t.Fatal(err)
		}
		if _, err := db.SQL.ExecContext(ctx, `
			INSERT INTO ofcm_shop(content_hash,shop_id,mod_id,display_name,data_json,updated_at)
			VALUES(?,?,?,?,?,?)`, hash, "shared.shop", modID, displayName, `{"items":[]}`, now); err != nil {
			t.Fatal(err)
		}
	}
	seed("pack-a", "community.a", "Shop A")
	seed("pack-b", "community.b", "Shop B")
	persistence := NewPersistence(db)
	for userID, pack := range map[int64]struct {
		hash, modID string
	}{
		1001: {"pack-a", "community.a"},
		1002: {"pack-b", "community.b"},
	} {
		if err := persistence.SaveOfcmBinding(ctx, ofcmcontent.Binding{
			UserID: userID, APIVersion: ofcmcontent.APIVersion, ClientID: "test",
			ContentHash: pack.hash, Accepted: true,
			Mods:         []ofcmcontent.Mod{{ID: pack.modID, Version: "1.0.0"}},
			Capabilities: []string{"content.items"},
		}, time.Hour); err != nil {
			t.Fatal(err)
		}
	}
	service := newRPCService(config.OFCM{}, persistence, fakeTokenStore{}, logging.Discard())
	method := service.methods["ofcm.shop.open"].handler
	call := func(userID int64, modID string) error {
		_, err := method(ctx, RPCContext{
			UserID: userID, Binding: ofcmcontent.Binding{UserID: userID},
			Request: ofcmcontent.RPCRequest{ModID: modID, Method: "ofcm.shop.open"},
			Publish: func(ofcmcontent.RPCEvent) {},
		}, json.RawMessage(`{"shopId":"shared.shop"}`))
		return err
	}
	if err := call(1001, "community.a"); err != nil {
		t.Fatalf("player A: %v", err)
	}
	if err := call(1002, "community.b"); err != nil {
		t.Fatalf("player B: %v", err)
	}
	if err := call(1003, "community.a"); err == nil || err.Error() != "shop_not_found" {
		t.Fatalf("unbound player err=%v", err)
	}
	if err := call(1001, "community.b"); err == nil || err.Error() != "content_mod_mismatch" {
		t.Fatalf("cross-mod err=%v", err)
	}
}

func TestHookStatusRPCStoresPlayerScopedReports(t *testing.T) {
	db, err := store.Open(filepath.Join(t.TempDir(), "hook-status.db"))
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { _ = db.Close() })
	if err := db.Migrate(); err != nil {
		t.Fatal(err)
	}
	ctx := context.Background()
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	persistence := NewPersistence(db)
	if err := persistence.SaveOfcmBinding(ctx, ofcmcontent.Binding{
		UserID: 1001, APIVersion: ofcmcontent.APIVersion, ClientID: "test",
		ContentHash: "hook-pack", Accepted: true,
		Mods:         []ofcmcontent.Mod{{ID: "community.native", Version: "1.0.0"}},
		Capabilities: []string{"hook.install"},
	}, time.Hour); err != nil {
		t.Fatal(err)
	}
	service := newRPCService(config.OFCM{}, persistence, fakeTokenStore{}, logging.Discard())
	method := service.methods["ofcm.hook.status"].handler
	payload := json.RawMessage(`{"hooks":[{"id":"fish-bite","state":"installed","detail":"MinHook","address":"0x140012345"}]}`)
	result, err := method(ctx, RPCContext{
		UserID:  1001,
		Request: ofcmcontent.RPCRequest{ModID: "community.native", Method: "ofcm.hook.status"},
	}, payload)
	if err != nil || !bytes.Contains(result, []byte(`"saved":1`)) {
		t.Fatalf("result=%s err=%v", result, err)
	}
	var state, detail, address string
	if err := db.SQL.QueryRow(`
		SELECT state,detail,address FROM ofcm_hook_status
		 WHERE userid=1001 AND mod_id='community.native' AND hook_id='fish-bite'`).Scan(&state, &detail, &address); err != nil {
		t.Fatal(err)
	}
	if state != "installed" || detail != "MinHook" || address != "0x140012345" {
		t.Fatalf("state=%q detail=%q address=%q", state, detail, address)
	}
	invalid := json.RawMessage(`{"hooks":[{"id":"fish-bite","state":"executing"}]}`)
	if _, err := method(ctx, RPCContext{
		UserID:  1001,
		Request: ofcmcontent.RPCRequest{ModID: "community.native", Method: "ofcm.hook.status"},
	}, invalid); err == nil {
		t.Fatal("expected invalid hook state rejection")
	}
}

func TestPublishForModTargetsOnlyBoundPlayers(t *testing.T) {
	db, err := store.Open(filepath.Join(t.TempDir(), "publish-scope.db"))
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { _ = db.Close() })
	if err := db.Migrate(); err != nil {
		t.Fatal(err)
	}
	ctx := context.Background()
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	persistence := NewPersistence(db)
	for userID, modID := range map[int64]string{1001: "community.a", 1002: "community.b"} {
		if err := persistence.SaveOfcmBinding(ctx, ofcmcontent.Binding{
			UserID: userID, APIVersion: ofcmcontent.APIVersion, ClientID: "test",
			ContentHash: "pack-" + modID, Accepted: true,
			Mods: []ofcmcontent.Mod{{ID: modID, Version: "1.0.0"}},
		}, time.Hour); err != nil {
			t.Fatal(err)
		}
	}
	service := newRPCService(config.OFCM{}, persistence, fakeTokenStore{}, logging.Discard())
	channelA, _ := service.events.subscribe(1001, "")
	channelB, _ := service.events.subscribe(1002, "")
	defer service.events.unsubscribe(1001, channelA)
	defer service.events.unsubscribe(1002, channelB)

	service.PublishForMod(ctx, "community.a", ofcmcontent.RPCEvent{ModID: "community.a", Event: "test"})
	select {
	case event := <-channelA:
		if event.ModID != "community.a" {
			t.Fatalf("channel A event=%+v", event)
		}
	default:
		t.Fatal("bound player did not receive event")
	}
	select {
	case event := <-channelB:
		t.Fatalf("unbound player received event: %+v", event)
	default:
	}

	now := float64(time.Now().Unix())
	if _, err := db.SQL.ExecContext(ctx, `
		INSERT INTO ofcm_mod_install(mod_id,version,protocol,contract_hash,server_hash,expected_client_hash,
		                              capabilities_json,manifest_json,enabled,installed_at,updated_at)
		VALUES(?,?,?,?,?,?,?,?,?,?,?)`,
		"community.global", "1.0.0", "ofcm.mod.v1", "", "", "", "[]", `{"scope":"global"}`, 1, now, now); err != nil {
		t.Fatal(err)
	}
	service.PublishForMod(ctx, "community.global", ofcmcontent.RPCEvent{ModID: "community.global", Event: "global"})
	for name, channel := range map[string]chan ofcmcontent.RPCEvent{"A": channelA, "B": channelB} {
		select {
		case event := <-channel:
			if event.ModID != "community.global" {
				t.Fatalf("channel %s event=%+v", name, event)
			}
		default:
			t.Fatalf("channel %s missed global event", name)
		}
	}
}

func readOfcmSSEEvent(t *testing.T, reader *bufio.Reader) ofcmcontent.RPCEvent {
	t.Helper()
	for {
		line, err := reader.ReadString('\n')
		if err != nil {
			t.Fatalf("read SSE event: %v", err)
		}
		line = strings.TrimRight(line, "\r\n")
		if line != "event: ofcm" {
			continue
		}
		dataLine, err := reader.ReadString('\n')
		if err != nil {
			t.Fatalf("read SSE data: %v", err)
		}
		dataLine = strings.TrimSpace(dataLine)
		if !strings.HasPrefix(dataLine, "data: ") {
			t.Fatalf("unexpected SSE data line: %s", dataLine)
		}
		var event ofcmcontent.RPCEvent
		if err := json.Unmarshal([]byte(strings.TrimPrefix(dataLine, "data: ")), &event); err != nil {
			t.Fatal(err)
		}
		_, _ = reader.ReadString('\n')
		return event
	}
}

func rpcRequest(t *testing.T, client *http.Client, baseURL, body string) *http.Response {
	t.Helper()
	request, err := http.NewRequest(http.MethodPost, baseURL+ofcmcontent.RPCPath, bytes.NewBufferString(body))
	if err != nil {
		t.Fatal(err)
	}
	request.Header.Set("Authorization", "Bearer test")
	request.Header.Set("Content-Type", "application/json")
	response, err := client.Do(request)
	if err != nil {
		t.Fatal(err)
	}
	return response
}

func TestEventHubReplaysEventsAfterLastEventID(t *testing.T) {
	hub := newEventHub()
	first, _ := hub.subscribe(1000001, "")
	hub.publish(1000001, ofcmcontent.RPCEvent{EventID: "evt-1", Event: "one"})
	hub.publish(1000001, ofcmcontent.RPCEvent{EventID: "evt-2", Event: "two"})
	hub.unsubscribe(1000001, first)

	second, replay := hub.subscribe(1000001, "evt-1")
	defer hub.unsubscribe(1000001, second)
	if len(replay) != 1 || replay[0].EventID != "evt-2" {
		t.Fatalf("replay=%+v", replay)
	}

	hub.publish(1000001, ofcmcontent.RPCEvent{EventID: "evt-3", Event: "three"})
	select {
	case event := <-second:
		if event.EventID != "evt-3" {
			t.Fatalf("live event=%+v", event)
		}
	case <-time.After(time.Second):
		t.Fatal("live event not delivered")
	}
}

func TestEventHubPublishAll(t *testing.T) {
	hub := newEventHub()
	first, _ := hub.subscribe(1, "")
	second, _ := hub.subscribe(2, "")
	defer hub.unsubscribe(1, first)
	defer hub.unsubscribe(2, second)
	hub.publishAll(ofcmcontent.RPCEvent{EventID: "chat-1", Event: "ofcm.chat.message"})
	for _, channel := range []chan ofcmcontent.RPCEvent{first, second} {
		select {
		case event := <-channel:
			if event.EventID != "chat-1" {
				t.Fatalf("event=%+v", event)
			}
		case <-time.After(time.Second):
			t.Fatal("broadcast event not delivered")
		}
	}
}

func TestPlayerModStateCASAndSnapshotEvent(t *testing.T) {
	db, err := store.Open(filepath.Join(t.TempDir(), "rpc-state.db"))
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
	persistence := NewPersistence(db)
	if err := persistence.SaveOfcmBinding(context.Background(), ofcmcontent.Binding{
		UserID: 1000001, APIVersion: ofcmcontent.APIVersion, ClientID: "test",
		ContentHash: "rpc-pack", Accepted: true,
		Mods: []ofcmcontent.Mod{{ID: "community.example", Version: "1.0.0"}},
		Capabilities: []string{
			ofcmcontent.CapabilityStateRead,
			ofcmcontent.CapabilityStateWrite,
		},
	}, time.Hour); err != nil {
		t.Fatal(err)
	}
	handler, err := New(config.OFCM{
		Enabled: true, MaxRequestBytes: 4096, RPCRequestsPerMinute: 20, RPCTimeoutSeconds: 1,
	}, persistence, fakeTokenStore{userID: 1000001}, logging.Discard())
	if err != nil {
		t.Fatal(err)
	}
	server := httptest.NewTLSServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if !handler.HandleHTTP(w, r) {
			http.NotFound(w, r)
		}
	}))
	t.Cleanup(server.Close)

	eventsRequest, err := http.NewRequest(http.MethodGet, server.URL+ofcmcontent.EventsPath, nil)
	if err != nil {
		t.Fatal(err)
	}
	eventsRequest.Header.Set("Authorization", "Bearer test")
	eventsResponse, err := server.Client().Do(eventsRequest)
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { _ = eventsResponse.Body.Close() })
	reader := bufio.NewReader(eventsResponse.Body)

	initial := rpcRequest(t, server.Client(), server.URL,
		`{"apiVersion":"ofcm.v1","requestId":"state-get-0","modId":"community.example","method":"ofcm.state.get","payload":{}}`)
	var initialResponse ofcmcontent.RPCResponse
	if err := json.NewDecoder(initial.Body).Decode(&initialResponse); err != nil {
		t.Fatal(err)
	}
	initial.Body.Close()
	if !initialResponse.OK || !bytes.Contains(initialResponse.Result, []byte(`"revision":0`)) {
		t.Fatalf("initial=%+v", initialResponse)
	}

	first := rpcRequest(t, server.Client(), server.URL,
		`{"apiVersion":"ofcm.v1","requestId":"state-set-1","modId":"community.example","method":"ofcm.state.set","payload":{"expectedRevision":0,"state":{"enabled":true,"level":3}}}`)
	var firstResponse ofcmcontent.RPCResponse
	if err := json.NewDecoder(first.Body).Decode(&firstResponse); err != nil {
		t.Fatal(err)
	}
	first.Body.Close()
	if !firstResponse.OK || !bytes.Contains(firstResponse.Result, []byte(`"revision":1`)) {
		t.Fatalf("first=%+v", firstResponse)
	}
	event := readOfcmSSEEvent(t, reader)
	if event.Event != ofcmcontent.StateSnapshotEvent || event.EventID == "" ||
		!bytes.Contains(event.Payload, []byte(`"revision":1`)) ||
		!bytes.Contains(event.Payload, []byte(`"enabled":true`)) {
		t.Fatalf("event=%+v", event)
	}

	conflict := rpcRequest(t, server.Client(), server.URL,
		`{"apiVersion":"ofcm.v1","requestId":"state-set-conflict","modId":"community.example","method":"ofcm.state.set","payload":{"expectedRevision":0,"state":{"enabled":false}}}`)
	var conflictResponse ofcmcontent.RPCResponse
	if err := json.NewDecoder(conflict.Body).Decode(&conflictResponse); err != nil {
		t.Fatal(err)
	}
	conflict.Body.Close()
	if conflictResponse.OK || conflictResponse.Error != "state_revision_conflict:1" {
		t.Fatalf("conflict=%+v", conflictResponse)
	}

	second := rpcRequest(t, server.Client(), server.URL,
		`{"apiVersion":"ofcm.v1","requestId":"state-set-2","modId":"community.example","method":"ofcm.state.set","payload":{"expectedRevision":1,"state":{"enabled":false,"level":4}}}`)
	var secondResponse ofcmcontent.RPCResponse
	if err := json.NewDecoder(second.Body).Decode(&secondResponse); err != nil {
		t.Fatal(err)
	}
	second.Body.Close()
	if !secondResponse.OK || !bytes.Contains(secondResponse.Result, []byte(`"revision":2`)) {
		t.Fatalf("second=%+v", secondResponse)
	}
	_ = readOfcmSSEEvent(t, reader)

	current := rpcRequest(t, server.Client(), server.URL,
		`{"apiVersion":"ofcm.v1","requestId":"state-get-2","modId":"community.example","method":"ofcm.state.get","payload":{}}`)
	var currentResponse ofcmcontent.RPCResponse
	if err := json.NewDecoder(current.Body).Decode(&currentResponse); err != nil {
		t.Fatal(err)
	}
	current.Body.Close()
	if !currentResponse.OK ||
		!bytes.Contains(currentResponse.Result, []byte(`"revision":2`)) ||
		!bytes.Contains(currentResponse.Result, []byte(`"level":4`)) {
		t.Fatalf("current=%+v", currentResponse)
	}
}

func TestMapTeleportRPCForwardsSpotAndEchoesWithout(t *testing.T) {
	db, err := store.Open(filepath.Join(t.TempDir(), "rpc-teleport.db"))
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
	if _, err := db.SQL.ExecContext(context.Background(), `
		INSERT INTO ofcm_content_definition(content_hash, content_id, mod_id, kind, display_name, properties_json, data_json, updated_at)
		VALUES(?,?,?,?,?,?,?,?)`,
		"tp-pack", "community.example.lake", "community.example", "map", "Teleport Lake",
		`{"mapKey":"level_001_lake","sceneName":"loc1_01"}`, `{}`, float64(time.Now().Unix())); err != nil {
		t.Fatal(err)
	}
	persistence := NewPersistence(db)
	if err := persistence.SaveOfcmBinding(context.Background(), ofcmcontent.Binding{
		UserID: 1000001, APIVersion: ofcmcontent.APIVersion, ClientID: "test",
		ContentHash: "tp-pack", Accepted: true,
		Mods:         []ofcmcontent.Mod{{ID: "community.example", Version: "1.0.0"}},
		Capabilities: []string{"content.maps"},
	}, time.Hour); err != nil {
		t.Fatal(err)
	}
	handler, err := New(config.OFCM{
		Enabled: true, MaxRequestBytes: 4096, RPCRequestsPerMinute: 20, RPCTimeoutSeconds: 1,
	}, persistence, fakeTokenStore{userID: 1000001}, logging.Discard())
	if err != nil {
		t.Fatal(err)
	}
	var forwardedPayload string
	var forwardCalls int
	handler.SetRPCForwarder(func(_ context.Context, userID int64, request ofcmcontent.RPCRequest) (ofcmcontent.RPCResponse, error) {
		forwardCalls++
		forwardedPayload = string(request.Payload)
		return ofcmcontent.RPCResponse{
			RequestID: request.RequestID, OK: true,
			Result: json.RawMessage(`{"teleported":true,"level":"level_001_lake","spot":5}`),
		}, nil
	})
	server := httptest.NewTLSServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if !handler.HandleHTTP(w, r) {
			http.NotFound(w, r)
		}
	}))
	t.Cleanup(server.Close)

	// 带 spot：转发给 gameserver 并返回权威结果。
	withSpot := rpcRequest(t, server.Client(), server.URL,
		`{"apiVersion":"ofcm.v1","requestId":"tp-1","modId":"community.example","method":"ofcm.map.teleport","payload":{"mapId":"community.example.lake","spot":5}}`)
	if withSpot.StatusCode != http.StatusOK {
		body, _ := io.ReadAll(withSpot.Body)
		withSpot.Body.Close()
		t.Fatalf("spot teleport status=%d body=%s", withSpot.StatusCode, body)
	}
	var forwarded ofcmcontent.RPCResponse
	if err := json.NewDecoder(withSpot.Body).Decode(&forwarded); err != nil {
		t.Fatal(err)
	}
	withSpot.Body.Close()
	if !forwarded.OK || forwardCalls != 1 ||
		!strings.Contains(forwardedPayload, `"spot":5`) {
		t.Fatalf("forwarded=%+v payload=%s calls=%d", forwarded, forwardedPayload, forwardCalls)
	}

	// 不带 spot：保持场景切换回显，不走转发。
	withoutSpot := rpcRequest(t, server.Client(), server.URL,
		`{"apiVersion":"ofcm.v1","requestId":"tp-2","modId":"community.example","method":"ofcm.map.teleport","payload":{"mapId":"community.example.lake"}}`)
	if withoutSpot.StatusCode != http.StatusOK {
		body, _ := io.ReadAll(withoutSpot.Body)
		withoutSpot.Body.Close()
		t.Fatalf("echo teleport status=%d body=%s", withoutSpot.StatusCode, body)
	}
	var echoed ofcmcontent.RPCResponse
	if err := json.NewDecoder(withoutSpot.Body).Decode(&echoed); err != nil {
		t.Fatal(err)
	}
	withoutSpot.Body.Close()
	if !echoed.OK || !strings.Contains(string(echoed.Result), `"queued":true`) || forwardCalls != 1 {
		t.Fatalf("echo result=%+v calls=%d", echoed, forwardCalls)
	}
	if _, err := db.SQL.Exec(`UPDATE ofcm_content_definition SET properties_json='{"travelMode":"additive","mapKey":"test_island"}' WHERE content_id='community.example.lake'`); err != nil {
		t.Fatal(err)
	}
	for _, c := range []struct {
		id, fields string
		ok         bool
	}{
		{"visit-missing", "", false},
		{"visit-whole", `,"spot":0`, false},
		{"visit-spot", `,"spot":4,"visit":"enter"`, false},
		{"visit-ok", `,"spot":0,"visit":"enter"`, true},
	} {
		resp := rpcRequest(t, server.Client(), server.URL, `{"apiVersion":"ofcm.v1","requestId":"`+c.id+`","modId":"community.example","method":"ofcm.map.teleport","payload":{"mapId":"community.example.lake"`+c.fields+`}}`)
		var got ofcmcontent.RPCResponse
		err := json.NewDecoder(resp.Body).Decode(&got)
		resp.Body.Close()
		if err != nil || got.OK != c.ok || strings.Contains(string(got.Result), "queued") {
			t.Fatalf("%s: %+v, %v", c.id, got, err)
		}
	}
	if forwardCalls != 2 || !strings.Contains(forwardedPayload, `"visit":"enter"`) {
		t.Fatalf("additive travel lost: %d %s", forwardCalls, forwardedPayload)
	}
	if _, err := db.SQL.Exec(`INSERT INTO ofcm_mod_install(mod_id,version,protocol,installed_at,updated_at)
		VALUES ('community.example','1','ofcm.mod.v1',1,1);
		INSERT INTO ofcm_map_travel VALUES ('community.example','community.example.lake','new_lake','new_scene','level_001_lake',8);
		UPDATE ofcm_content_definition SET properties_json='{"serverLocationKey":"new_lake"}' WHERE content_id='community.example.lake'`); err != nil {
		t.Fatal(err)
	}
	independent := rpcRequest(t, server.Client(), server.URL,
		`{"apiVersion":"ofcm.v1","requestId":"tp-3","modId":"community.example","method":"ofcm.map.teleport","payload":{"mapId":"community.example.lake"}}`)
	defer independent.Body.Close()
	if independent.StatusCode != http.StatusOK || forwardCalls != 3 || !strings.Contains(forwardedPayload, `"spot":8`) {
		t.Fatalf("default travel status=%d calls=%d payload=%s", independent.StatusCode, forwardCalls, forwardedPayload)
	}

	ctx := context.Background()
	if _, err := db.SQL.Exec(`
        INSERT INTO ofcm_map_poi(content_hash,map_content_id,poi_id,kind,properties_json)
          VALUES ('tp-pack','community.example.lake','dock','shop','{"shopId":"store"}'),
                 ('tp-pack','community.example.lake','guide','npc','{"onMap":true,"prompt":"Welcome"}');
        INSERT INTO ofcm_content_definition(content_hash,content_id,mod_id,kind,display_name,properties_json,data_json,updated_at)
          VALUES('tp-pack','store','community.example','shop','Store','{}','{}',1);
        INSERT INTO ofcm_shop(content_hash,shop_id,mod_id,display_name,data_json,updated_at)
          VALUES('tp-pack','store','community.example','Store','{"items":[{"id":"a"},{"id":"b"},{"id":"c"},{"id":"d"},{"id":"e"}]}',1);`); err != nil {
		t.Fatal(err)
	}
	service := newRPCService(config.OFCM{}, persistence, fakeTokenStore{}, logging.Discard())
	var event ofcmcontent.RPCEvent
	call := func(poi string, page int, capabilities ...string) error {
		event = ofcmcontent.RPCEvent{}
		input, _ := json.Marshal(map[string]any{"mapId": "community.example.lake", "poiId": poi, "page": page, "shopId": "untrusted"})
		_, err := service.methods["ofcm.map.poi.interact"].handler(ctx, RPCContext{
			UserID: 1000001, Binding: ofcmcontent.Binding{Capabilities: capabilities},
			Publish: func(e ofcmcontent.RPCEvent) { event = e },
		}, input)
		return err
	}
	if err := db.SetPlayerLocation(ctx, 1000001, "other", "other", 0); err != nil {
		t.Fatal(err)
	}
	if _, err := service.methods["ofcm.interaction.prompt"].handler(ctx, RPCContext{
		UserID: 1000001, Publish: func(e ofcmcontent.RPCEvent) { t.Fatal("prompt outside map") },
	}, json.RawMessage(`{"mapId":"community.example.lake","poiId":"guide"}`)); err == nil || err.Error() != "poi_wrong_location" {
		t.Fatalf("wrong prompt location: %v", err)
	}
	if err := call("guide", 0); err == nil || err.Error() != "poi_wrong_location" {
		t.Fatalf("wrong map: %v", err)
	}
	if err := db.SetPlayerLocation(ctx, 1000001, "new_lake", "new_scene", 8); err != nil {
		t.Fatal(err)
	}
	if err := call("guide", 0); err != nil || !bytes.Contains(event.Payload, []byte("Welcome")) {
		t.Fatalf("guide: %v %s", err, event.Payload)
	}
	if err := call("dock", 0); err == nil {
		t.Fatal("missing capability")
	}
	if err := call("dock", 1, "content.items"); err != nil || event.Event != "ofcm.shop.open" || event.ModID != "community.example" ||
		!bytes.Contains(event.Payload, []byte(`"items":[{"id":"e"}]`)) || !bytes.Contains(event.Payload, []byte(`"pages":2`)) {
		t.Fatalf("shop: %v %s", err, event.Payload)
	}
	for _, page := range []int{-1, 2} {
		if err := call("dock", page, "content.items"); err == nil || event.Event != "" {
			t.Fatalf("unexpected page: %d", page)
		}
	}
	if _, err := db.SQL.Exec(`UPDATE ofcm_content_definition SET properties_json='{"travelMode":"independent","serverLocationKey":"new_lake"}' WHERE content_id='community.example.lake'`); err != nil {
		t.Fatal(err)
	}
	for _, action := range []string{"drive", "renew", "park"} {
		before := forwardCalls
		resp := rpcRequest(t, server.Client(), server.URL, `{"apiVersion":"ofcm.v1","requestId":"vehicle-`+action+`","modId":"community.example","method":"ofcm.map.teleport","payload":{"mapId":"community.example.lake","spot":0,"visit":"`+action+`","vehicle":"BoatLand"}}`)
		var got ofcmcontent.RPCResponse
		err := json.NewDecoder(resp.Body).Decode(&got)
		resp.Body.Close()
		if err != nil || !got.OK || forwardCalls != before+1 || !strings.Contains(forwardedPayload, "BoatLand") || !strings.Contains(forwardedPayload, action) {
			t.Fatalf("vehicle %s: %+v, %s, %v", action, got, forwardedPayload, err)
		}
	}
}

func TestCommunityShelfRPCUsesCurrentStoreAndBinding(t *testing.T) {
	ctx := context.Background()
	check := func(err error) {
		t.Helper()
		if err != nil {
			t.Fatal(err)
		}
	}
	db, err := store.Open(filepath.Join(t.TempDir(), "shop.db"))
	check(err)
	defer db.Close()
	check(db.Migrate())
	check(ofcmschema.Apply(ctx, db.SQL))
	const pack = "angler-pack"
	check(db.SaveOfcmContentPack(ctx, store.OfcmContentPack{ContentHash: pack, APIVersion: ofcmcontent.APIVersion, ClientID: "test", ModsJSON: `[{"id":"angler"}]`, CapabilitiesJSON: `["content.items"]`, ManifestJSON: "{}"},
		[]store.OfcmItemDef{{ItemID: "angler.rod", ContentHash: pack, DisplayName: "Tackle", Category: 3, Kind: "rod", AttrsJSON: "{}", ConfigJSON: "{}", AssetIDsJSON: "[]"}}))
	check(db.SaveOfcmContentDefinitions(ctx, pack, []store.OfcmContentDefinition{{
		ContentID: "angler.rod", ModID: "angler", Kind: "item", DisplayName: "Rod", PropertiesJSON: `{"systemId":"angler.rod"}`, DataJSON: "{}",
	}, {
		ContentID: "angler.shop", ModID: "angler", Kind: "shop", DisplayName: "Tackle", PropertiesJSON: `{"nativeAppend":"selected","nativeStoreIds":"fishing_store_01"}`,
		DataJSON: `{"items":[{"id":"angler.rod","itemId":"angler.rod","currency":"silver","silver":1}]}`,
	}}))
	p := NewPersistence(db)
	check(p.SaveOfcmBinding(ctx, ofcmcontent.Binding{UserID: 7, APIVersion: ofcmcontent.APIVersion, ClientID: "test", ContentHash: pack, Accepted: true, Mods: []ofcmcontent.Mod{{ID: "angler", Version: "1.0.0"}}, Capabilities: []string{"content.items"}}, time.Hour))
	check(db.BindOfcmItemNumericIDs(ctx, 7, pack, []store.OfcmItemBinding{{SystemID: "angler.rod", NumericID: 16437}}))
	service := newRPCService(config.OFCM{}, p, fakeTokenStore{}, logging.Discard())
	read := service.methods["ofcm.shop.shelf"].handler
	for _, tc := range []struct {
		id    int64
		store string
		price int64
	}{{7, "tool_store_01", 0}, {7, "fishing_store_01", 1}, {8, "fishing_store_01", 0}, {7, "tool_store_01", 0}} {
		resp, err := read(ctx, RPCContext{UserID: tc.id}, json.RawMessage(`{"storeId":"`+tc.store+`","itemIds":["angler.rod","missing"]}`))
		check(err)
		var out struct {
			StoreID string
			Prices  map[string]int64
		}
		check(json.Unmarshal(resp, &out))
		if out.StoreID != tc.store || out.Prices["angler.rod"] != tc.price || len(out.Prices) != int(tc.price) {
			t.Fatal(string(resp))
		}
	}
}
