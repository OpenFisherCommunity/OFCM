package gameserver

import (
	"context"
	"encoding/json"
	"strings"
	"testing"

	"rf4server/internal/ofcmschema"
	"rf4server/internal/store"
)

func TestWaterServiceOwnershipAndScope(t *testing.T) {
	const office = "sample.port.office"
	const page = "sample.port.chart"
	const guide = "sample.port.guide"
	var desk, stall, market waterCounter
	desk.Kind, desk.Interaction, desk.Properties.ShopID = "shop", "administration", office
	stall.Kind, stall.Interaction, stall.Properties.ShopID = "shop", "fishing", "sample.port.tackle"
	market.Kind, market.Interaction, market.Properties.MarketID = "market", "fishmarket", "sample.port.market"
	plan := &waterServices{Version: 1, PaperItemID: page, MarketPercent: 105}
	if err := plan.bind([]waterCounter{desk, stall, market}); err != nil {
		t.Fatal(err)
	}
	v := ofcmVisit{ID: "sample.port.bay", Mod: "sample.port", Hash: "v1", Water: &islandWater{Services: plan}}
	shop := store.OfcmShopDefinition{ModID: v.Mod, ContentHash: v.Hash, ShopID: office, NativeStoreID: office, WaterMapID: v.ID}
	if !v.acceptsShop(shop, office) || v.acceptsShop(shop, "admin_01") || (ofcmVisit{}).acceptsShop(shop, office) {
		t.Fatal("shop bound to the wrong visit")
	}
	for _, change := range []func(*store.OfcmShopDefinition){
		func(s *store.OfcmShopDefinition) { s.ModID += ".sibling" },
		func(s *store.OfcmShopDefinition) { s.ContentHash = "v2" },
		func(s *store.OfcmShopDefinition) { s.WaterMapID = "sample.port.other" },
		func(s *store.OfcmShopDefinition) { s.ShopID = "sample.port.unlisted" },
	} {
		other := shop
		change(&other)
		if v.acceptsShop(other, other.ShopID) {
			t.Fatal("foreign counter", other)
		}
	}
	if v.acceptsShop(store.OfcmShopDefinition{}, "fishing_store_01") || !(ofcmVisit{}).acceptsShop(store.OfcmShopDefinition{}, "fishing_store_01") {
		t.Fatal("stock shelf escaped its scope")
	}
	db := openItemTestDB(t)
	ctx := context.Background()
	tx, err := db.SQL.BeginTx(ctx, nil)
	if err != nil {
		t.Fatal(err)
	}
	defer tx.Rollback()
	if _, err = tx.ExecContext(ctx, "INSERT INTO item(guid,uid,item_id,qty) VALUES('a',1,?,1),('b',2,?,0),('c',2,?,1)", page, page, guide); err != nil {
		t.Fatal(err)
	}
	if id, err := plan.ownedPaper(ctx, tx, 1, office); err != nil || id != page {
		t.Fatalf("missing entitlement: %s %v", id, err)
	}
	if id, err := plan.ownedPaper(ctx, tx, 2, office); err != nil || id != "" {
		t.Fatal("other account blocked", id, err)
	}
	if err := plan.checkPurchase(ctx, tx, 2, office, page, 1); err != nil {
		t.Fatal(err)
	}
	if err := plan.checkPurchase(ctx, tx, 1, office, guide, 1); err != nil {
		t.Fatal("other goods blocked", err)
	}
	for _, x := range []struct {
		uid  int64
		shop string
		qty  int64
	}{{1, office, 1}, {2, office, 2}, {2, stall.Properties.ShopID, 1}} {
		if err := plan.checkPurchase(ctx, tx, x.uid, x.shop, page, x.qty); err == nil {
			t.Fatal("invalid purchase", x)
		}
	}
}

func TestWaterServicesRejectAmbiguousLandmarks(t *testing.T) {
	var desk, alias, market waterCounter
	desk.Kind, desk.Interaction, desk.Properties.ShopID = "shop", "administration", "sample.wharf.desk"
	alias = desk
	alias.Properties.ShopID = "sample.wharf.another"
	market.Kind, market.Interaction, market.Properties.MarketID = "market", "fishmarket", "sample.wharf.buyer"
	for _, test := range []struct {
		paper  string
		points []waterCounter
	}{
		{"", []waterCounter{desk}}, {"@paper", nil}, {"@paper", []waterCounter{desk, desk}},
		{"@paper", []waterCounter{desk, alias}}, {"", []waterCounter{market, market}},
		{"", []waterCounter{{Kind: "shop", Interaction: "fishing"}}},
	} {
		plan := &waterServices{Version: 1, MarketPercent: 100, PaperItemID: test.paper}
		if plan.bind(test.points) == nil {
			t.Fatal("accepted ambiguous landmarks", test)
		}
	}
}

func TestWaterBoatStationSharesPiersAndKeepsOfficeReceipts(t *testing.T) {
	const office, station, boat, moto = "wharf.desk", "wharf.tickets", "wharf.boat", "wharf.moto"
	desk := waterCounter{ID: "Office", Kind: "shop", Interaction: "administration"}
	desk.Properties.ShopID = office
	east := waterCounter{ID: "PierEast", Kind: "shop", Interaction: "boatstation"}
	east.Properties.ShopID = station
	west := east
	west.ID = "PierWest"
	p := &waterServices{Version: 1, MarketPercent: 100, PaperItemID: "wharf.paper", TicketItemIDs: map[string]string{"skiff": boat, "atv": moto}}
	if err := p.bind([]waterCounter{east, desk, west}); err != nil || p.ticketShop() != station || p.office != office || len(p.shops) != 2 {
		t.Fatalf("shared station: %+v %v", p, err)
	}
	for _, id := range []string{boat, moto} {
		if p.checkPurchase(t.Context(), nil, 1, station, id, 1) != nil || p.checkPurchase(t.Context(), nil, 1, office, id, 1) == nil || p.checkPurchase(t.Context(), nil, 1, station, id, 2) == nil {
			t.Fatal("station purchase policy", id)
		}
	}
	if p.checkPurchase(t.Context(), nil, 1, station, p.PaperItemID, 1) == nil {
		t.Fatal("paper sold at station")
	}
	foreign, alias, unnamed := west, west, west
	foreign.Properties.ShopID = "wharf.another"
	alias.Properties.ShopID = office
	unnamed.ID = ""
	for _, bad := range []waterCounter{east, foreign, alias, unnamed} {
		if p.bind([]waterCounter{desk, east, bad}) == nil {
			t.Fatal("ambiguous station", bad)
		}
	}
	if err := p.bind([]waterCounter{desk}); err != nil || p.ticketShop() != office || p.checkPurchase(t.Context(), nil, 1, office, boat, 1) != nil {
		t.Fatal("legacy office ticketing", err)
	}
	p.TicketItemIDs = nil
	if p.bind([]waterCounter{desk, east}) == nil {
		t.Fatal("station without declared passes")
	}
}

func TestWaterTicketPolicyPresence(t *testing.T) {
	const fleet = `"transport":{"version":1,"vehicles":[{"kind":"skiff","node":"boat","name":"Boat"}]},`
	const plan = `"services":{"version":1,"marketPercent":100,"paperItemId":""},`
	const pier = `"pointsOfInterest":[{"id":"Pier","kind":"shop","interaction":"boatstation","properties":{"shopId":"sample.pier"}}],`
	free := strings.Replace(waterTestMap, `"waterRuntime":{`, `"waterRuntime":{`+fleet, 1)
	withServices := strings.Replace(free, fleet, fleet+plan, 1)
	for _, data := range []string{free, withServices} {
		if _, err := readIslandWater(data); err != nil {
			t.Fatal("free vehicle rejected", err)
		}
	}
	for name, data := range map[string]string{
		"null policy":           strings.Replace(withServices, `"marketPercent"`, `"ticketItemIds":null,"marketPercent"`, 1),
		"empty policy":          strings.Replace(withServices, `"marketPercent"`, `"ticketItemIds":{},"marketPercent"`, 1),
		"pier without services": strings.Replace(free, `"spawn":`, pier+`"spawn":`, 1),
		"pier without tickets":  strings.Replace(withServices, `"spawn":`, pier+`"spawn":`, 1),
	} {
		if _, err := readIslandWater(data); err == nil {
			t.Errorf("accepted %s", name)
		}
	}
}

func TestWaterLegacyOfficeIsOnlyTicketSeller(t *testing.T) {
	const uid, owner, level = 1000001, "sample.port", "level_port"
	const office, tackle = owner + ".office", owner + ".tackle"
	const paper, pass, bait = owner + ".paper", owner + ".pass", owner + ".bait"
	ctx := t.Context()
	db := openItemTestDB(t)
	check := func(err error) {
		t.Helper()
		if err != nil {
			t.Fatal(err)
		}
	}
	check(ofcmschema.Apply(ctx, db.SQL))
	m := store.OfcmContentMatch{ModID: owner, ContentID: owner + ".map", ContentHash: "port"}
	items := []store.OfcmItemDef{
		{ItemID: paper, Category: 40, AttrsJSON: `{"dhaenhabecc":"level_port"}`, ConfigJSON: `{"fields":{"dhaenhabecc":"level_port"}}`},
		{ItemID: pass, Category: 39, AttrsJSON: `{"dhaenhabecc":"level_port","gloegohmand":60}`, ConfigJSON: `{"fields":{"dhaenhabecc":"level_port"}}`},
		{ItemID: bait, Category: 28, AttrsJSON: `{}`, ConfigJSON: `{}`},
	}
	var defs []store.OfcmContentDefinition
	var bindings []store.OfcmItemBinding
	for i, item := range items {
		defs = append(defs, store.OfcmContentDefinition{ModID: owner, ContentID: item.ItemID, Kind: "item",
			PropertiesJSON: `{"systemId":"` + item.ItemID + `"}`})
		bindings = append(bindings, store.OfcmItemBinding{SystemID: item.ItemID, NumericID: 900000 + int64(i)})
	}
	check(db.SaveOfcmHandshake(ctx, store.OfcmContentPack{ContentHash: m.ContentHash, APIVersion: "ofcm.v1"}, items, defs))
	listings := func(ids ...string) string {
		var rows []string
		for _, id := range ids {
			rows = append(rows, `{"id":"`+id+`","itemId":"`+id+`","currency":"silver","silver":100}`)
		}
		return `{"items":[` + strings.Join(rows, ",") + `]}`
	}
	seedVisibleOfcmShop(t, db, uid, m.ContentHash, owner, office, listings(paper, pass))
	seedVisibleOfcmShop(t, db, uid, m.ContentHash, owner, tackle, listings(bait))
	_, err := db.SQL.ExecContext(ctx, `UPDATE ofcm_content_definition SET properties_json=json_object('waterMapId',?,'nativeStoreId',content_id)
        WHERE content_hash=? AND kind='shop'`, m.ContentID, m.ContentHash)
	check(err)
	check(db.BindOfcmItemNumericIDs(ctx, uid, m.ContentHash, bindings))
	var desk, stall waterCounter
	desk.Kind, desk.Interaction, desk.Properties.ShopID = "shop", "administration", office
	stall.Kind, stall.Interaction, stall.Properties.ShopID = "shop", "fishing", tackle
	p := &waterServices{}
	check(json.Unmarshal([]byte(`{"version":1,"marketPercent":100,"paperItemId":"sample.port.paper",
        "ticketItemIds":{"skiff":"sample.port.pass"}}`), p))
	check(p.bind([]waterCounter{desk, stall}))
	srv := &Server{DB: db}
	check(srv.verifyWaterServices(ctx, uid, m, p, level))
	check(p.checkPurchase(ctx, nil, uid, office, pass, 1))
	if p.checkPurchase(ctx, nil, uid, tackle, pass, 1) == nil {
		t.Fatal("ticket sold outside office")
	}
	_, err = db.SQL.ExecContext(ctx, "UPDATE ofcm_shop SET data_json=? WHERE shop_id=?", listings(bait, pass), tackle)
	check(err)
	if err := srv.verifyWaterServices(ctx, uid, m, p, level); err == nil || err.Error() != "invalid_water_station_offer" {
		t.Fatalf("ticket duplicated at tackle counter: %v", err)
	}
}

func TestWaterRepairIsScopedToItsOwnQuay(t *testing.T) {
	bench := waterCounter{ID: "pier", Kind: "workshop", Interaction: "repair"}
	food := waterCounter{ID: "stall", Kind: "shop", Interaction: "food"}
	food.Properties.ShopID = "sample.port.food"
	tools := waterCounter{ID: "hardware", Kind: "shop", Interaction: "tools"}
	tools.Properties.ShopID = "sample.port.tools"
	p := &waterServices{Version: 1, MarketPercent: 100}
	if err := p.bind([]waterCounter{food, tools, bench}); err != nil {
		t.Fatal(err)
	}
	v := ofcmVisit{ID: "sample.port.bay", Water: &islandWater{Services: p}}
	key := "ofcm.workshop/sample.port.bay/pier"
	if !v.permitsWorkshop("", false) || !v.permitsWorkshop(key, true) ||
		v.permitsWorkshop("workshop_01", true) || v.permitsWorkshop("", true) ||
		v.permitsWorkshop(key+"2", true) || (ofcmVisit{}).permitsWorkshop(key, true) {
		t.Fatal("workshop identity")
	}
	v.ID = "sample.port.cove"
	if v.permitsWorkshop(key, true) {
		t.Fatal("stale payment")
	}
	if err := p.bind([]waterCounter{food}); err != nil || v.permitsWorkshop("", false) {
		t.Fatal("workshop leaked after rebinding")
	}
	if err := p.bind([]waterCounter{bench, bench}); err == nil {
		t.Fatal("duplicate workshop")
	}
	bench.Properties.ShopID = tools.Properties.ShopID
	if err := p.bind([]waterCounter{bench}); err == nil {
		t.Fatal("cannot use a shop as a repair endpoint")
	}
}

func TestWaterNativeShelvesScopedByCounter(t *testing.T) {
	plan := &waterServices{Version: 1, MarketPercent: 100}
	shop := waterCounter{ID: "pier", Kind: "shop", Interaction: "food"}
	shop.Properties.ShopID = "sample.port.tea"
	shop.Properties.NativeShelf = "food_store_02"
	if err := plan.bind([]waterCounter{shop}); err != nil {
		t.Fatal(err)
	}
	v := ofcmVisit{ID: "sample.port.bay", Water: &islandWater{Services: plan}}
	if !v.acceptsShop(store.OfcmShopDefinition{}, "food_store_02") ||
		v.acceptsShop(store.OfcmShopDefinition{}, "food_store_01") ||
		v.acceptsShop(store.OfcmShopDefinition{ShopID: "sample.hijack"}, "food_store_02") {
		t.Fatal("native shelf scope")
	}
	other := shop
	other.Properties.ShopID = "sample.port.more"
	if plan.bind([]waterCounter{shop, other}) == nil {
		t.Fatal("duplicate native shelf")
	}
	for _, id := range []string{"tool_store_01", "food_store_03", "admin_01", "atm_006"} {
		shop.Properties.NativeShelf = id
		if plan.bind([]waterCounter{shop}) == nil {
			t.Fatal("unrelated shelf", id)
		}
	}
}
