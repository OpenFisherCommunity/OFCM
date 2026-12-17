package store

import (
	"context"
	"database/sql"
	"testing"

	"rf4server/internal/ofcmschema"
)

func TestOfcmNativeShopItemsProjectContentShelf(t *testing.T) {
	db := openIntegrityTestDB(t)
	ctx := context.Background()
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	const (
		userID      int64 = 9001
		contentHash       = "example-shops"
		storeID           = "tool_store_demo"
	)
	if err := db.SaveOfcmContentPack(ctx, OfcmContentPack{
		ContentHash: contentHash, APIVersion: "ofcm.v1", ClientID: "test",
		ModsJSON: `[{"id":"community.example","version":"0.1.0"}]`, CapabilitiesJSON: `["content.shops"]`, ManifestJSON: `{}`,
	}, nil); err != nil {
		t.Fatal(err)
	}
	if err := db.SaveOfcmContentDefinitions(ctx, contentHash, []OfcmContentDefinition{{
		ContentID: "community.example.shop.tool_store_demo", ModID: "community.example", Kind: "shop",
		DisplayName: "Example Industrial Goods", PropertiesJSON: `{"nativeStoreId":"tool_store_demo"}`,
		DataJSON: `{"items":[{"itemId":"rod_a","silver":1000,"gold":10,"stock":5},{"id":"bait_b","price":75,"currency":"silver"}]}`,
	}}); err != nil {
		t.Fatal(err)
	}
	activateTestOfcmBindingWithMods(t, db.SQL, userID, contentHash, []string{"community.example"})

	items, err := db.ShopItems(WithItemOwner(ctx, userID), storeID)
	if err != nil {
		t.Fatal(err)
	}
	if len(items) != 2 {
		t.Fatalf("items=%+v", items)
	}
	if items[0].ItemID != "rod_a" || items[0].Silver != 1000 || items[0].Gold != 10 || items[0].Stock != 5 {
		t.Fatalf("rod=%+v", items[0])
	}
	if items[1].ItemID != "bait_b" || items[1].Silver != 75 || items[1].Stock != 9999 {
		t.Fatalf("bait=%+v", items[1])
	}
	price, err := db.ShopItemGet(WithItemOwner(ctx, userID), storeID, "rod_a")
	if err != nil || price.Silver != 1000 || price.Gold != 10 {
		t.Fatalf("price=%+v err=%v", price, err)
	}
}

func TestCommunityTackleIsAdditiveAndBound(t *testing.T) {
	db := openIntegrityTestDB(t)
	ctx := context.Background()
	check := func(err error) {
		t.Helper()
		if err != nil {
			t.Fatal(err)
		}
	}
	check(ofcmschema.Apply(ctx, db.SQL))
	const id = "angler.float"
	const shop = "fishing_store_01"
	check(db.SaveOfcmContentPack(ctx, OfcmContentPack{
		ContentHash: "catalog", APIVersion: "ofcm.v1", ClientID: "test", ModsJSON: `[{"id":"angler"}]`, CapabilitiesJSON: `["content.shops"]`, ManifestJSON: "{}",
	}, []OfcmItemDef{{ItemID: id, ContentHash: "catalog", DisplayName: "Bobber", Category: 28, Kind: "float", AttrsJSON: "{}", ConfigJSON: "{}", AssetIDsJSON: "[]"}}))
	check(db.SaveOfcmContentDefinitions(ctx, "catalog", []OfcmContentDefinition{{
		ContentID: "angler.bobber", ModID: "angler", Kind: "item", DisplayName: "Bobber", PropertiesJSON: `{"systemId":"angler.float"}`, DataJSON: "{}",
	}, {
		ContentID: "angler.shop", ModID: "angler", Kind: "shop", DisplayName: "Community", PropertiesJSON: `{"nativeAppend":"fishing"}`,
		DataJSON: `{"items":["ignore",{"id":"angler.float","itemId":"angler.float","currency":"gold","gold":5},{"id":"angler.float","itemId":"angler.float","currency":"silver","silver":3},{"id":"angler.float","itemId":"angler.float","currency":"silver","silver":9}]}`,
	}, {
		ContentID: "angler.closed", ModID: "angler", Kind: "shop", DisplayName: "Closed",
		PropertiesJSON: `{"nativeStoreId":"fishing_store_03"}`, DataJSON: `{"items":[]}`,
	}}))
	activateTestOfcmBindingWithMods(t, db.SQL, 9, "catalog", []string{"angler"})
	user := WithItemOwner(ctx, 9)
	base, err := db.ShopItems(user, shop)
	check(err)
	check(db.BindOfcmItemNumericIDs(ctx, 9, "catalog", []OfcmItemBinding{{SystemID: id, NumericID: 16434}}))
	items, err := db.ShopItems(user, shop)
	check(err)
	if len(items) != len(base)+1 || items[len(base)].ItemID != id {
		t.Fatalf("stock %d -> %d", len(base), len(items))
	}
	for n, p := range base {
		if *items[n] != *p {
			t.Fatalf("stock changed at %d", n)
		}
	}
	offer, err := db.ShopItemGet(user, shop, id)
	check(err)
	if offer == nil || offer.Silver != 3 {
		t.Fatal(offer)
	}
	hidden := func(c context.Context, name string) {
		t.Helper()
		p, err := db.ShopItemGet(c, name, id)
		if err != sql.ErrNoRows || p != nil {
			t.Fatalf("unexpected offer: %+v, err: %v", p, err)
		}
	}
	// An explicit but empty replacement takes precedence over append.
	closed, err := db.ShopItems(user, "fishing_store_03")
	check(err)
	if len(closed) != 0 {
		t.Fatal("appended into an empty replacement")
	}
	hidden(user, "fishing_store_03")
	hidden(ctx, shop)
	hidden(WithItemOwner(ctx, 10), shop)
	// Only the item registration determines ownership, not a matching prefix.
	_, err = db.SQL.Exec("UPDATE ofcm_content_definition SET mod_id='angler.other' WHERE content_id='angler.bobber'")
	check(err)
	hidden(user, shop)
	_, err = db.SQL.Exec("UPDATE ofcm_content_definition SET mod_id='angler' WHERE content_id='angler.bobber'")
	check(err)
	_, err = db.SQL.Exec("INSERT INTO ofcm_mod_install(mod_id,version,protocol,enabled,installed_at,updated_at) VALUES('angler','1.0','test',0,1,1)")
	check(err)
	hidden(user, shop)
	_, err = db.SQL.Exec("UPDATE ofcm_mod_install SET enabled=1 WHERE mod_id='angler'")
	check(err)
	hidden(user, "craft_lures_003")
	hidden(user, "belugastore_006")
	hidden(user, "ny_bazaarStore_001")
	hidden(user, "tool_store_01")
	for _, c := range []struct {
		props  string
		listed bool
	}{
		{`{"protocol":"community.ofcm.content-foundation.v1"}`, true},
		{`{"protocol":"community.ofcm.content-foundation.v1","nativeAppend":"off"}`, false},
		{`{}`, false},
	} {
		_, err = db.SQL.Exec("UPDATE ofcm_content_definition SET properties_json=? WHERE content_id='angler.shop'", c.props)
		check(err)
		if !c.listed {
			hidden(user, shop)
			continue
		}
		p, e := db.ShopItemGet(user, shop, id)
		check(e)
		if p == nil || p.Silver != 3 {
			t.Fatal("legacy shelf missing")
		}
	}
	_, err = db.SQL.Exec(`UPDATE ofcm_content_definition SET properties_json='{"nativeAppend":"fishing","nativeStoreIds":"fishing_store_02"}' WHERE content_id='angler.shop'`)
	check(err)
	hidden(user, shop)
	if p, e := db.ShopItemGet(user, "fishing_store_02", id); e != nil || p == nil || p.Silver != 3 {
		t.Fatal("targeted store", p, e)
	}
	_, err = db.SQL.Exec(`UPDATE ofcm_content_definition SET properties_json='{"nativeAppend":"fishing"}' WHERE content_id='angler.shop'`)
	check(err)
	_, err = db.SQL.Exec("update gw_ofcm_binding set expires_at=0 where userid=9")
	check(err)
	hidden(user, shop)
}

func TestAppendUsesItemNamespaceAndRejectsInvalidOffers(t *testing.T) {
	offers := appendShopOffers(nil, "example.alpha", `{"items":[
		{"id":"@float","itemId":"@float","currency":"silver","silver":9},
		{"id":"example.other.float","itemId":"example.other.float","currency":"silver","silver":1},
		{"id":"ofcm_0000000000000000_float","itemId":"ofcm_0000000000000000_float","currency":"silver","silver":1},
		{"id":"@Bad","itemId":"@Bad","currency":"silver","silver":1},
		{"id":"@rod","itemId":"@float","currency":"silver","silver":1},
		{"id":"@float","itemId":"@float","currency":"silver","silver":0},
		{"id":"@float","itemId":"@float","currency":"silver","silver":1,"stock":4294967296}
	]}`)
	if len(offers) != 1 || offers[0].ItemID != "ofcm_63321a3533541def_float" || offers[0].Silver != 9 {
		t.Fatalf("unexpected shelf: %+v", offers)
	}
}

func TestCommunityLocationRouting(t *testing.T) {
	cat, err := embeddedShopKindCatalog()
	if err != nil {
		t.Fatal(err)
	}
	cases := []struct {
		props   string
		count   int
		witness string
	}{
		{`{"nativeAppend":"fishing"}`, 18, "fishing_store_01"},
		{`{"nativeAppend":"fishing","nativeMapKeys":"level_005_volhov"}`, 2, "fishingstore_volhov_isle"},
		{`{"nativeAppend":"fishing","nativeMapKeys":"level_005_volhov","nativeStoreIds":"fishingstore_volhov_isle, fishing_store_01"}`, 1, "fishingstore_volhov_isle"},
		{`{"nativeAppend":"selected","nativeStoreIds":"belugastore_006, atm_01"}`, 1, "belugastore_006"},
		{`{"nativeAppend":"selected","nativeStoreIds":"food_store_01,tool_store_01,atm_01"}`, 2, "tool_store_01"},
		{`{"nativeAppend":"selected"}`, 0, ""},
		{`{"nativeAppend":"off"}`, 0, ""},
		{`{}`, 0, ""},
		{`{"nativeAppend":"fishing","nativeStoreId":"fishing_store_01"}`, 0, ""},
		{`{"nativeAppend":"fishing","nativeMapKeys":""}`, 0, ""},
	}
	for _, tc := range cases {
		got := map[string]bool{}
		for id, def := range cat.Stores {
			if matchesCommunityStore(tc.props, id, def) {
				got[id] = true
			}
		}
		if len(got) != tc.count || tc.witness != "" && !got[tc.witness] {
			t.Errorf("%s: %v", tc.props, got)
		}
	}
}

func TestCommunityCounterCategories(t *testing.T) {
	for _, pair := range []struct {
		kind     int
		category int64
		ok       bool
	}{
		{1, 26, true}, {1, 6, false}, {1, 55, false}, {6, 41, true}, {6, 42, true}, {6, 26, false}, {5, 26, false}, {0, 3, true}, {0, 26, false}, {0, 55, false}, {0, 256, false},
	} {
		if acceptsCommunityCategory(pair.kind, pair.category) != pair.ok {
			t.Fatal(pair)
		}
	}
}

func TestCommunityMapHasIndependentStore(t *testing.T) {
	db := openIntegrityTestDB(t)
	ctx := context.Background()
	must := func(err error) {
		t.Helper()
		if err != nil {
			t.Fatal(err)
		}
	}
	must(ofcmschema.Apply(ctx, db.SQL))
	must(db.SaveOfcmContentPack(ctx, OfcmContentPack{ContentHash: "lake", APIVersion: "ofcm.v1", ClientID: "test", ModsJSON: `[{"id":"isle"}]`, CapabilitiesJSON: "[]", ManifestJSON: "{}"}, nil))
	must(db.SaveOfcmContentDefinitions(ctx, "lake", []OfcmContentDefinition{{
		ContentID: "isle.shop", ModID: "isle", Kind: "shop", DisplayName: "Isle tackle", PropertiesJSON: `{"nativeStoreId":"isle.pier","mapKey":"isle.lake"}`,
		DataJSON: `{"items":[{"id":"isle.float","itemId":"isle.float","silver":4,"currency":"silver"}]}`,
	}}))
	activateTestOfcmBindingWithMods(t, db.SQL, 9, "lake", []string{"isle"})
	u := WithItemOwner(ctx, 9)
	stock, err := db.ShopItems(u, "isle.pier")
	must(err)
	if len(stock) != 1 || stock[0].ItemID != "isle.float" {
		t.Fatal("independent shelf", stock)
	}
	p, err := db.ShopItemGet(u, "isle.pier", "isle.float")
	must(err)
	if p.Silver != 4 {
		t.Fatal("branch price")
	}
	if leak, err := db.ShopItemGet(u, "fishing_store_01", "isle.float"); leak != nil || err != sql.ErrNoRows {
		t.Fatalf("branch leaked or query failed: %v %v", leak, err)
	}
}
