package store

import (
	"context"
	"database/sql"
	"encoding/json"
	"rf4server/internal/ofcmschema"
	"testing"
)

func TestWorldPlacementsRespectSourceAndCounter(t *testing.T) {
	db := openIntegrityTestDB(t)
	ctx := context.Background()
	must := func(err error) {
		t.Helper()
		if err != nil {
			t.Fatal(err)
		}
	}
	must(ofcmschema.Apply(ctx, db.SQL))
	const owner = "test.valley"
	const provider = "test.pole"
	const mapID = owner + ".main"
	const item = provider + ".rod"
	const counter = owner + ".tackle"
	const other = owner + ".reels"
	const h = "valley.v1"
	const src = "rod.v1"
	for id, hash := range map[string]string{owner: h, provider: src} {
		_, err := db.SQL.Exec("INSERT INTO ofcm_mod_install(mod_id,version,protocol,enabled,installed_at,updated_at,server_hash,manifest_json) VALUES(?,'1.0.0','test',1,1,1,?,'{}')", id, hash)
		must(err)
	}
	data := `{"travel":{"mode":"independent"},"waterRuntime":{"services":{"version":1},"zones":[{"id":"shallows","placement":{"tags":["water:fresh"]}}]},"pointsOfInterest":[
   {"id":"point1","position":[1,0,1],"kind":"shop","interaction":"fishing","properties":{"shopId":"test.valley.tackle"},"placement":{"tags":["method:shore"]}},
   {"id":"point2","position":[1,0,1],"kind":"shop","interaction":"fishing","properties":{"shopId":"test.valley.reels"},"placement":{"accepts":["tackle.reel"]}},
   {"id":"point3","position":[1,0,1],"kind":"shop","interaction":"food","properties":{"shopId":"test.valley.diner"}},
   {"id":"point4","position":[1,0,1],"kind":"shop","interaction":"fishing","properties":{"shopId":"test.valley.disabled"},"placement":{"accepts":[]}}]}`

	defs := []OfcmContentDefinition{{ContentID: mapID, Kind: "map", ModID: owner, PropertiesJSON: `{"mapKey":"level_test","serverLocationKey":"test"}`, DataJSON: data}}
	for _, id := range []string{counter, other, owner + ".diner", owner + ".disabled"} {
		defs = append(defs, OfcmContentDefinition{ContentID: id, Kind: "shop", ModID: owner,
			PropertiesJSON: `{"nativeStoreId":"` + id + `","waterMapId":"test.valley.main"}`, DataJSON: `{"items":[]}`})
	}
	must(db.SaveOfcmContentDefinitions(ctx, h, defs))
	obj := OfcmContentDefinition{ContentID: item, ModID: provider, Kind: "item", DisplayName: "Test Pole", DataJSON: `{}`,
		PropertiesJSON: `{"systemId":"test.pole.rod","categoryId":"3","exportItem":"true","placementTags":"method:shore"}`}
	must(db.SaveOfcmContentDefinitions(ctx, src, []OfcmContentDefinition{obj}))
	must(db.SaveOfcmContentPack(ctx, OfcmContentPack{ContentHash: src, APIVersion: "ofcm.v1", ClientID: "test", ModsJSON: "[]", CapabilitiesJSON: "[]", ManifestJSON: "{}"},
		[]OfcmItemDef{{ItemID: item, ContentHash: src, DisplayName: "Test Pole", Category: 3, Kind: "item", AttrsJSON: "{}", ConfigJSON: "{}", AssetIDsJSON: "[]"}}))
	must(db.SaveOfcmContentPack(ctx, OfcmContentPack{ContentHash: "negotiated", APIVersion: "ofcm.v1", ClientID: "test", ModsJSON: "[]", CapabilitiesJSON: "[]", ManifestJSON: "{}"},
		[]OfcmItemDef{{ItemID: item, ContentHash: "negotiated", DisplayName: "Test Pole", Category: 3, Kind: "item", AttrsJSON: "{}", ConfigJSON: "{}", AssetIDsJSON: "[]"}}))
	must(db.SaveOfcmContentDefinitions(ctx, "negotiated", []OfcmContentDefinition{obj}))
	activateTestOfcmBindingWithMods(t, db.SQL, 21, "negotiated", []string{owner, provider})
	activateTestOfcmBindingWithMods(t, db.SQL, 22, "negotiated", []string{owner})
	u := WithItemOwner(ctx, 21)
	assertMissing := func(ctx context.Context, id string) {
		t.Helper()
		if got, err := db.ShopItemGet(ctx, id, item); got != nil || err != sql.ErrNoRows {
			t.Fatalf("unexpected shelf %s: %+v/%v", id, got, err)
		}
	}
	assertMissing(u, counter)
	l := Placement{Kind: "item", Provider: provider, SourceID: item, SourceHash: src, Owner: owner, MapID: mapID, MapHash: h, Target: counter, Amount: 300, Enabled: true}
	deny := func(x Placement) {
		t.Helper()
		if err := db.UpdateOfcmPlacement(ctx, x, false); err == nil {
			t.Fatalf("accepted %+v", x)
		}
	}
	for _, id := range []string{"", "*", other, owner + ".diner", owner + ".disabled", "shallows", "fishing_store_01"} {
		wrong := l
		wrong.Target = id
		deny(wrong)
	}
	wrong := l
	wrong.Key = "test.pole.fake"
	deny(wrong)
	wrong = l
	wrong.Amount = 0
	deny(wrong)
	wrong = l
	wrong.SourceHash = h
	deny(wrong)
	must(db.UpdateOfcmPlacement(ctx, l, false))
	deny(l)
	assertMissing(u, counter)
	must(db.BindOfcmItemNumericIDs(ctx, 21, "negotiated", []OfcmItemBinding{{SystemID: item, NumericID: 700001}}))
	got, err := db.ShopItemGet(u, counter, item)
	must(err)
	if got.OfcmPlacement == nil || got.Silver != 300 || got.Gold != 0 {
		t.Fatal(got)
	}
	assertMissing(u, other)
	assertMissing(WithItemOwner(ctx, 22), counter)

	raw, err := db.OfcmShelfPrices(ctx, 21, OfcmShelfQuery{StoreID: counter, IncludePlacements: true})
	must(err)
	var view struct {
		Placements []struct {
			Owner, ID, SystemID string
			Silver              int64
		}
	}
	must(json.Unmarshal(raw, &view))
	if len(view.Placements) != 1 || view.Placements[0].Owner != provider || view.Placements[0].ID != item || view.Placements[0].Silver != 300 {
		t.Fatal(string(raw))
	}
	grant := *got.OfcmPlacement
	must(db.UpdateOfcmPlacement(ctx, Placement{ID: grant.ID}, false))
	tx, err := db.SQL.BeginTx(ctx, nil)
	must(err)
	valid := VerifyPlacedOffer(ctx, tx, 21, grant)
	must(tx.Rollback())
	if valid {
		t.Fatal("stale quote")
	}
	must(db.UpdateOfcmPlacement(ctx, grant, false))
	_, err = db.SQL.Exec("UPDATE ofcm_mod_install SET server_hash='new' WHERE mod_id=?", provider)
	must(err)
	assertMissing(u, counter)
	deny(grant)
	must(db.UpdateOfcmPlacement(ctx, Placement{ID: grant.ID}, true))
	cat, err := db.OfcmPlacements(ctx)
	must(err)
	if len(cat.Links) != 0 {
		t.Fatal("stale link retained")
	}
}
