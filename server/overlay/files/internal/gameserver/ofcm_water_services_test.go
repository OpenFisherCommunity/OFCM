package gameserver

import (
	"context"
	"testing"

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
