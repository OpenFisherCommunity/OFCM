package gameserver

import (
	"context"
	"rf4server/internal/ofcmschema"
	"rf4server/internal/store"
	"strings"
	"testing"
	"time"
)

func TestWaterSpeciesFollowsBoundProvider(t *testing.T) {
	for _, external := range []bool{false, true} {
		owner := "demo.map"
		if external {
			owner = "demo.tidefish"
		}
		t.Run(owner, func(t *testing.T) {
			db := openItemTestDB(t)
			ctx := context.Background()
			must := func(err error) {
				t.Helper()
				if err != nil {
					t.Fatal(err)
				}
			}
			must(ofcmschema.Apply(ctx, db.SQL))
			const uid int64 = 1000001
			h := strings.Repeat("b", 64)
			seedTravelTestPlayer(t, db, uid, 3200)
			now := time.Now().Unix()
			_, err := db.SQL.ExecContext(ctx, `INSERT INTO gw_ofcm_binding(userid,api_version,client_id,content_hash,mods_json,capabilities_json,accepted,reason,updated_at,expires_at)
VALUES(?,'ofcm.v1','test',?,'[{"id":"demo.map","version":"1.0.0"},{"id":"demo.tidefish","version":"1.0.0"}]','["content.maps","content.fish"]',1,'',?,?)`, uid, h, now, now+600)
			must(err)
			data := strings.ReplaceAll(waterTestMap, `"fishKey":`, `"habitat":{"source":"pack","depthM":[1,9],"activity":[1,1,1,1,1,1],"rainFactor":1},"fishKey":`)
			if external {
				data = strings.Replace(data, `"fishKey":"b"`, `"providerModId":"demo.tidefish","fishKey":"b"`, 1)
			}
			defs := []store.OfcmContentDefinition{
				{ContentHash: h, ContentID: "demo.map.test", ModID: "demo.map", Kind: "map", DisplayName: "Test", PropertiesJSON: `{"travelMode":"independent","mapKey":"level_test_river","sceneName":"level_test_river","serverLocationKey":"demo_area","minLevel":"1"}`, DataJSON: data},
			}
			for _, k := range []string{"a", "b"} {
				provider := "demo.map"
				if k == "b" {
					provider = owner
				}
				defs = append(defs, store.OfcmContentDefinition{ContentHash: h, ContentID: provider + "." + k, ModID: provider, Kind: "fish", DisplayName: k, PropertiesJSON: `{"exportFish":"true","fishKey":"` + k + `"}`, DataJSON: `{"minWeightG":130,"maxWeightG":630}`})
			}
			must(db.SaveOfcmContentDefinitions(ctx, h, defs))
			p, ok, err := db.OfcmFishProfile(ctx, uid, "b")
			must(err)
			if !ok || p.ModID != owner || p.ContentHash != h {
				t.Fatalf("invisible profile: %v %v", p, ok)
			}
			srv := newLocationTestServer(t, db)
			v, err := srv.primaryWater(ctx, uid, "level_test_river")
			must(err)
			if v.Level != "level_test_river" || v.Key != "demo_area" || v.Water.profiles["b"].ModID != owner {
				t.Fatal("roster provider or catch area lost")
			}
			if !external {
				return
			}
			session := locationTestSession(srv, uid)
			srv.sessions[session.ID] = session
			srv.setLevel(uid, v.Level)
			if !session.assignVisit(v) {
				t.Fatal("no live session")
			}
			must(session.checkOfcmVisit(ctx))
			for _, denied := range []string{
				"UPDATE ofcm_fish_definition SET properties_json='{}' WHERE fish_key='b'",
				`UPDATE gw_ofcm_binding SET mods_json='[{"id":"demo.map"}]'`,
			} {
				_, err = db.SQL.ExecContext(ctx, denied)
				must(err)
				if err = session.checkOfcmVisit(ctx); err == nil {
					t.Fatal("retained an unavailable fish")
				}
				if _, err = srv.primaryWater(ctx, uid, v.Level); err == nil {
					t.Fatal("entered with an unavailable fish")
				}
				_, err = db.SQL.ExecContext(ctx, `UPDATE ofcm_fish_definition SET properties_json='{"exportFish":"true"}' WHERE fish_key='b'`)
				must(err)
				if !session.assignVisit(v) {
					t.Fatal("no live session")
				}
			}
		})
	}
}
