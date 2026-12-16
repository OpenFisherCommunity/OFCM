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

func TestOfcmInventoryTreeFollowsPlayerBindings(t *testing.T) {
	db := openItemTestDB(t)
	ctx := context.Background()
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	const uid int64 = 1000001
	const hash = "test-pack"
	if err := db.SaveOfcmContentPack(ctx, store.OfcmContentPack{
		ContentHash: hash, APIVersion: "ofcm.v1", ClientID: "test",
		ModsJSON: "[]", CapabilitiesJSON: "[]", ManifestJSON: "{}",
	}, []store.OfcmItemDef{
		{ItemID: "example.lure", Category: catLure, DisplayName: "Lure", AttrsJSON: `{"gpoaffnjbdo":[{"nhjofmmmngl":"example.hook"}]}`},
		{ItemID: "example.float", Category: catFloat, DisplayName: "Float", AttrsJSON: "{}"},
		{ItemID: "example.hook", Category: catHook, DisplayName: "Hook", AttrsJSON: "{}"},
	}); err != nil {
		t.Fatal(err)
	}
	bind := func(t *testing.T, player, lure, floater int64) {
		t.Helper()
		activateGameserverOfcmBinding(t, db, player, hash)
		if err := db.BindOfcmItemNumericIDs(ctx, player, hash, []store.OfcmItemBinding{
			{SystemID: "example.lure", NumericID: lure},
			{SystemID: "example.float", NumericID: floater},
			{SystemID: "example.hook", NumericID: 16438},
		}); err != nil {
			t.Fatal(err)
		}
	}
	srv := NewServer(config.Game{}, logging.Discard(), nil)
	srv.SetDB(db)
	for _, tc := range []struct {
		name              string
		original, current int64
	}{{"example.float", 16435, 16434}, {"example.lure", 16434, 16435}} {
		t.Run(tc.name, func(t *testing.T) {
			bind(t, uid, 16434, 16435)
			created, err := srv.CreateItem(ctx, uid, tc.name, "backpack", 1)
			if err != nil {
				t.Fatal(err)
			}
			before, err := db.GetItemByGUID(ctx, created.GUID)
			if err != nil {
				t.Fatal(err)
			}
			checkID := func(want int64) {
				t.Helper()
				tree, err := srv.ItemToTree(ctx, before)
				if err != nil {
					t.Fatal(err)
				}
				if tc.name == "example.lure" {
					slot := lureHookFieldIndex(tree.Class)
					if slot < 0 || slot >= tree.FieldCount() || tree.Fields[slot].Val == nil || len(tree.Fields[slot].Val.Items) != 1 || lureHookItemGUID(tree.Fields[slot].Val.Items, 0) == "" {
						t.Fatal("missing factory hook")
					}
				}
				i := fieldIdxByCS(tree.Class, csNumericID)
				if i < 0 || i >= tree.FieldCount() || int64(u64Of(tree.Fields[i].Num)) != want {
					t.Fatalf("expected current item ID %d", want)
				}
			}
			bind(t, uid+1, 16436, 16437)
			checkID(tc.original)
			bind(t, uid, 16435, 16434)
			checkID(tc.current)
			bind(t, uid, 16434, 16435)
			checkID(tc.original)
			after, err := db.GetItemByGUID(ctx, created.GUID)
			if err != nil {
				t.Fatal(err)
			}
			if before.NumericID != tc.original || after.NumericID != tc.original || before.FieldsJSON != created.FieldsJSON || after.FieldsJSON != created.FieldsJSON {
				t.Fatal("projecting the item changed its stored identity")
			}
		})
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
