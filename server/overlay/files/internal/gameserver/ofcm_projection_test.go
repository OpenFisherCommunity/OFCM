package gameserver

import (
	"math"
	"strings"
	"testing"

	"rf4server/internal/config"
	"rf4server/internal/logging"
	"rf4server/internal/ofcmschema"
	"rf4server/internal/store"
)

func bindTestExtension(t *testing.T, db *store.DB, hash string, def store.OfcmItemDef) {
	t.Helper()
	const uid int64 = 1000001
	ctx := t.Context()
	def.ContentHash = hash
	def.NumericID = 50123
	def.Kind = "item"
	def.AssetIDsJSON = "[]"
	if err := db.SaveOfcmContentPack(ctx, store.OfcmContentPack{ContentHash: hash, APIVersion: "ofcm.v1", ClientID: "test",
		ModsJSON: "[]", CapabilitiesJSON: "[]", ManifestJSON: "{}"}, []store.OfcmItemDef{def}); err != nil {
		t.Fatal(err)
	}
	activateGameserverOfcmBinding(t, db, uid, hash)
	if err := db.BindOfcmItemNumericIDs(ctx, uid, hash, []store.OfcmItemBinding{{SystemID: def.ItemID, NumericID: def.NumericID}}); err != nil {
		t.Fatal(err)
	}
}

func TestOfcmConsumableUsesNativeRulesAndKeepsIdentity(t *testing.T) {
	s := newDrinkUseTestServer(t)
	check := func(e error) {
		t.Helper()
		if e != nil {
			t.Fatal(e)
		}
	}
	ctx := t.Context()
	check(ofcmschema.Apply(ctx, s.DB.SQL))
	def := store.OfcmItemDef{ItemID: "demo.tea", DisplayName: "Tea", Category: 26,
		AttrsJSON: `{"ljnnpokapig":1,"ofcmUse":"consumable.v1"}`, ConfigJSON: `{"templateSystemId":"ab_tea_can"}`}
	bindTestExtension(t, s.DB, "tea-v1", def)
	setConditionForUse(t, s, store.PlayerCondition{Primary: 1, Secondary: 1, Comfort: 1})
	tea, err := s.CreateItem(ctx, 1000001, def.ItemID, "backpack", 2)
	check(err)
	if tea.Qty != 2 || tea.ItemID != def.ItemID {
		t.Fatal(tea)
	}
	check(s.DB.BindOfcmItemNumericIDs(ctx, 1000001, "tea-v1", []store.OfcmItemBinding{{SystemID: def.ItemID, NumericID: 50130}}))
	// Tea restores comfort. Full satiety alone must not block a useful drink.
	if _, handled := s.useAlcoholDrink(drinkUseTestCtx(t, s, 80, tea.GUID, 0)); handled {
		t.Fatal("tea with no available comfort gain should fall back to the inventory snapshot")
	}
	before, err := s.DB.GetItemByGUID(ctx, tea.GUID)
	check(err)
	if before.Qty != 2 {
		t.Fatal("tea consumed at maximum comfort")
	}
	setConditionForUse(t, s, store.PlayerCondition{Primary: 1, Secondary: 1, Comfort: 0.10})
	for i := 0; i < 2; i++ {
		body, handled := hItemUse(drinkUseTestCtx(t, s, 81, tea.GUID, 0))
		if !handled || len(body) == 0 {
			t.Fatal("missing action receipt")
		}
	}
	row, err := s.DB.EnsurePlayerCondition(ctx, 1000001)
	check(err)
	if math.Abs(row.Comfort-0.4) > 1e-8 || row.Primary != 1 || row.Secondary != 1 {
		t.Fatal(row)
	}
	saved, err := s.DB.GetItemByGUID(ctx, tea.GUID)
	check(err)
	if saved.ItemID != def.ItemID || saved.Qty != 1 {
		t.Fatal("incorrect stack", saved)
	}
	def.ConfigJSON = `{"templateSystemId":"big_coffee"}`
	bindTestExtension(t, s.DB, "tea-v2", def)
	drinkUseTestFailure(t, s, drinkUseTestCtx(t, s, 82, tea.GUID, 0))
	saved, err = s.DB.GetItemByGUID(ctx, tea.GUID)
	check(err)
	if saved.Qty != 1 {
		t.Fatal("changed behavior consumed old item")
	}
}

func TestOfcmBadInventoryCannotCharge(t *testing.T) {
	db := openStaticTestDB(t)
	check := func(e error) {
		t.Helper()
		if e != nil {
			t.Fatal(e)
		}
	}
	const uid = 1000001
	ctx := store.WithItemOwner(t.Context(), uid)
	check(ofcmschema.Apply(ctx, db.SQL))
	srv := NewServer(config.Game{}, logging.Discard(), nil)
	srv.SetDB(db)
	_, e := db.EnsureProfile(ctx, uid)
	check(e)
	_, e = db.SQL.Exec("update profile set silver=100 where uid=?", uid)
	check(e)
	for _, tc := range []struct {
		id      string
		cat     int64
		failure string
	}{
		{"hm_crank_130f_001_lq", 17, "ofcm_item_projection_failed"},
		{"demo.untyped", 999, "ofcm_unsupported_inventory_category"},
	} {
		attrs := "{}"
		if tc.cat == 17 {
			base, e := db.GetItemDefByItemID(ctx, tc.id)
			check(e)
			attrs = base.AttrsJSON
		}
		bindTestExtension(t, db, tc.id, store.OfcmItemDef{ItemID: "demo.new", DisplayName: "New", Category: tc.cat, AttrsJSON: attrs, ConfigJSON: "{}"})
		seedVisibleOfcmShop(t, db, uid, tc.id, "demo", tc.id, `{"items":[{"id":"demo.new","itemId":"demo.new","currency":"silver","silver":1}]}`)
		if _, err := srv.PurchaseOfcmShopItem(ctx, uid, "demo", tc.id, "demo.new", 1); err == nil || !strings.Contains(err.Error(), tc.failure) {
			t.Fatal("wrong rejection", err)
		}
	}
	var silver, count int
	check(db.SQL.QueryRow("SELECT silver,(SELECT count(*) FROM item WHERE item_id='demo.new') FROM profile WHERE uid=?", uid).Scan(&silver, &count))
	if silver != 100 || count != 0 {
		t.Fatal("charged or delivered", silver, count)
	}
}

func TestOfcmNamedMaterialRequiresExactRecipeAndOriginalRole(t *testing.T) {
	const uid int64 = 1000001
	ctx := t.Context()
	db := openStaticTestDB(t)
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	s := NewServer(config.Game{}, logging.Discard(), nil)
	s.SetDB(db)
	if _, err := db.EnsureProfile(ctx, uid); err != nil {
		t.Fatal(err)
	}
	def := store.OfcmItemDef{ItemID: "sample.stock", DisplayName: "Metal", Category: 42,
		ConfigJSON: `{"templateSystemId":"material_brass_plate"}`, AttrsJSON: `{"ljnnpokapig":2,"ofcmUse":"craft.part.v1"}`}
	bindTestExtension(t, db, "metal-first", def)
	bar, err := s.CreateItem(ctx, uid, def.ItemID, "backpack", 1)
	if err != nil {
		t.Fatal(err)
	}
	if err := db.BindOfcmItemNumericIDs(ctx, uid, "metal-first", []store.OfcmItemBinding{{SystemID: def.ItemID, NumericID: 50132}}); err != nil {
		t.Fatal(err)
	}
	const recipe = "craft_lure_sibfig_b_001"
	if craftOK(t, s, uid, "craft_lure_purecrank_50_001", nil, 1) || !craftOK(t, s, uid, recipe, nil, 1) {
		t.Fatal("material must only satisfy a matching recipe")
	}
	check := func() {
		t.Helper()
		left := mustItem(t, db, bar.GUID)
		if left.ItemID != bar.ItemID || left.Qty != 1 {
			t.Fatalf("unexpected material identity or count: %s x%d", left.ItemID, left.Qty)
		}
	}
	check()
	def.ConfigJSON = `{"templateSystemId":"material_najdak"}`
	bindTestExtension(t, db, "metal-edited", def)
	if craftOK(t, s, uid, recipe, nil, 1) {
		t.Fatal("edited recipe mapping consumed original material")
	}
	check()
}
