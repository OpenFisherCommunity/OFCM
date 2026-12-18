package ofcmgateway

import (
	"database/sql"
	"errors"
	"path/filepath"
	"testing"
	"time"

	"rf4server/internal/ofcmcontent"
	"rf4server/internal/ofcmschema"
	"rf4server/internal/store"
)

func TestLoginCatalogScopesOldInventory(t *testing.T) {
	must := func(err error) {
		t.Helper()
		if err != nil {
			t.Fatal(err)
		}
	}
	db, err := store.Open(filepath.Join(t.TempDir(), "catalog.db"))
	must(err)
	defer db.Close()
	ctx := t.Context()
	must(db.Migrate())
	must(ofcmschema.Apply(ctx, db.SQL))
	const uid int64 = 7
	_, err = db.EnsureProfile(ctx, uid)
	must(err)
	p := NewPersistence(db)
	bind := func(epoch int64, hash string, n int) error {
		return p.saveLoginBinding(ctx, ofcmcontent.Binding{UserID: uid, APIVersion: "ofcm.v1", ClientID: "test", ContentHash: hash, Accepted: true}, time.Hour, epoch, n)
	}
	save := func(hash string, ids ...string) {
		var defs []store.OfcmItemDef
		for _, id := range ids {
			defs = append(defs, store.OfcmItemDef{ItemID: id, ContentHash: hash, Category: 3, AttrsJSON: "{}", ConfigType: "rod"})
		}
		must(db.SaveOfcmContentPack(ctx, store.OfcmContentPack{ContentHash: hash, APIVersion: "ofcm.v1", ClientID: "test", ModsJSON: "[]", CapabilitiesJSON: "[]", ManifestJSON: "{}"}, defs))
	}
	save("a", "set.rod", "set.alt")
	save("b", "other.rod")
	row := &store.Item{UID: uid, GUID: "0123456789abcdef0123456789abcdef", NumericID: 16434, ItemID: "set.rod", Container: "backpack", Qty: 1, FieldsJSON: "[]", Origin: store.OfcmItemOrigin("a")}
	check := func(epoch int64, pending, visible bool) {
		t.Helper()
		c := store.WithLoginCatalog(ctx, epoch)
		waiting, e := db.LoginCatalogPending(c, uid)
		must(e)
		if waiting != pending {
			t.Fatalf("pending=%v want %v", waiting, pending)
		}
		list, e := db.ItemGUIDsByContainers(c, uid, []string{"backpack"})
		must(e)
		n, e := db.CountItemsByContainers(c, uid, []string{"backpack"})
		must(e)
		items, guids, e := db.ListSnapshotItems(c, uid, []string{"backpack", "rig"})
		must(e)
		details, e := db.ItemsByGUIDs(c, uid, []string{row.GUID})
		must(e)
		if len(items) != len(list) || len(guids) != len(list) || len(details) != len(list) ||
			(visible && (len(list) != 1 || guids[0] != row.GUID || items[0].GUID != row.GUID || details[row.GUID] == nil)) {
			t.Fatalf("snapshot visibility: epoch=%d list=%v guids=%v rows=%d details=%d", epoch, list, guids, len(items), len(details))
		}
		e = db.CheckLoginItem(c, row)
		if n != int64(len(list)) || visible != (n == 1) || visible != (e == nil) || (!visible && !errors.Is(e, sql.ErrNoRows)) {
			t.Fatalf("visibility: %d count=%d list=%v err=%v", epoch, n, list, e)
		}
	}
	waiting, e := db.LoginCatalogPending(store.WithLoginCatalog(ctx, 10), uid)
	must(e)
	if waiting {
		t.Fatal("native inventory blocked")
	}
	must(db.InsertItem(ctx, row))
	ids := []ofcmcontent.ItemBinding{{SystemID: row.ItemID, NumericID: 16434}, {SystemID: "set.alt", NumericID: 16435}}
	must(bind(10, "a", 2))
	must(p.bindLoginItems(ctx, uid, "a", ids, 10))
	check(10, false, true)
	check(11, true, false)
	must(bind(11, "a", 2))
	if p.bindLoginItems(ctx, uid, "a", ids[:1], 11) == nil || p.bindLoginItems(ctx, uid, "a", ids, 10) == nil || bind(10, "a", 2) == nil {
		t.Fatal("partial or stale catalog accepted")
	}
	check(11, true, false)
	ids[0].NumericID, ids[1].NumericID = 16435, 16434
	must(p.bindLoginItems(ctx, uid, "a", ids, 11))
	check(11, false, true)
	check(10, false, false)
	must(bind(12, "b", 1))
	must(p.bindLoginItems(ctx, uid, "b", []ofcmcontent.ItemBinding{{SystemID: "other.rod", NumericID: 16434}}, 12))
	check(12, false, false)
	old, e := db.GetItemByGUID(ctx, row.GUID)
	must(e)
	if old.NumericID != 16434 || old.ItemID != row.ItemID {
		t.Fatal("hidden inventory changed")
	}
}
