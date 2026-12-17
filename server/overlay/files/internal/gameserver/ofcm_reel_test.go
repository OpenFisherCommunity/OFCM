package gameserver

import (
	"context"
	"testing"

	"rf4server/internal/config"
	"rf4server/internal/logging"
	"rf4server/internal/ofcmschema"
	"rf4server/internal/store"
)

// Do not run in parallel: the simulator loads one shared repair catalog.
func TestOfcmWorkshopUsesOriginalStaticModel(t *testing.T) {
	const uid int64 = 1000001
	db := openStaticTestDB(t)
	ctx := store.WithItemOwner(context.Background(), uid)
	must := func(err error) {
		t.Helper()
		if err != nil {
			t.Fatal(err)
		}
	}
	must(ofcmschema.Apply(ctx, db.SQL))
	srv := NewServer(config.Game{}, logging.Discard(), nil)
	srv.SetDB(db)
	_, _, err := srv.LoadCompatTable()
	must(err)
	base, err := db.GetItemDefByItemID(ctx, "spin_5820")
	must(err)
	install := func(hash, config string) {
		item := store.OfcmItemDef{ItemID: "demo.pack.reel", NumericID: 50123, Category: 6, Kind: "item",
			DisplayName: "Test Reel", ContentHash: hash, ConfigJSON: config, AttrsJSON: base.AttrsJSON, AssetIDsJSON: "[]"}
		must(db.SaveOfcmContentPack(ctx, store.OfcmContentPack{ContentHash: hash, APIVersion: "ofcm.v1", ClientID: "test",
			ModsJSON: "[]", CapabilitiesJSON: "[]", ManifestJSON: "{}"}, []store.OfcmItemDef{item}))
		activateGameserverOfcmBinding(t, db, uid, hash)
		must(db.BindOfcmItemNumericIDs(ctx, uid, hash, []store.OfcmItemBinding{{SystemID: item.ItemID, NumericID: item.NumericID}}))
	}
	install("reel-v1", `{"templateSystemId":"spin_5820"}`)
	old, err := srv.CreateItem(ctx, uid, "demo.pack.reel", "backpack", 1)
	must(err)
	install("reel-v2", `{"templateSystemId":"mono_15065"}`)
	current, err := srv.CreateItem(ctx, uid, "demo.pack.reel", "backpack", 1)
	must(err)
	if srv.ofcmWorkshopKey(ctx, old) != base.ItemID || srv.ofcmWorkshopKey(ctx, current) != "" {
		t.Fatal("template must use the creation snapshot, match category and have exact compatibility data")
	}
	spool, err := db.GetItemDefByItemID(ctx, "ef_spool_spark200012")
	must(err)
	if !srv.ofcmReplacementAllowed(ctx, old, 8, spool) || srv.ofcmReplacementAllowed(ctx, old, 9, spool) ||
		srv.ofcmReplacementAllowed(ctx, current, 8, spool) {
		t.Fatal("repair choices must be restricted to this reel and slot")
	}
}
