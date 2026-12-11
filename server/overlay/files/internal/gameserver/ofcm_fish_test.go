package gameserver

import (
	"context"
	"encoding/json"
	"path/filepath"
	"testing"
	"time"

	"rf4server/internal/config"
	"rf4server/internal/logging"
	"rf4server/internal/ofcmschema"
	"rf4server/internal/store"
)

func TestOfcmFishRosterFeedsNormalRollPipeline(t *testing.T) {
	db, err := store.Open(filepath.Join(t.TempDir(), "ofcm-fish-gameserver.db"))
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

	const userID int64 = 1000001
	contentHash := "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"
	mods, _ := json.Marshal([]map[string]string{{"id": "community.example", "version": "1.0.0"}})
	now := float64(time.Now().Unix())
	if _, err := db.SQL.ExecContext(ctx, `
		INSERT INTO gw_ofcm_binding(
		  userid,api_version,client_id,content_hash,mods_json,capabilities_json,
		  accepted,reason,updated_at,expires_at)
		VALUES(?,?,?,?,?,'["content.fish","content.maps"]',1,'',?,?)`,
		userID, "ofcm.v1", "test", contentHash, string(mods), now, now+3600); err != nil {
		t.Fatal(err)
	}
	definitions := []store.OfcmContentDefinition{
		{
			ContentHash: contentHash, ContentID: "community.example.map", ModID: "community.example",
			Kind: "map", DisplayName: "Example Lake",
			PropertiesJSON: `{"serverLocationKey":"level_local_example"}`,
			DataJSON:       `{"fishRoster":[{"fishKey":"mahi_mahi","weight":1}]}`,
		},
		{
			ContentHash: contentHash, ContentID: "community.example.mahi_mahi", ModID: "community.example",
			Kind: "fish", DisplayName: "Mahi Mahi",
			PropertiesJSON: `{"fishKey":"mahi_mahi"}`,
			DataJSON: `{"fishKey":"mahi_mahi","minWeightG":1000,"maxWeightG":200000,
			  "trophyWeightG":140000,"trophyLineG":140000,"superTrophyLineG":200000,
			  "rarity":2,"lengthK":0.036,"lengthP":0.34}`,
		},
	}
	if err := db.SaveOfcmContentDefinitions(ctx, contentHash, definitions); err != nil {
		t.Fatal(err)
	}

	srv := NewServer(config.Game{Tunnel: config.Tunnel{PSK: "ofcm-fish"}}, logging.Discard(), nil)
	srv.attachDB(db, logging.Discard())
	cache := newFishingRollCache()
	c := fishRollContext{uid: userID, cache: cache}
	if statLoc := srv.cachedResolveStatLoc(ctx, c, "level_local_example"); statLoc != "level_local_example" {
		t.Fatalf("OFCM map did not resolve: %q", statLoc)
	}
	roster, err := srv.cachedLocRoster(ctx, c, "level_local_example")
	if err != nil || len(roster) != 1 || roster[0].FishKey != "mahi_mahi" {
		t.Fatalf("roster=%+v err=%v", roster, err)
	}

	var rolled *RolledFish
	for i := 0; i < 32 && rolled == nil; i++ {
		rolled = srv.rollFishFromDBWithRules(
			"level_local_example",
			"",
			0,
			neutralFishingSkillBonus(),
			fishRollContext{uid: userID, cache: newFishingRollCache(), now: time.Now()},
		)
	}
	if rolled == nil || rolled.Species != "mahi_mahi" || rolled.WeightG < 1000 {
		t.Fatalf("unexpected OFCM fish roll: %+v", rolled)
	}
}
