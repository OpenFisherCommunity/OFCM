package gameserver

import (
	"context"
	"rf4server/internal/ofcmschema"
	"rf4server/internal/store"
	"slices"
	"strings"
	"testing"
)

// No pack-side dependency: both users visit the same map but only one binds
// the optional fish. Its key, weight and diet must never leak into other zones.
func TestWorldFishPlacement(t *testing.T) {
	db := openItemTestDB(t)
	ctx := context.Background()
	must := func(err error) {
		t.Helper()
		if err != nil {
			t.Fatal(err)
		}
	}
	must(ofcmschema.Apply(ctx, db.SQL))
	const m = "test.river"
	const id = m + ".water"
	const source = "test.fish"
	const key = "trout_demo"
	for owner, hash := range map[string]string{m: "basin", source: "supplier"} {
		_, e := db.SQL.Exec("INSERT INTO ofcm_mod_install(mod_id,version,protocol,enabled,installed_at,updated_at,server_hash,manifest_json) VALUES(?,'1.0','test',1,1,1,?,'{}')", owner, hash)
		must(e)
	}
	for uid, mods := range map[int]string{
		7: `[{"id":"test.river","version":"1.0"},{"id":"test.fish","version":"1.0"}]`,
		8: `[{"id":"test.river","version":"1.0"}]`,
		9: `[{"id":"test.river","version":"1.0"},{"id":"test.fish","version":"0.9"}]`,
	} {
		_, err := db.SQL.Exec(`INSERT INTO gw_ofcm_binding(userid,api_version,client_id,content_hash,mods_json,capabilities_json,accepted,reason,updated_at,expires_at)
 VALUES(?,'ofcm.v1','test','aggregate',?,'[]',1,'',1,4102444800)`, uid, mods)
		must(err)
	}
	doc := strings.Replace(waterTestMap, `"spawn":`, `"travel":{"mode":"independent"},"spawn":`, 1)
	doc = strings.Replace(doc, `"id":"drop"`, `"id":"drop","placement":{"tags":["water:sea"]}`, 1)
	must(db.SaveOfcmContentDefinitions(ctx, "basin", []store.OfcmContentDefinition{
		{ContentID: id, Kind: "map", ModID: m, PropertiesJSON: `{"mapKey":"level_world","serverLocationKey":"level_world","travelMode":"independent"}`, DataJSON: doc},
	}))
	must(db.SaveOfcmContentDefinitions(ctx, "supplier", []store.OfcmContentDefinition{
		{ContentID: source + ".a", Kind: "fish", ModID: source, PropertiesJSON: `{"exportFish":"true","placementTags":"water:fresh","fishKey":"trout_demo"}`, DataJSON: `{"minWeightG":310,"maxWeightG":1500,"baits":["worm_01"]}`},
	}))
	match, ok, err := db.ResolveOfcmContent(ctx, 7, id, "map")
	must(err)
	if !ok {
		t.Fatal("missing map")
	}
	base, err := readIslandWater(doc)
	must(err)
	link := store.Placement{Kind: "fish", Provider: source, SourceID: source + ".a", SourceHash: "supplier", Owner: m, MapID: id, MapHash: "basin", Target: "drop", Amount: 17, Enabled: true}
	// Water-type labels are guidance; administrators choose the habitat.
	must(db.UpdateOfcmPlacement(ctx, link, false))

	_, err = db.SQL.Exec(`UPDATE ofcm_mod_install SET manifest_json='{"scope":"global"}' WHERE mod_id=?`, source)
	must(err)
	outdated, err := base.withPlacements(ctx, db, 9, match)
	must(err)
	if outdated != base {
		t.Fatal("global source with outdated player package")
	}
	active, err := base.withPlacements(ctx, db, 7, match)
	must(err)
	other, err := base.withPlacements(ctx, db, 8, match)
	must(err)
	if active == base || other != base || len(active.rows()) != 3 || len(other.rows()) != 2 {
		t.Fatal("binding isolation")
	}
	check := func(x float64, bait string, want bool) {
		t.Helper()
		chosen, weights := active.candidates(fishRollContext{x: x, z: 0, hasPos: true, baits: []string{bait}}, []string{"b", key}, []float64{1, 1})
		if slices.Contains(chosen, key) != want || want && weights[1] != 17 {
			t.Fatal(x, bait, chosen, weights)
		}
	}
	check(7, "worm_01", true)
	check(-3, "worm_01", false)
	check(7, "dough", false)
	_, err = db.SQL.Exec("UPDATE ofcm_mod_install SET enabled=0 WHERE mod_id=?", source)
	must(err)
	reduced, err := active.withPlacements(ctx, db, 7, match)
	must(err)
	if reduced != base || len(reduced.rows()) != 2 {
		t.Fatal("optional source took map down")
	}
	check(7, "worm_01", true)
}

// Operators can move an existing species to another stock map without a
// synthetic mod or edits to the native roster. Test both sides of the cap.
func TestWorldStockPlacement(t *testing.T) {
	db := openItemTestDB(t)
	ctx := context.Background()
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	for _, q := range []string{
		`INSERT INTO loc_alias(alias,loc) VALUES ('level_901_demo','coast'),('level_902_demo','lake')`,
		`INSERT INTO species_weight(fish_key,min_g,max_g) VALUES ('test_salmon',23,565),('test_bass',34,567)`,
		`INSERT INTO map_fish_roster(loc,fish_key) VALUES ('level_901_demo','test_salmon'),('level_902_demo','test_bass')`,
	} {
		if _, err := db.SQL.Exec(q); err != nil {
			t.Fatal(err)
		}
	}
	p := store.Placement{Provider: store.NativeOwner, SourceID: "test_salmon", SourceHash: store.NativeCatalog,
		Kind: "fish", Owner: store.NativeOwner, MapID: "level_902_demo", MapHash: store.NativeCatalog, Target: store.WholeWater, Amount: 10, Enabled: true}
	if err := db.UpdateOfcmPlacement(ctx, p, false); err != nil {
		t.Fatal(err)
	}
	s := &Server{DB: db}
	stock := []*store.FishRosterRow{{FishKey: "test_bass", Catches: 20}}
	for _, location := range []string{"lake", "coast", "unknown"} {
		rows, err := s.nativePlacedRoster(ctx, fishRollContext{uid: 32, playerPosOnly: true}, location, stock)
		if err != nil {
			t.Fatal(err)
		}
		if location == "lake" {
			if len(rows) != 2 || rows[1].FishKey != "test_salmon" || rows[1].Catches != 10 {
				t.Fatal("missing fish", rows)
			}
		} else if len(rows) != 1 {
			t.Fatal("unexpected fish", location)
		}
	}
	if _, err := db.SQL.Exec(`WITH RECURSIVE nums(n) AS(SELECT 1 UNION ALL SELECT n+1 FROM nums WHERE n<255)
  INSERT INTO map_fish_roster(loc,fish_key) SELECT 'level_901_demo','test_cap_'||n FROM nums`); err != nil {
		t.Fatal(err)
	}
	p.MapID = "level_901_demo"
	p.SourceID = "test_bass"
	if err := db.UpdateOfcmPlacement(ctx, p, false); err == nil || err.Error() != "placement_limit" {
		t.Fatal("expected full roster", err)
	}
}

func TestWaterNativeAdminAdditionRefreshesVisit(t *testing.T) {
	db := openItemTestDB(t)
	ctx := t.Context()
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	base, err := readIslandWater(waterTestMap)
	if err != nil {
		t.Fatal(err)
	}
	match := store.OfcmContentMatch{ContentID: "test.water", PropertiesJSON: `{"serverLocationKey":"level_test_water"}`}
	_, err = db.SQL.ExecContext(ctx, `
		INSERT OR IGNORE INTO species_weight(fish_key,min_g,max_g,trophy_g,length_k,length_p)
		 VALUES('n.pike',50,30000,10000,0.0355,0.3333);
		INSERT INTO fish_weight_override(loc,fish_key,weight,enabled,updated_ts,updated_by)
		 VALUES('level_test_water','n.pike',9,1,1,'admin'),('level_other','perch',5,1,1,'admin');`)
	if err != nil {
		t.Fatal(err)
	}
	active, err := base.withPlacements(ctx, db, 7, match)
	if err != nil {
		t.Fatal(err)
	}
	if len(active.rows()) != len(base.rows())+1 {
		t.Fatal("expected one local addition")
	}
	for i, z := range active.Zones {
		if z.Weights["n.pike"] != 1 || base.Zones[i].Weights["n.pike"] != 0 {
			t.Fatal("unexpected habitat or mutated base")
		}
	}
	if _, err := db.SQL.ExecContext(ctx, `UPDATE fish_weight_override SET enabled=0 WHERE loc='level_test_water'`); err != nil {
		t.Fatal(err)
	}
	after, err := active.withPlacements(ctx, db, 7, match)
	if err != nil || after != base {
		t.Fatalf("disabled species retained after refresh: %v", err)
	}
}
