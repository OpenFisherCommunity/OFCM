package ofcmgateway

import (
	"context"
	"path/filepath"
	"testing"
	"time"

	"rf4server/internal/ofcmcontent"
	"rf4server/internal/ofcmschema"
	"rf4server/internal/store"
)

func TestItemGUIDsByContainerTypeUsesVisibleInventory(t *testing.T) {
	ctx := context.Background()
	must := func(err error) {
		t.Helper()
		if err != nil {
			t.Fatal(err)
		}
	}
	db, err := store.Open(filepath.Join(t.TempDir(), "visible-type.db"))
	must(err)
	defer db.Close()
	must(db.Migrate())
	must(ofcmschema.Apply(ctx, db.SQL))
	const uid int64 = 88
	_, err = db.EnsureProfile(ctx, uid)
	must(err)
	p := NewPersistence(db)

	const hash = "visible-type-hash"
	must(db.SaveOfcmContentPack(ctx, store.OfcmContentPack{
		ContentHash: hash, APIVersion: ofcmcontent.APIVersion, ClientID: "test",
		ModsJSON: "[]", CapabilitiesJSON: "[]", ManifestJSON: "{}",
	}, []store.OfcmItemDef{{ItemID: "set.ticket", ContentHash: hash, Category: 3, AttrsJSON: "{}", ConfigType: "item"}}))
	ofcmItem := &store.Item{
		UID: uid, GUID: "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", NumericID: 16434, TypeID: 7777,
		ItemID: "set.ticket", Container: "backpack", Qty: 1, FieldsJSON: "[]", Origin: store.OfcmItemOrigin(hash),
	}
	must(db.InsertItem(ctx, ofcmItem))

	const epoch = 9
	must(p.saveLoginBinding(ctx, ofcmcontent.Binding{
		UserID: uid, APIVersion: ofcmcontent.APIVersion, ClientID: "test",
		ContentHash: hash, Accepted: true,
	}, 24*time.Hour, epoch, 1))
	must(p.bindLoginItems(ctx, uid, hash, []ofcmcontent.ItemBinding{{SystemID: ofcmItem.ItemID, NumericID: ofcmItem.NumericID}}, epoch))

	cctx := store.WithLoginCatalog(ctx, epoch)
	bothVisible := func(want int) {
		t.Helper()
		all, e := db.ItemGUIDsByContainers(cctx, uid, []string{"backpack"})
		must(e)
		typed, e := db.ItemGUIDsByContainerType(cctx, uid, "backpack", 7777)
		must(e)
		if len(all) != want || len(typed) != want {
			t.Fatalf("query mismatch: ItemGUIDsByContainers=%v ItemGUIDsByContainerType=%v want %d", all, typed, want)
		}
	}
	bothVisible(1)

	// 绑定过期后，按容器类型取 GUID 也应与完整列表一致隐藏 OFCM 物品。
	if _, err := db.SQL.ExecContext(ctx, `UPDATE gw_ofcm_binding SET expires_at=? WHERE userid=?`, float64(time.Now().Add(-time.Second).Unix()), uid); err != nil {
		t.Fatal(err)
	}
	bothVisible(0)

	// 原生无来源物品不受绑定过期影响。
	native := &store.Item{UID: uid, GUID: "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", NumericID: 100, TypeID: 7777, Container: "backpack", Qty: 1}
	must(db.InsertItem(ctx, native))
	typed, err := db.ItemGUIDsByContainerType(cctx, uid, "backpack", 7777)
	must(err)
	if len(typed) != 1 || typed[0] != native.GUID {
		t.Fatalf("native item hidden by container-type query: %v", typed)
	}
}
