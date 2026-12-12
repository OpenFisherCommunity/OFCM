package ofcmhost

import (
	"context"
	"encoding/json"
	"testing"
	"time"

	"rf4server/internal/config"
	"rf4server/internal/gameserver"
	"rf4server/internal/logging"
	"rf4server/internal/ofcmschema"
	"rf4server/internal/store"
	"rf4server/internal/tunnel"
)

func TestActionCapabilityMapping(t *testing.T) {
	cases := map[string]string{
		"grantItem": "items.grant", "consumeItem": "items.consume",
		"sendChat": "chat.send", "sendNotification": "chat.send",
		"setModState": "state.write", "publishEvent": "events.publish", "unknown": "",
	}
	for action, want := range cases {
		if got := actionCapability(action); got != want {
			t.Fatalf("action %s capability=%q want %q", action, got, want)
		}
	}
}

func TestEventPublishCapabilityMapping(t *testing.T) {
	cases := map[string]string{
		"ofcm.map.teleport": "content.maps", "ofcm.shop.open": "content.items",
		"ofcm.interaction.prompt": "content.maps", "ofcm.notification": "",
	}
	for event, want := range cases {
		if got := eventPublishCapability(event); got != want {
			t.Fatalf("event %s capability=%q want %q", event, got, want)
		}
	}
}

func TestExecuteServerRPCGrantsOnlyModOwnedContent(t *testing.T) {
	db, err := store.Open(t.TempDir() + "/ofcm-grant.db")
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { _ = db.Close() })
	ctx := context.Background()
	if err := db.Migrate(); err != nil {
		t.Fatal(err)
	}
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	const userID int64 = 3001
	const contentHash = "grant-pack"
	item := store.OfcmItemDef{
		ItemID: "community.example.item.generated", NumericID: 16436, ContentHash: contentHash,
		DisplayName: "Generated Item", Category: 28, Kind: "float",
		AttrsJSON: `{"hgaijieklek":20992,"hkgndoipdlc":1093664768,"ggjgkaebbid":1123024896}`,
	}
	if err := db.SaveOfcmContentPack(ctx, store.OfcmContentPack{
		ContentHash: contentHash, APIVersion: "ofcm.v1", ClientID: "test",
		ModsJSON: `[{"id":"community.example","version":"1.0.0"}]`, CapabilitiesJSON: `["items.grant"]`, ManifestJSON: `{}`,
	}, []store.OfcmItemDef{item}); err != nil {
		t.Fatal(err)
	}
	now := float64(time.Now().Unix())
	if _, err := db.SQL.ExecContext(ctx, `
		INSERT INTO ofcm_content_definition(content_hash,content_id,mod_id,kind,display_name,properties_json,data_json,updated_at)
		VALUES(?,?,?,?,?,?,?,?)`, contentHash, item.ItemID, "community.example", "item", item.DisplayName, `{}`, `{}`, now); err != nil {
		t.Fatal(err)
	}
	if _, err := db.SQL.ExecContext(ctx, `
		INSERT INTO gw_ofcm_binding(userid,api_version,client_id,content_hash,mods_json,capabilities_json,accepted,reason,updated_at,expires_at)
		VALUES(?,?,?,?,?,?,?,?,?,?)`, userID, "ofcm.v1", "test", contentHash,
		`[{"id":"community.example","version":"1.0.0"}]`, `["items.grant"]`, 1, "", now, now+3600); err != nil {
		t.Fatal(err)
	}
	if err := db.BindOfcmItemNumericIDs(ctx, userID, contentHash, []store.OfcmItemBinding{{
		SystemID: item.ItemID, NumericID: item.NumericID,
	}}); err != nil {
		t.Fatal(err)
	}
	srv := gameserver.NewServer(config.Game{}, logging.Discard(), nil)
	srv.SetDB(db)
	rt := &Runtime{server: srv}
	payload, _ := json.Marshal(map[string]any{"itemId": item.ItemID, "count": 1, "container": "backpack"})
	result, err := rt.ExecuteServerRPC(ctx, tunnel.RPCRequest{
		ID: "grant-1", UserID: userID, ModID: "community.example",
		Method: "ofcm.items.grant", Payload: payload,
	})
	if err != nil {
		t.Fatal(err)
	}
	var response struct {
		Granted bool   `json:"granted"`
		ItemID  string `json:"itemId"`
	}
	if err := json.Unmarshal(result, &response); err != nil {
		t.Fatal(err)
	}
	if !response.Granted || response.ItemID != item.ItemID {
		t.Fatalf("response=%+v", response)
	}
	var count int
	if err := db.SQL.QueryRow(`SELECT COUNT(*) FROM item WHERE uid=? AND item_id=?`, userID, item.ItemID).Scan(&count); err != nil || count != 1 {
		t.Fatalf("granted rows=%d err=%v", count, err)
	}
	if _, err := rt.ExecuteServerRPC(ctx, tunnel.RPCRequest{
		ID: "grant-2", UserID: userID, ModID: "community.other",
		Method: "ofcm.items.grant", Payload: payload,
	}); err == nil {
		t.Fatal("another Mod must not grant this item")
	}
}

func TestBuildFishingSnapshotProjectsPendingFish(t *testing.T) {
	snapshot := buildFishingSnapshot([]*store.FishingState{
		{
			GearGUID: "gear-1", CastActive: true, Hooked: true,
			DepthCM: 245,
			Pending: &store.FishingFish{
				FishGUID: "fish-1", Species: "pike", Grade: 3,
				WeightG: 4200, LengthM: 0.81,
			},
		},
	}, time.Unix(123, 0))
	if snapshot.At != 123 || len(snapshot.Rods) != 1 {
		t.Fatalf("snapshot=%+v", snapshot)
	}
	rod := snapshot.Rods[0]
	if rod.State != "fighting" || rod.FishGUID != "fish-1" || rod.WeightG != 4200 || rod.Stamina != -1 {
		t.Fatalf("rod=%+v", rod)
	}
}
