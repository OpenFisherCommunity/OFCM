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
