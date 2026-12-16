package store

import (
	"context"
	"encoding/json"
	"path/filepath"
	"testing"
	"time"

	"rf4server/internal/ofcmschema"
)

func TestMapLocationKey(t *testing.T) {
	for _, tc := range []struct{ properties, data, want string }{
		{`{"serverLocationKey":"north"}`, `{"mapKey":"lake"}`, "north"},
		{`{"mapKey":"lake"}`, `{"server_location_key":"north"}`, "north"},
		{`{"sceneName":"scene"}`, `{"mapKey":"lake"}`, "lake"},
		{`{"sceneName":"scene"}`, "{}", "scene"},
	} {
		m := OfcmContentMatch{PropertiesJSON: tc.properties, DataJSON: tc.data}
		if got := m.MapLocationKey(); got != tc.want {
			t.Fatalf("got %q, want %q", got, tc.want)
		}
	}
}

func TestHandshakeFishMapAliasesAreOwnerScoped(t *testing.T) {
	db := openIntegrityTestDB(t)
	ctx := context.Background()
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	const hash = "shared-handshake"
	activateTestOfcmBindingWithMods(t, db.SQL, 7, hash, []string{"a", "b"})
	defs := []OfcmContentDefinition{
		{ModID: "a", ContentID: "a.lake", Kind: "map", PropertiesJSON: `{"map_key":"Shore","server_location_key":"Zone","scene_name":"Scene"}`, DataJSON: `{}`},
		{ModID: "a", ContentID: "a.fish", Kind: "fish", PropertiesJSON: `{}`, DataJSON: `{"fishKey":"local","mapKeys":["shore","a.lake","Scene","zone"]}`},
		{ModID: "b", ContentID: "b.fish", Kind: "fish", PropertiesJSON: `{}`, DataJSON: `{"fishKey":"foreign","mapKeys":["shore"]}`},
	}
	if err := db.SaveOfcmContentDefinitions(ctx, hash, defs); err != nil {
		t.Fatal(err)
	}
	for key, want := range map[string]string{"Zone": "local", "shore": "foreign"} {
		rows, err := db.OfcmFishRoster(ctx, 7, key)
		if err != nil || len(rows) != 1 || rows[0].FishKey != want {
			t.Fatalf("%s: got %+v, want %q, err=%v", key, rows, want, err)
		}
	}
	for _, key := range []string{"a.lake", "Scene", "zone"} {
		if db.OfcmMapRosterExists(ctx, 7, key) {
			t.Errorf("unexpected separate location %q", key)
		}
	}
	if db.OfcmMapRosterExists(ctx, 8, "Zone") {
		t.Error("unbound player can see map roster")
	}
}

func TestOfcmFishRosterAndDefinitionsArePlayerScoped(t *testing.T) {
	db, err := Open(filepath.Join(t.TempDir(), "ofcm-fish.db"))
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { _ = db.Close() })
	if err := db.Migrate(); err != nil {
		t.Fatal(err)
	}
	ctx := context.Background()
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}

	contentHash := "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"
	mods, _ := json.Marshal([]map[string]string{{"id": "community.example", "version": "1.0.0"}})
	now := float64(time.Now().Unix())
	if _, err := db.SQL.ExecContext(ctx, `
		INSERT INTO gw_ofcm_binding(
		  userid,api_version,client_id,content_hash,mods_json,capabilities_json,
		  accepted,reason,updated_at,expires_at)
		VALUES(?,?,?,?,?,'["content.fish","content.maps"]',1,'',?,?)`,
		1000001, "ofcm.v1", "test", contentHash, string(mods), now, now+3600); err != nil {
		t.Fatal(err)
	}

	definitions := []OfcmContentDefinition{
		{
			ContentHash: contentHash, ContentID: "community.example.map", ModID: "community.example",
			Kind: "map", DisplayName: "Example Lake",
			PropertiesJSON: `{"serverLocationKey":"level_local_example"}`,
			DataJSON:       `{}`,
		},
		{
			ContentHash: contentHash, ContentID: "community.example.mahi_mahi", ModID: "community.example",
			Kind: "fish", DisplayName: "Mahi Mahi",
			PropertiesJSON: `{"fishKey":"mahi_mahi","mapKeys":"level_local_example","weight":"12"}`,
			DataJSON: `{"fishKey":"mahi_mahi","minWeightG":1000,"maxWeightG":200000,
			  "trophyWeightG":140000,"trophyLineG":140000,"superTrophyLineG":200000,
			  "rarity":2,"lengthK":0.036,"lengthP":0.34}`,
		},
	}
	if err := db.SaveOfcmContentDefinitions(ctx, contentHash, definitions); err != nil {
		t.Fatal(err)
	}

	roster, err := db.LocRosterForOfcm(ctx, 1000001, "level_local_example")
	if err != nil {
		t.Fatal(err)
	}
	if len(roster) != 1 || roster[0].FishKey != "mahi_mahi" || roster[0].Catches != 12 {
		t.Fatalf("unexpected OFCM roster: %+v", roster)
	}

	fish, found, err := db.OfcmFishProfile(ctx, 1000001, "mahi_mahi")
	if err != nil || !found {
		t.Fatalf("fish found=%v err=%v", found, err)
	}
	if fish.TrophyLineG != 140000 || fish.Rarity != 2 || fish.LengthK != 0.036 {
		t.Fatalf("unexpected fish profile: %+v", fish)
	}
	if !db.OfcmMapRosterExists(ctx, 1000001, "level_local_example") {
		t.Fatal("OFCM map roster should resolve for bound player")
	}
	if db.OfcmMapRosterExists(ctx, 2000002, "level_local_example") {
		t.Fatal("unbound player must not resolve another player's map roster")
	}
	if _, found, _ := db.OfcmFishProfile(ctx, 2000002, "mahi_mahi"); found {
		t.Fatal("unbound player must not resolve another player's fish")
	}
}

func TestMapFishProviderVisibilityAndCurrentWeight(t *testing.T) {
	db, err := Open(filepath.Join(t.TempDir(), "providers.db"))
	if err != nil {
		t.Fatal(err)
	}
	defer db.Close()
	ctx := context.Background()
	if err := db.Migrate(); err != nil {
		t.Fatal(err)
	}
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	exec := func(q string) {
		t.Helper()
		if _, err := db.SQL.ExecContext(ctx, q); err != nil {
			t.Fatal(err)
		}
	}
	exec(`INSERT INTO gw_ofcm_binding(userid,api_version,client_id,content_hash,mods_json,capabilities_json,accepted,reason,updated_at,expires_at)
        VALUES(1,'v','c','old','[{"id":"lake"},{"id":"fish"}]','[]',1,'',1,9999999999),
              (2,'v','c','old','[{"id":"lake"}]','[]',1,'',1,9999999999);
        INSERT INTO ofcm_mod_install(mod_id,version,protocol,server_hash,installed_at,updated_at)
        VALUES('lake','1','v','maps',1,1),('fish','1','v','species',1,1);
        INSERT INTO ofcm_map_travel(mod_id,map_id,level_key,scene_name,template_key,default_spot)
        VALUES('lake','lake.map','north','scene','template',0);`)
	save := func(hash string, defs ...OfcmContentDefinition) {
		t.Helper()
		if err := db.SaveOfcmContentDefinitions(ctx, hash, defs); err != nil {
			t.Fatal(err)
		}
	}
	save("old", OfcmContentDefinition{ModID: "lake", ContentID: "lake.map", Kind: "map", PropertiesJSON: `{"mapKey":"north"}`, DataJSON: `{"fishRoster":[{"fishKey":"silver","weight":99}]}`})
	save("species", OfcmContentDefinition{ModID: "fish", ContentID: "fish.silver", Kind: "fish", PropertiesJSON: `{"exportFish":"true"}`, DataJSON: `{"fishKey":"silver","mapKeys":["north","south"],"weight":10}`})
	save("maps", OfcmContentDefinition{ModID: "lake", ContentID: "lake.map", Kind: "map", PropertiesJSON: `{"mapKey":"north"}`, DataJSON: `{"fishRoster":[{"fishKey":"silver","providerModId":"fish","weight":0.25}]}`})
	check := func(uid int64, key string, weight float64) {
		t.Helper()
		rows, err := db.OfcmFishRoster(ctx, uid, key)
		if err != nil || len(rows) != 1 || rows[0].FishKey != "silver" || rows[0].Catches != weight {
			t.Fatalf("%s: %+v %v", key, rows, err)
		}
	}
	check(1, "north", 0.25)
	check(1, "south", 10)
	if _, ok, err := OfcmMapDestination(ctx, db.SQL, 2, "north"); ok || err == nil || err.Error() != "map_fish_provider_unavailable:fish:silver" {
		t.Fatalf("missing provider: %v %v", ok, err)
	}
	exec(`UPDATE ofcm_mod_install SET manifest_json='{"scope":"global"}' WHERE mod_id='fish'`)
	check(2, "north", 0.25)
	exec(`UPDATE ofcm_mod_install SET enabled=0 WHERE mod_id='fish'`)
	if _, err := db.OfcmFishRoster(ctx, 1, "north"); err == nil {
		t.Fatal("disabled provider")
	}
	if _, ok, err := db.OfcmFishProfile(ctx, 1, "silver"); ok || err != nil {
		t.Fatalf("disabled profile: %v %v", ok, err)
	}
}
