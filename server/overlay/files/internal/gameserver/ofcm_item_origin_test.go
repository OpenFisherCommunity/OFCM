package gameserver

import (
	"database/sql"
	"testing"

	"rf4server/internal/ofcmschema"
	"rf4server/internal/store"
)

// The old slot number is deliberately reassigned to another valid groundbait.
// The pending refill must select the original system ID, then copy the source
// revision and update the source, rod and projection in the same transaction.
func TestOfcmRefillAfterCatalogNumberReuse(t *testing.T) {
	s, db := newRigTestServer(t)
	ctx := t.Context()
	db.SQL.SetMaxOpenConns(1)
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	const uid int64 = 1000001
	const original, other = "test.feed", "test.other"
	bind := func(hash string, number, replacement int64) {
		t.Helper()
		if err := db.SaveOfcmContentPack(ctx, store.OfcmContentPack{
			ContentHash: hash, APIVersion: "ofcm.v1", ClientID: "test",
			ModsJSON: "[]", CapabilitiesJSON: "[]", ManifestJSON: "{}",
		}, []store.OfcmItemDef{
			{ItemID: original, Category: catGroundbaitMix, AttrsJSON: `{"ljnnpokapig":1}`},
			{ItemID: other, Category: catGroundbaitMix, AttrsJSON: `{"ljnnpokapig":1}`},
		}); err != nil {
			t.Fatal(err)
		}
		activateGameserverOfcmBinding(t, db, uid, hash)
		if err := db.BindOfcmItemNumericIDs(ctx, uid, hash, []store.OfcmItemBinding{
			{SystemID: original, NumericID: number}, {SystemID: other, NumericID: replacement},
		}); err != nil {
			t.Fatal(err)
		}
	}
	rod := baitTestRod(t, s)
	baitTestMount(t, s, rod, "feeder_30037", 1, 200)
	mountHookForBaitTest(t, s, rod, 0)
	bind("one", 51001, 51002)
	first := splitTestItem(t, s, original, 1)
	res := s.rigSetComponent(ctx, uid, rod, 0, first.GUID, 0, rigSetOpts{ParentType: familyRod, SplitStack: true})
	if res.Err != nil || res.Rejected || res.MountedGUID == "" {
		t.Fatalf("mount: %+v", res)
	}
	if _, err := s.consumeBaitEvent(ctx, uid, rod, "cast", []string{res.MountedGUID}, true); err != nil {
		t.Fatal(err)
	}
	bind("two", 51002, 51001)
	wrong := splitTestItem(t, s, other, 3)
	source := splitTestItem(t, s, original, 3)
	before := splitState(t, db)
	splitExec(t, db, `CREATE TRIGGER reject_origin BEFORE INSERT ON ofcm_item_origin BEGIN SELECT RAISE(IGNORE); END`)
	if _, err := s.reloadSlotBait(ctx, uid, rod); err == nil || splitState(t, db) != before {
		t.Fatalf("origin failure did not roll back refill: %v", err)
	}
	splitExec(t, db, "DROP TRIGGER reject_origin")
	change, err := s.reloadSlotBait(ctx, uid, rod)
	if err != nil || !containsGUID(change.Updated, source.GUID) {
		t.Fatalf("refill: %+v, %v", change, err)
	}
	if got := mustItem(t, db, wrong.GUID); got.Qty != 3 {
		t.Fatalf("took the recycled number: %+v", got)
	}
	if got := mustItem(t, db, source.GUID); got.Qty != 2 {
		t.Fatalf("wrong source quantity: %+v", got)
	}
	var guid, hash string
	if err := db.SQL.QueryRowContext(ctx, `SELECT i.guid, o.content_hash FROM item i
		JOIN ofcm_item_origin o ON o.guid=i.guid WHERE i.rig_guid=? AND i.item_id=?`, rod, original).Scan(&guid, &hash); err != nil || hash != "two" {
		t.Fatalf("child origin: %s, %v", hash, err)
	}
	released, err := s.detachRig(ctx, uid, rod, rigDetachRequest{slot: catGroundbaitMix, guid: guid})
	if err != nil || len(released) != 1 {
		t.Fatalf("detach: %+v, %v", released, err)
	}
	if got := mustItem(t, db, source.GUID); got.Qty != 3 {
		t.Fatalf("quantity after refund: %+v", got)
	}
	if _, err := db.GetItemByGUID(ctx, guid); err != sql.ErrNoRows {
		t.Fatalf("child remained after refund: %v", err)
	}
}

func TestOfcmRejectedOriginRollsBackPaymentAndReceipt(t *testing.T) {
	s, db := newRigTestServer(t)
	ctx := t.Context()
	const uid int64 = 1000001
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	if _, err := db.EnsureProfile(ctx, uid); err != nil {
		t.Fatal(err)
	}
	bindTestExtension(t, db, "shop-pack", store.OfcmItemDef{ItemID: "example.bait", Category: catBait, AttrsJSON: "{}"})
	seedVisibleOfcmShop(t, db, uid, "shop-pack", "example", "example.shop", `{"items":[{"id":"bait","itemId":"example.bait","silver":7}]}`)
	splitExec(t, db, "UPDATE profile SET silver=100 WHERE uid=?", uid)
	splitExec(t, db, `CREATE TRIGGER reject_origin BEFORE INSERT ON ofcm_item_origin BEGIN SELECT RAISE(IGNORE); END`)
	buy := func() (OfcmShopPurchaseResult, error) {
		return s.PurchaseOfcmShopItemOnce(ctx, uid, "req-1", "example", "example.shop", "bait", 1)
	}
	check := func(balance, count int) {
		t.Helper()
		var silver, items, payments, receipts, origins int
		err := db.SQL.QueryRowContext(ctx, `SELECT silver,
			(SELECT count(*) FROM item WHERE uid=profile.uid AND item_id='example.bait'),
			(SELECT count(*) FROM txn WHERE uid=profile.uid AND kind='ofcm_shop_buy'),
			(SELECT count(*) FROM ofcm_shop_receipt WHERE userid=profile.uid),
			(SELECT count(*) FROM ofcm_item_origin WHERE item_id='example.bait')
			FROM profile WHERE uid=?`, uid).Scan(&silver, &items, &payments, &receipts, &origins)
		if err != nil || silver != balance || items != count || payments != count || receipts != count || origins != count {
			t.Fatalf("silver=%d items=%d payments=%d receipts=%d origins=%d err=%v", silver, items, payments, receipts, origins, err)
		}
	}
	if _, err := buy(); err == nil {
		t.Fatal("origin write was skipped")
	}
	check(100, 0)
	splitExec(t, db, "DROP TRIGGER reject_origin")
	first, err := buy()
	if err != nil || first.ItemGUID == "" {
		t.Fatalf("retry: %+v, %v", first, err)
	}
	if replay, err := buy(); err != nil || replay.ItemGUID != first.ItemGUID {
		t.Fatalf("replay: %+v, %v", replay, err)
	}
	check(93, 1)
}
