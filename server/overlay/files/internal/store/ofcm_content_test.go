package store

import (
	"context"
	"database/sql"
	"encoding/json"
	"path/filepath"
	"testing"
	"time"

	"rf4server/internal/ofcmschema"
)

func TestOfcmItemDefinitionOverlay(t *testing.T) {
	db := openIntegrityTestDB(t)
	ctx := context.Background()
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	item := OfcmItemDef{
		ItemID: "ofcm_test_float", NumericID: 1_234_567_890, ContentHash: "abc123",
		DisplayName: "OFCM Test Float", Category: 28, Kind: "float", Brand: "ofcm",
		ConfigType: "jjpfbijlcgl", AttrsJSON: `{"hgaijieklek":20992,"hkgndoipdlc":1093664768}`,
		ConfigJSON: `{"name":"OFCM Test Float"}`, AssetIDsJSON: `[]`,
	}
	if err := db.SaveOfcmContentPack(ctx, OfcmContentPack{
		ContentHash: "abc123", APIVersion: "ofcm.v1", ClientID: "test",
		ModsJSON: `[]`, CapabilitiesJSON: `["content.items"]`, ManifestJSON: `{}`,
	}, []OfcmItemDef{item}); err != nil {
		t.Fatal(err)
	}
	activateTestOfcmBinding(t, db.SQL, 7, "abc123")
	if err := db.BindOfcmItemNumericIDs(ctx, 7, "abc123", []OfcmItemBinding{{
		SystemID: item.ItemID, NumericID: item.NumericID,
	}}); err != nil {
		t.Fatal(err)
	}
	ctx = WithItemOwner(ctx, 7)
	byID, err := db.GetItemDefByItemID(ctx, item.ItemID)
	if err != nil || byID.NumericID != item.NumericID || byID.Category != 28 {
		t.Fatalf("by item id=%+v err=%v", byID, err)
	}
	byNumeric, err := db.GetItemDef(ctx, item.NumericID)
	if err != nil || byNumeric.ItemID != item.ItemID {
		t.Fatalf("by numeric=%+v err=%v", byNumeric, err)
	}
	categories, err := db.ItemDefCategories(ctx, []int64{item.NumericID})
	if err != nil || categories[item.NumericID] != 28 {
		t.Fatalf("categories=%v err=%v", categories, err)
	}
	byCategory, err := db.ListItemDefsByCategory(ctx, 28)
	if err != nil {
		t.Fatal(err)
	}
	found := false
	for _, def := range byCategory {
		if def.ItemID == item.ItemID {
			found = true
		}
	}
	if !found {
		t.Fatal("ofcm item missing from category list")
	}
}

func TestOfcmItemCannotShadowStaticDefinition(t *testing.T) {
	db, err := OpenWithStatic(filepath.Join(t.TempDir(), "ofcm-shadow.db"),
		filepath.Join("..", "..", "server_data", "static.sqlite3"))
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { _ = db.Close() })
	if err := db.Migrate(); err != nil {
		t.Fatal(err)
	}
	err = db.SaveOfcmContentPack(context.Background(), OfcmContentPack{
		ContentHash: "shadow", APIVersion: "ofcm.v1", ClientID: "test",
		ModsJSON: `[]`, CapabilitiesJSON: `[]`, ManifestJSON: `{}`,
	}, []OfcmItemDef{{
		ItemID: "worm_01", NumericID: 1_234_567_891, ContentHash: "shadow",
		DisplayName: "shadow", Category: 27,
	}})
	if err == nil {
		t.Fatal("ofcm definition must not shadow static item_id")
	}
}

func TestOfcmItemBindingUpdatesActualNumericID(t *testing.T) {
	db := openIntegrityTestDB(t)
	ctx := context.Background()
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	item := OfcmItemDef{
		ItemID: "ofcm_unbound_float", NumericID: 0, ContentHash: "bind-pack",
		DisplayName: "OFCM Unbound Float", Category: 28, Kind: "float",
		AttrsJSON: `{"hgaijieklek":20992}`, ConfigJSON: `{}`, AssetIDsJSON: `[]`,
	}
	if err := db.SaveOfcmContentPack(ctx, OfcmContentPack{
		ContentHash: "bind-pack", APIVersion: "ofcm.v1", ClientID: "test",
		ModsJSON: `[]`, CapabilitiesJSON: `[]`, ManifestJSON: `{}`,
	}, []OfcmItemDef{item}); err != nil {
		t.Fatal(err)
	}
	if _, err := db.GetItemDefByItemID(ctx, item.ItemID); err == nil {
		t.Fatal("unbound player must not see OFCM definitions")
	}
	activateTestOfcmBinding(t, db.SQL, 9, "bind-pack")
	if err := db.BindOfcmItemNumericIDs(ctx, 9, "bind-pack", []OfcmItemBinding{{
		SystemID: item.ItemID, NumericID: 16434,
	}}); err != nil {
		t.Fatal(err)
	}
	ctx = WithItemOwner(ctx, 9)
	bound, err := db.GetItemDefByItemID(ctx, item.ItemID)
	if err != nil || bound.NumericID != 16434 {
		t.Fatalf("bound=%+v err=%v", bound, err)
	}
}

func activateTestOfcmBinding(t *testing.T, db *sql.DB, userID int64, contentHash string) {
	t.Helper()
	activateTestOfcmBindingWithMods(t, db, userID, contentHash, nil)
}

func activateTestOfcmBindingWithMods(t *testing.T, db *sql.DB, userID int64, contentHash string, modIDs []string) {
	t.Helper()
	mods := make([]map[string]string, 0, len(modIDs))
	for _, modID := range modIDs {
		mods = append(mods, map[string]string{"id": modID, "version": "1.0.0"})
	}
	modsJSON, err := json.Marshal(mods)
	if err != nil {
		t.Fatal(err)
	}
	now := float64(time.Now().Unix())
	_, err = db.Exec(`INSERT INTO gw_ofcm_binding(
		userid,api_version,client_id,content_hash,mods_json,capabilities_json,accepted,reason,updated_at,expires_at)
		VALUES(?,?,?,?,?,?,?,?,?,?)
		ON CONFLICT(userid) DO UPDATE SET content_hash=excluded.content_hash,accepted=1,
		  updated_at=excluded.updated_at,expires_at=excluded.expires_at`,
		userID, "ofcm.v1", "test", contentHash, string(modsJSON), "[]", 1, "", now, now+3600)
	if err != nil {
		t.Fatal(err)
	}
}

func TestOfcmNumericIDsAreIsolatedPerPlayer(t *testing.T) {
	db := openIntegrityTestDB(t)
	ctx := context.Background()
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	makePack := func(hash, itemID string) {
		if err := db.SaveOfcmContentPack(ctx, OfcmContentPack{
			ContentHash: hash, APIVersion: "ofcm.v1", ClientID: "test",
			ModsJSON: `[]`, CapabilitiesJSON: `[]`, ManifestJSON: `{}`,
		}, []OfcmItemDef{{
			ItemID: itemID, NumericID: 16435, ContentHash: hash,
			DisplayName: itemID, Category: 28, Kind: "float", AttrsJSON: `{}`,
		}}); err != nil {
			t.Fatal(err)
		}
	}
	makePack("pack-a", "ofcm_float_a")
	makePack("pack-b", "ofcm_float_b")
	activateTestOfcmBinding(t, db.SQL, 1001, "pack-a")
	activateTestOfcmBinding(t, db.SQL, 1002, "pack-b")
	if err := db.BindOfcmItemNumericIDs(ctx, 1001, "pack-a", []OfcmItemBinding{{SystemID: "ofcm_float_a", NumericID: 16435}}); err != nil {
		t.Fatal(err)
	}
	if err := db.BindOfcmItemNumericIDs(ctx, 1002, "pack-b", []OfcmItemBinding{{SystemID: "ofcm_float_b", NumericID: 16435}}); err != nil {
		t.Fatal(err)
	}
	a, err := db.GetItemDef(WithItemOwner(ctx, 1001), 16435)
	if err != nil || a.ItemID != "ofcm_float_a" {
		t.Fatalf("player a def=%+v err=%v", a, err)
	}
	b, err := db.GetItemDef(WithItemOwner(ctx, 1002), 16435)
	if err != nil || b.ItemID != "ofcm_float_b" {
		t.Fatalf("player b def=%+v err=%v", b, err)
	}
	if _, err := db.GetItemDef(ctx, 16435); err == nil {
		t.Fatal("context without player owner must not resolve OFCM numeric id")
	}
}

func TestOfcmItemOriginSurvivesBindingChange(t *testing.T) {
	db := openIntegrityTestDB(t)
	ctx := context.Background()
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	save := func(hash string, category int64, config string) {
		if err := db.SaveOfcmContentPack(ctx, OfcmContentPack{
			ContentHash: hash, APIVersion: "ofcm.v1", ClientID: "test",
			ModsJSON: `[]`, CapabilitiesJSON: `[]`, ManifestJSON: `{}`,
		}, []OfcmItemDef{{
			ItemID: "ofcm_origin_item", NumericID: 16435, ContentHash: hash,
			DisplayName: hash, Category: category, ConfigType: config, AttrsJSON: `{}`,
		}}); err != nil {
			t.Fatal(err)
		}
	}
	save("origin-a", 28, "float")
	save("origin-b", 27, "float")
	save("origin-c", 28, "other")
	save("origin-d", 28, "float")
	tx, err := db.SQL.BeginTx(ctx, nil)
	if err != nil {
		t.Fatal(err)
	}
	if err := RecordOfcmItemOriginTx(ctx, tx, "0123456789abcdef0123456789abcdef", "origin-a", "ofcm_origin_item"); err != nil {
		t.Fatal(err)
	}
	if err := tx.Commit(); err != nil {
		t.Fatal(err)
	}
	it := &Item{GUID: "0123456789abcdef0123456789abcdef", UID: 1003, ItemID: "ofcm_origin_item", NumericID: 16435}
	check := func(owner, want int64) {
		t.Helper()
		def, err := db.GetItemDefForItem(WithItemOwner(ctx, owner), it)
		if err != nil || def == nil || def.Category != 28 || def.ContentHash != "origin-a" || def.NumericID != want {
			t.Fatalf("owner %d: want original definition with id %d, got %+v err=%v", owner, want, def, err)
		}
	}
	for _, tc := range []struct {
		hash string
		want int64
	}{{"origin-b", 16435}, {"origin-c", 16435}, {"origin-d", 26435}} {
		activateTestOfcmBinding(t, db.SQL, it.UID, tc.hash)
		if err := db.BindOfcmItemNumericIDs(ctx, it.UID, tc.hash, []OfcmItemBinding{{
			SystemID: it.ItemID, NumericID: 26435,
		}}); err != nil {
			t.Fatal(err)
		}
		check(it.UID, tc.want)
	}
	check(1004, 16435)
	if _, err := db.SQL.ExecContext(ctx, "UPDATE gw_ofcm_binding SET expires_at=0 WHERE userid=?", it.UID); err != nil {
		t.Fatal(err)
	}
	check(it.UID, 16435)
}

func TestOfcmTemplateScopeAndRollback(t *testing.T) {
	db := openIntegrityTestDB(t)
	ctx := context.Background()
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	pack := OfcmContentPack{ContentHash: "old", APIVersion: "ofcm.v1", ClientID: "test",
		ModsJSON: "[]", CapabilitiesJSON: "[]", ManifestJSON: "{}"}
	if err := db.SaveOfcmContentPack(ctx, pack, []OfcmItemDef{{ItemID: "old_parent", AttrsJSON: `{"old":true}`}}); err != nil {
		t.Fatal(err)
	}
	activateTestOfcmBinding(t, db.SQL, 7, "old")
	if err := db.BindOfcmItemNumericIDs(ctx, 7, "old", []OfcmItemBinding{{SystemID: "old_parent", NumericID: 1234567}}); err != nil {
		t.Fatal(err)
	}
	ctx = WithItemOwner(ctx, 7)
	if _, err := db.GetItemDefByItemID(ctx, "old_parent"); err != nil {
		t.Fatal(err)
	}
	pack.ContentHash = "new"
	items := []OfcmItemDef{
		{ItemID: "a", TemplateSystemID: "b", AttrsJSON: `{"a":1}`},
		{ItemID: "b", TemplateSystemID: "a", AttrsJSON: `{"b":2}`},
	}
	if err := db.SaveOfcmContentPack(ctx, pack, items); err == nil {
		t.Fatal("accepted circular item templates")
	}
	// A failed insert must release the hash. An external name must not pick
	// up this player's previous pack, even when the binding is still active.
	items[1].TemplateSystemID = "old_parent"
	if err := db.SaveOfcmContentPack(ctx, pack, items); err != nil {
		t.Fatal(err)
	}
	var raw string
	if err := db.SQL.QueryRow("SELECT attrs_json FROM ofcm_item_definition WHERE content_hash='new' AND item_id='a'").Scan(&raw); err != nil {
		t.Fatal(err)
	}
	if raw != `{"a":1,"b":2}` || items[0].TemplateSystemID != "b" || items[0].AttrsJSON != `{"a":1}` {
		t.Fatalf("unexpected inheritance or input mutation: %s, %+v", raw, items)
	}
}

func TestOfcmContentHashIsImmutable(t *testing.T) {
	db := openIntegrityTestDB(t)
	ctx := context.Background()
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	pack := OfcmContentPack{
		ContentHash: "immutable-pack", APIVersion: "ofcm.v1", ClientID: "test",
		ModsJSON: `[]`, CapabilitiesJSON: `[]`, ManifestJSON: `{}`,
	}
	if err := db.SaveOfcmContentPack(ctx, pack, []OfcmItemDef{{
		ItemID: "ofcm_original", NumericID: 1, ContentHash: "immutable-pack",
		DisplayName: "original", Category: 28, AttrsJSON: `{}`,
	}}); err != nil {
		t.Fatal(err)
	}
	if err := db.SaveOfcmContentPack(ctx, pack, []OfcmItemDef{{
		ItemID: "ofcm_poisoned", NumericID: 2, ContentHash: "immutable-pack",
		DisplayName: "poisoned", Category: 28, AttrsJSON: `{}`,
	}}); err != nil {
		t.Fatal(err)
	}
	var count int
	if err := db.SQL.QueryRow(`SELECT COUNT(*) FROM ofcm_item_definition
		WHERE content_hash='immutable-pack' AND item_id='ofcm_poisoned'`).Scan(&count); err != nil {
		t.Fatal(err)
	}
	if count != 0 {
		t.Fatal("same content hash must not accept replacement definitions")
	}
}

func TestOfcmContentIsIsolatedPerPlayerAndSupportsGlobal(t *testing.T) {
	db := openIntegrityTestDB(t)
	ctx := context.Background()
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	savePack := func(hash string) {
		if err := db.SaveOfcmContentPack(ctx, OfcmContentPack{
			ContentHash: hash, APIVersion: "ofcm.v1", ClientID: "test",
			ModsJSON: `[]`, CapabilitiesJSON: `[]`, ManifestJSON: `{}`,
		}, nil); err != nil {
			t.Fatal(err)
		}
	}
	savePack("content-a")
	savePack("content-b")
	if err := db.SaveOfcmContentDefinitions(ctx, "content-a", []OfcmContentDefinition{
		{ContentID: "test.fish", ModID: "community.a", Kind: "fish", DataJSON: `{"fishKey":"test_fish","minWeightG":4}`},
		{ContentID: "shared.shop", ModID: "community.a", Kind: "shop", DisplayName: "Shop A", DataJSON: `{"items":[{"id":"a"}]}`},
		{ContentID: "shared.map", ModID: "community.a", Kind: "map", DisplayName: "Map A", DataJSON: `{"fishRoster":[{"fishKey":"test_fish","weight":99},"only_in_player"],"pointsOfInterest":[{"id":"dock","kind":"shop","interaction":"a"}]}`},
	}); err != nil {
		t.Fatal(err)
	}
	if err := db.SaveOfcmContentDefinitions(ctx, "content-b", []OfcmContentDefinition{
		{ContentID: "shared.shop", ModID: "community.b", Kind: "shop", DisplayName: "Shop B", DataJSON: `{"items":[{"id":"b"}]}`},
		{ContentID: "shared.map", ModID: "community.b", Kind: "map", DisplayName: "Map B", DataJSON: `{"pointsOfInterest":[{"id":"dock","kind":"shop","interaction":"b"}]}`},
	}); err != nil {
		t.Fatal(err)
	}
	activateTestOfcmBindingWithMods(t, db.SQL, 2001, "content-a", []string{"community.a"})
	activateTestOfcmBindingWithMods(t, db.SQL, 2002, "content-b", []string{"community.b"})

	shopA, found, err := db.ResolveOfcmShop(ctx, 2001, "shared.shop")
	if err != nil || !found || shopA.ModID != "community.a" {
		t.Fatalf("shop a=%+v found=%v err=%v", shopA, found, err)
	}
	shopB, found, err := db.ResolveOfcmShop(ctx, 2002, "shared.shop")
	if err != nil || !found || shopB.ModID != "community.b" {
		t.Fatalf("shop b=%+v found=%v err=%v", shopB, found, err)
	}
	poiA, found, err := db.ResolveOfcmPOI(ctx, 2001, "shared.map", "dock")
	if err != nil || !found || poiA.ModID != "community.a" || poiA.Interaction != "a" {
		t.Fatalf("poi a=%+v found=%v err=%v", poiA, found, err)
	}
	if _, found, err := db.ResolveOfcmShop(ctx, 2999, "shared.shop"); err != nil || found {
		t.Fatalf("unbound player must not resolve shop: found=%v err=%v", found, err)
	}

	// Updating a package can remove an entire destination, a counter or just
	// one POI. A matching author ID must not resurrect the old content.
	savePack("retired-a")
	if err := db.SaveOfcmContentDefinitions(ctx, "retired-a", []OfcmContentDefinition{
		{ContentID: "retired.fish", ModID: "community.a", Kind: "fish", DataJSON: `{"fishKey":"retired_fish"}`},
		{ContentID: "retired.shop", ModID: "community.a", Kind: "shop", DataJSON: `{"items":[{"id":"gone"}]}`},
		{ContentID: "retired.map", ModID: "community.a", Kind: "map", DataJSON: `{"waterRects":[{"x":20,"z":10,"sx":40,"sz":40}],"fishRoster":[{"fishKey":"retired_fish","weight":1}],"pointsOfInterest":[{"id":"pier","kind":"dock"}]}`},
		{ContentID: "shared.map", ModID: "community.a", Kind: "map", DataJSON: `{"pointsOfInterest":[{"id":"old","kind":"dock"}]}`},
	}); err != nil {
		t.Fatal(err)
	}
	if _, found, err := db.ResolveOfcmContent(ctx, 2001, "retired.map", "map"); found || err != nil {
		t.Errorf("retired map visible: found=%v err=%v", found, err)
	}
	for id, poi := range map[string]string{"retired.map": "pier", "shared.map": "old"} {
		if _, found, err := db.ResolveOfcmPOI(ctx, 2001, id, poi); found || err != nil {
			t.Errorf("retired POI %s/%s visible: found=%v err=%v", id, poi, found, err)
		}
	}
	if _, found, err := db.ResolveOfcmShop(ctx, 2001, "retired.shop"); found || err != nil {
		t.Errorf("retired shop visible: found=%v err=%v", found, err)
	}

	if _, found, err := db.OfcmWaterRects(ctx, 2001, "retired.map"); found || err != nil {
		t.Errorf("retired water visible: found=%v err=%v", found, err)
	}
	if _, found, err := db.OfcmFishProfile(ctx, 2001, "retired_fish"); found || err != nil {
		t.Errorf("retired species visible: found=%v err=%v", found, err)
	}
	if rows, err := db.OfcmFishRoster(ctx, 2001, "retired.map"); len(rows) != 0 || err != nil {
		t.Errorf("retired roster visible: len=%d err=%v", len(rows), err)
	}

	savePack("server-a")
	now := float64(time.Now().Unix())
	if _, err := db.SQL.ExecContext(ctx, `
		INSERT INTO ofcm_mod_install(mod_id,version,protocol,contract_hash,server_hash,expected_client_hash,
		                              capabilities_json,manifest_json,enabled,installed_at,updated_at)
		VALUES(?,?,?,?,?,?,?,?,?,?,?)`,
		"community.a", "1.0.0", "ofcm.mod.v1", "server-a", "", "", "[]",
		`{"scope":"player"}`, 1, now, now); err != nil {
		t.Fatal(err)
	}
	if err := db.SaveOfcmContentDefinitions(ctx, "server-a", []OfcmContentDefinition{{
		ContentID: "shared.shop", ModID: "community.a", Kind: "shop",
		DisplayName: "Authoritative Shop A", DataJSON: `{"items":[{"id":"server"}]}`,
	}, {
		ContentID: "test.fish", ModID: "community.a", Kind: "fish", DataJSON: `{"fishKey":"test_fish","minWeightG":36}`,
	}, {
		ContentID: "shared.map", ModID: "community.a", Kind: "map", DataJSON: `{"fishRoster":[{"fishKey":"test_fish","weight":7}]}`,
	}}); err != nil {
		t.Fatal(err)
	}
	if _, ok, err := db.ResolveOfcmPOI(ctx, 2001, "shared.map", "dock"); err != nil || ok {
		t.Fatalf("deleted POI resolved: %v %v", ok, err)
	}
	if err := db.SaveOfcmContentDefinitions(ctx, "expired", []OfcmContentDefinition{
		{ContentID: "old.shop", ModID: "community.a", Kind: "shop", DataJSON: `{"items":[]}`},
	}); err != nil {
		t.Fatal(err)
	}
	if _, ok, err := db.ResolveOfcmShop(ctx, 2001, "old.shop"); err != nil || ok {
		t.Fatalf("deleted shop resolved: %v %v", ok, err)
	}
	// Negotiated aggregate and installed server contracts have different hashes.
	// A roster must stay with its map, including species removed by the server.
	fish, ok, err := db.OfcmFishProfile(ctx, 2001, "test_fish")
	if err != nil || !ok || fish.ContentHash != "server-a" || fish.MinWeightG != 36 {
		t.Errorf("wrong fish authority: %s/%d err=%v", fish.ContentHash, fish.MinWeightG, err)
	}
	rows, err := db.OfcmFishRoster(ctx, 2001, "shared.map")
	if err != nil || len(rows) != 1 || rows[0].FishKey != "test_fish" || rows[0].Catches != 7 {
		t.Errorf("mixed player and server rosters: %v err=%v", rows, err)
	}
	authoritative, found, err := db.ResolveOfcmShop(ctx, 2001, "shared.shop")
	if err != nil || !found || authoritative.ContentHash != "server-a" {
		t.Fatalf("authoritative shop=%+v found=%v err=%v", authoritative, found, err)
	}
	if _, err := db.SQL.ExecContext(ctx, `UPDATE ofcm_mod_install SET enabled=0 WHERE mod_id='community.a'`); err != nil {
		t.Fatal(err)
	}
	if _, found, err := db.ResolveOfcmShop(ctx, 2001, "shared.shop"); err != nil || found {
		t.Fatalf("disabled Mod content must be hidden: found=%v err=%v", found, err)
	}
	if _, err := db.SQL.ExecContext(ctx, `UPDATE ofcm_mod_install SET enabled=1 WHERE mod_id='community.a'`); err != nil {
		t.Fatal(err)
	}

	savePack("content-global")
	if _, err := db.SQL.ExecContext(ctx, `
		INSERT INTO ofcm_mod_install(mod_id,version,protocol,contract_hash,server_hash,expected_client_hash,
		                              capabilities_json,manifest_json,enabled,installed_at,updated_at)
		VALUES(?,?,?,?,?,?,?,?,?,?,?)`,
		"community.global", "1.0.0", "ofcm.mod.v1", "", "", "", "[]", `{"scope":"global"}`, 1, 1.0, 1.0); err != nil {
		t.Fatal(err)
	}
	if err := db.SaveOfcmContentDefinitions(ctx, "content-global", []OfcmContentDefinition{{
		ContentID: "global.notice", ModID: "community.global", Kind: "notice",
		DisplayName: "Global Notice", DataJSON: `{}`,
	}}); err != nil {
		t.Fatal(err)
	}
	if _, found, err := db.ResolveOfcmContent(ctx, 2999, "global.notice", "notice"); err != nil || !found {
		t.Fatalf("global content must be visible without binding: found=%v err=%v", found, err)
	}
}

func TestOfcmUserHasTeleportCapability(t *testing.T) {
	db := openIntegrityTestDB(t)
	ctx := context.Background()
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	now := float64(time.Now().Unix())
	insertInstalledMod := func(t *testing.T, modID, capabilitiesJSON string) {
		t.Helper()
		if _, err := db.SQL.ExecContext(ctx, `
			INSERT INTO ofcm_mod_install(mod_id, version, protocol, contract_hash, server_hash,
			                             expected_client_hash, capabilities_json, manifest_json, enabled,
			                             installed_at, updated_at)
			VALUES(?, '1.0.0', 'ofcm.mod.v1', '', '', '', ?, '{}', 1, ?, ?)`,
			modID, capabilitiesJSON, now, now); err != nil {
			t.Fatal(err)
		}
	}
	insertInstalledMod(t, "community.tp", `["player.teleport"]`)
	insertInstalledMod(t, "community.plain", `["content.items"]`)

	activateTestOfcmBindingWithMods(t, db.SQL, 7, "tp-pack", []string{"community.tp", "community.plain"})
	bound, err := db.OfcmUserHasTeleportCapability(ctx, 7)
	if err != nil || !bound {
		t.Fatalf("绑定含 player.teleport 的 Mod 应命中: bound=%v err=%v", bound, err)
	}

	activateTestOfcmBindingWithMods(t, db.SQL, 8, "plain-pack", []string{"community.plain"})
	bound, err = db.OfcmUserHasTeleportCapability(ctx, 8)
	if err != nil || bound {
		t.Fatalf("绑定不含 player.teleport 时不应命中: bound=%v err=%v", bound, err)
	}

	bound, err = db.OfcmUserHasTeleportCapability(ctx, 9)
	if err != nil || bound {
		t.Fatalf("无绑定玩家不应命中: bound=%v err=%v", bound, err)
	}
}
