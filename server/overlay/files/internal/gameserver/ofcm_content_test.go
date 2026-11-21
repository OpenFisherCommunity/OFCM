package gameserver

import (
	"context"
	"testing"
	"time"

	"rf4server/internal/config"
	"rf4server/internal/logging"
	"rf4server/internal/ofcmschema"
	"rf4server/internal/store"
)

func TestCreateOfcmItemFromServerContentPack(t *testing.T) {
	db := openItemTestDB(t)
	ctx := context.Background()
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	item := store.OfcmItemDef{
		ItemID: "ofcm_test_float", NumericID: 1_234_567_892, ContentHash: "ofcm-create",
		DisplayName: "OFCM Test Float", Category: 28, Kind: "float", Brand: "ofcm",
		ConfigType: "jjpfbijlcgl",
		AttrsJSON:  `{"hgaijieklek":20992,"hkgndoipdlc":1093664768,"ggjgkaebbid":1123024896}`,
		ConfigJSON: `{}`, AssetIDsJSON: `[]`,
	}
	if err := db.SaveOfcmContentPack(ctx, store.OfcmContentPack{
		ContentHash: "ofcm-create", APIVersion: "ofcm.v1", ClientID: "test",
		ModsJSON: `[]`, CapabilitiesJSON: `["content.items"]`, ManifestJSON: `{}`,
	}, []store.OfcmItemDef{item}); err != nil {
		t.Fatal(err)
	}
	activateGameserverOfcmBinding(t, db, 1000001, "ofcm-create")
	if err := db.BindOfcmItemNumericIDs(ctx, 1000001, "ofcm-create", []store.OfcmItemBinding{{
		SystemID: item.ItemID, NumericID: item.NumericID,
	}}); err != nil {
		t.Fatal(err)
	}
	srv := NewServer(config.Game{}, logging.Discard(), nil)
	srv.SetDB(db)
	created, err := srv.CreateItem(ctx, 1000001, item.ItemID, "backpack", 1)
	if err != nil {
		t.Fatal(err)
	}
	if created.NumericID != item.NumericID || created.WireClass != "gjdmdcpoifh" || created.TypeID != 101 {
		t.Fatalf("created=%+v", created)
	}
	tree, err := srv.ItemToTree(ctx, created)
	if err != nil {
		t.Fatal(err)
	}
	if tree == nil || tree.Class != "gjdmdcpoifh" {
		t.Fatalf("tree=%+v", tree)
	}
}

func activateGameserverOfcmBinding(t *testing.T, db *store.DB, userID int64, contentHash string) {
	t.Helper()
	now := float64(time.Now().Unix())
	_, err := db.SQL.Exec(`INSERT INTO gw_ofcm_binding(
		userid,api_version,client_id,content_hash,mods_json,capabilities_json,accepted,reason,updated_at,expires_at)
		VALUES(?,?,?,?,?,?,?,?,?,?)
		ON CONFLICT(userid) DO UPDATE SET content_hash=excluded.content_hash,accepted=1,
		  updated_at=excluded.updated_at,expires_at=excluded.expires_at`,
		userID, "ofcm.v1", "test", contentHash, "[]", "[]", 1, "", now, now+3600)
	if err != nil {
		t.Fatal(err)
	}
}

func TestCreateOfcmItemsWithSameNumericIDIsolatedByOwner(t *testing.T) {
	db := openItemTestDB(t)
	ctx := context.Background()
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	makePack := func(hash, itemID string) {
		if err := db.SaveOfcmContentPack(ctx, store.OfcmContentPack{
			ContentHash: hash, APIVersion: "ofcm.v1", ClientID: "test",
			ModsJSON: `[]`, CapabilitiesJSON: `[]`, ManifestJSON: `{}`,
		}, []store.OfcmItemDef{{
			ItemID: itemID, NumericID: 16435, ContentHash: hash,
			DisplayName: itemID, Category: 28, Kind: "float",
			AttrsJSON: `{"hgaijieklek":20992,"hkgndoipdlc":1093664768,"ggjgkaebbid":1123024896}`,
		}}); err != nil {
			t.Fatal(err)
		}
		activateGameserverOfcmBinding(t, db, map[string]int64{"pack-a": 2001, "pack-b": 2002}[hash], hash)
		if err := db.BindOfcmItemNumericIDs(ctx, map[string]int64{"pack-a": 2001, "pack-b": 2002}[hash], hash,
			[]store.OfcmItemBinding{{SystemID: itemID, NumericID: 16435}}); err != nil {
			t.Fatal(err)
		}
	}
	makePack("pack-a", "ofcm_float_a")
	makePack("pack-b", "ofcm_float_b")
	srv := NewServer(config.Game{}, logging.Discard(), nil)
	srv.SetDB(db)
	a, err := srv.CreateItem(ctx, 2001, "ofcm_float_a", "backpack", 1)
	if err != nil {
		t.Fatal(err)
	}
	b, err := srv.CreateItem(ctx, 2002, "ofcm_float_b", "backpack", 1)
	if err != nil {
		t.Fatal(err)
	}
	if a.NumericID != b.NumericID || a.ItemID == b.ItemID {
		t.Fatalf("unexpected created rows a=%+v b=%+v", a, b)
	}
	if _, err := srv.CreateItem(ctx, 2999, "ofcm_float_a", "backpack", 1); err == nil {
		t.Fatal("unbound player must not create OFCM item")
	}
}

func TestGrantOfcmItemUsesOwnerContext(t *testing.T) {
	db := openItemTestDB(t)
	ctx := context.Background()
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	item := store.OfcmItemDef{
		ItemID: "ofcm_grant_float", NumericID: 16436, ContentHash: "ofcm-grant",
		DisplayName: "OFCM Grant Float", Category: 28, Kind: "float",
		AttrsJSON: `{"hgaijieklek":20992,"hkgndoipdlc":1093664768,"ggjgkaebbid":1123024896}`,
	}
	if err := db.SaveOfcmContentPack(ctx, store.OfcmContentPack{
		ContentHash: "ofcm-grant", APIVersion: "ofcm.v1", ClientID: "test",
		ModsJSON: `[]`, CapabilitiesJSON: `[]`, ManifestJSON: `{}`,
	}, []store.OfcmItemDef{item}); err != nil {
		t.Fatal(err)
	}
	activateGameserverOfcmBinding(t, db, 3001, "ofcm-grant")
	if err := db.BindOfcmItemNumericIDs(ctx, 3001, "ofcm-grant", []store.OfcmItemBinding{{
		SystemID: item.ItemID, NumericID: item.NumericID,
	}}); err != nil {
		t.Fatal(err)
	}
	srv := NewServer(config.Game{}, logging.Discard(), nil)
	srv.SetDB(db)
	rows, err := srv.grantItemUnits(ctx, 3001, item.ItemID, "backpack", 1)
	if err != nil || len(rows) != 1 || rows[0].ItemID != item.ItemID {
		t.Fatalf("rows=%+v err=%v", rows, err)
	}
	var origins int
	if err := db.SQL.QueryRow(`SELECT COUNT(*) FROM ofcm_item_origin WHERE guid=?`, rows[0].GUID).Scan(&origins); err != nil || origins != 1 {
		t.Fatalf("origins=%d err=%v", origins, err)
	}
}
