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

func TestOfcmFactoryPartPreservesIdentityWhenCatalogChanges(t *testing.T) {
	const uid int64 = 1000001
	db := openStaticTestDB(t)
	ctx := store.WithItemOwner(t.Context(), uid)
	must := func(err error) {
		t.Helper()
		if err != nil {
			t.Fatal(err)
		}
	}
	must(ofcmschema.Apply(ctx, db.SQL))
	s := NewServer(config.Game{}, logging.Discard(), nil)
	s.SetDB(db)
	reel, err := db.GetItemDefByItemID(ctx, "spin_5820")
	must(err)
	spool, err := db.GetItemDefByItemID(ctx, "ef_spool_spark200012")
	must(err)
	const slot = "dlfjnokncfl"
	attrs := defAttrs(reel)
	attrs[slot] = map[string]any{"nhjofmmmngl": "test.spool", "mgkfaekpnoj": 8}
	save := func(hash string) {
		must(db.SaveOfcmContentPack(ctx, store.OfcmContentPack{ContentHash: hash, APIVersion: "ofcm.v1", ClientID: "test", ModsJSON: "[]", CapabilitiesJSON: "[]", ManifestJSON: "{}"},
			[]store.OfcmItemDef{
				{ItemID: "test.reel", Category: 6, ContentHash: hash, AttrsJSON: store.OfcmItemDefJSON(attrs)},
				{ItemID: "test.spool", Category: 8, ContentHash: hash, AttrsJSON: spool.AttrsJSON},
			}))
		activateGameserverOfcmBinding(t, db, uid, hash)
	}
	bind := func(hash string, a, b int64) {
		must(db.BindOfcmItemNumericIDs(ctx, uid, hash, []store.OfcmItemBinding{
			{SystemID: "test.reel", NumericID: a}, {SystemID: "test.spool", NumericID: b}}))
	}
	save("first")
	bind("first", 50101, 50102)
	item, err := s.CreateItem(ctx, uid, "test.reel", "backpack", 1)
	must(err)
	saved, err := db.GetItemByGUID(ctx, item.GUID)
	must(err)
	fields, err := FieldsFromJSON(saved.FieldsJSON)
	must(err)
	i := fieldIdxByCS(saved.WireClass, slot)
	child := fields[i].Val
	if child == nil || child.Fields[fieldIdxByCS(child.Class, csNumericID)].U32() != 50102 {
		t.Fatal("missing saved spool")
	}
	for _, hash := range []string{"first", "next"} {
		if hash != "first" {
			save(hash)
		}
		bind(hash, 50102, 50101)
		tree, e := s.ItemToTree(ctx, saved)
		must(e)
		part := tree.Fields[i].Val
		if tree.Fields[fieldIdxByCS(tree.Class, csNumericID)].U32() != 50102 || part.Fields[fieldIdxByCS(part.Class, csNumericID)].U32() != 50101 || part.Fields[fieldIdxByCS(part.Class, csGUID)].Hex != uuidLike(saved.GUID, slot) {
			t.Fatal("outgoing IDs must match this client's catalog without replacing the slot")
		}
		if original := s.nestedItemDef(ctx, child); original == nil || original.ItemID != "test.spool" || original.ContentHash != "first" {
			t.Errorf("physics used another item after rebinding %s", hash)
		}
	}
	after, err := db.GetItemByGUID(ctx, saved.GUID)
	must(err)
	if after.FieldsJSON != saved.FieldsJSON || after.NumericID != 50101 {
		t.Fatal("wire projection changed the save")
	}
}
