package gameserver

import (
	"context"
	"testing"

	"rf4server/internal/ofcmschema"
	"rf4server/internal/store"
)

func TestOfcmRigUsesStoredDefinitionsAfterRebinding(t *testing.T) {
	srv, db := newRigTestServer(t)
	const uid int64 = 1000001
	ctx := store.WithItemOwner(context.Background(), uid)
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	bind := func(hash string, rod, bait int64) {
		t.Helper()
		if err := db.SaveOfcmContentPack(ctx, store.OfcmContentPack{
			ContentHash: hash, APIVersion: "ofcm.v1", ClientID: "test",
			ModsJSON: "[]", CapabilitiesJSON: "[]", ManifestJSON: "{}",
		}, []store.OfcmItemDef{
			{ItemID: "example.rod", Category: gearCatRod, AttrsJSON: `{"fopbhlmkcpe":10}`},
			{ItemID: "example.bait", Category: catBait, AttrsJSON: `{}`},
		}); err != nil {
			t.Fatal(err)
		}
		activateGameserverOfcmBinding(t, db, uid, hash)
		if err := db.BindOfcmItemNumericIDs(ctx, uid, hash, []store.OfcmItemBinding{
			{SystemID: "example.rod", NumericID: rod},
			{SystemID: "example.bait", NumericID: bait},
		}); err != nil {
			t.Fatal(err)
		}
	}
	bind("first", 16434, 16435)
	rod, err := srv.CreateItem(ctx, uid, "example.rod", "backpack", 1)
	if err != nil {
		t.Fatal(err)
	}
	bait, err := srv.CreateItem(ctx, uid, "example.bait", "backpack", 3)
	if err != nil {
		t.Fatal(err)
	}
	bind("second", 16435, 16434)
	if cat, ok := srv.itemCategoryOf(ctx, rod); !ok || cat != gearCatRod || countableCategories[cat] {
		t.Errorf("rod classified as %d (found=%t)", cat, ok)
	}
	if !srv.rigSetType(ctx, uid, rod.GUID, 12) || srv.rigSetType(ctx, uid, rod.GUID, 50) {
		t.Error("feeder should accept its bottom rig and reject a marine rig")
	}
	if srv.rigSetType(ctx, uid+1, rod.GUID, 12) {
		t.Error("another player changed the rod")
	}
	checkChild := func(res *rigSetResult) {
		t.Helper()
		if res.Err != nil || res.Rejected || len(res.RemovedGUIDs) != 0 {
			t.Fatalf("split failed or removed the source early: %+v", res)
		}
		guid := res.MountedGUID
		if guid == "" || guid == bait.GUID {
			t.Fatal("expected a separate bait instance")
		}
		child, err := db.GetItemByGUID(ctx, guid)
		if err != nil {
			t.Fatal(err)
		}
		def, err := db.GetItemDefForItem(ctx, child)
		if err != nil || def == nil || def.OfcmHash() != "first" || def.NumericID != 16434 || child.Qty != 1 {
			t.Fatalf("split child: qty=%d def=%+v err=%v", child.Qty, def, err)
		}
	}
	checkChild(srv.rigSetComponent(ctx, uid, rod.GUID, 0, bait.GUID, 0,
		rigSetOpts{ParentType: familyRod, SplitStack: true}))
	hand, err := srv.CreateItem(ctx, uid, "wh_pc_gb", "backpack", 1)
	if err != nil {
		t.Fatal(err)
	}
	checkChild(srv.rigSetComponent(ctx, uid, hand.GUID, 0, bait.GUID, 0,
		rigSetOpts{ParentType: familyHanditem, HanditemFullStack: true}))
	remaining, err := db.GetItemByGUID(ctx, bait.GUID)
	if err != nil || remaining.Qty != 1 {
		t.Fatalf("remaining=%+v err=%v", remaining, err)
	}
}
