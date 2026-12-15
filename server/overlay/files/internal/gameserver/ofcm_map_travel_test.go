package gameserver

import (
	"context"
	"testing"
	"time"

	"rf4server/internal/ofcmschema"
	"rf4server/internal/proto"
	"rf4server/internal/store"
)

func TestOfcmIndependentTravelAndRestore(t *testing.T) {
	db := openItemTestDB(t)
	ctx := context.Background()
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	const uid int64 = 1000001
	if _, err := db.EnsureProfile(ctx, uid); err != nil {
		t.Fatal(err)
	}
	exec := func(q string, args ...any) {
		t.Helper()
		if _, err := db.SQL.ExecContext(ctx, q, args...); err != nil {
			t.Fatal(err)
		}
	}
	exec(`INSERT INTO ofcm_mod_install(mod_id,version,protocol,installed_at,updated_at)
          VALUES ('author.a','1','ofcm.mod.v1',1,1),('author.b','1','ofcm.mod.v1',1,1)`)
	exec(`INSERT INTO ofcm_map_travel VALUES
          ('author.a','author.a.lake','lake_a','scene_a','level_001_lake',9),
          ('author.b','author.b.lake','lake_b','scene_b','level_001_lake',11)`)
	exec(`INSERT INTO gw_ofcm_binding(userid,api_version,client_id,content_hash,mods_json,accepted,updated_at,expires_at)
          VALUES(?,'ofcm.v1','test','hash','[{"id":"author.a"},{"id":"author.b"}]',1,1,?)`, uid, time.Now().Unix()+3600)
	if _, found, err := store.OfcmMapDestination(ctx, db.SQL, uid+1, "lake_a"); err != nil || found {
		t.Fatalf("unbound player: %v %v", found, err)
	}
	exec(`UPDATE ofcm_mod_install SET server_hash='maps-a' WHERE mod_id='author.a'`)
	if err := db.SaveOfcmContentDefinitions(ctx, "maps-a", []store.OfcmContentDefinition{{
		ModID: "author.a", ContentID: "author.a.lake", Kind: "map",
		PropertiesJSON: `{"serverLocationKey":"lake_a","sceneName":"scene_a"}`,
		DataJSON: `{"fishRoster":[{"fishKey":"perch","weight":3}],"waterRects":{"lake_a":[{"x":10,"z":20,"sx":5,"sz":4}]},
            "spotSpawns":[{"spot":4,"poiId":"camp"},{"spot":7,"poiId":"pier"},{"spot":9,"poiId":"home"}]}`,
	}}); err != nil {
		t.Fatal(err)
	}
	srv := newLocationTestServer(t, db)
	sess := locationTestSession(srv, uid)
	srv.sessions[sess.ID] = sess
	if level := srv.independentFishingLevel(uid); level != "" {
		t.Fatalf("overrode native fishing zone before travel: %s", level)
	}
	if _, err := srv.TeleportOfcmMap(ctx, uid, "lake_a", 4, "author.b", "author.b.lake"); err == nil {
		t.Fatal("accepted wrong owner")
	}
	result, err := srv.TeleportOfcmMap(ctx, uid, "lake_a", 4, "author.a", "author.a.lake")
	if err != nil || result.Level != "lake_a" || result.Scene != "scene_a" || result.Spot != 4 || srv.currentLevel(uid) != "lake_a" {
		t.Fatalf("teleport: %+v %v", result, err)
	}
	now := time.Now()
	if level := srv.independentFishingLevel(uid); level != "lake_a" {
		t.Fatalf("wrong fishing destination: %s", level)
	}
	if want, got := sess.weatherAt("lake_a", now), sess.weatherAt("scene_a", now); !want.known || got != want {
		t.Fatalf("weather alias: %+v, %+v", want, got)
	}
	if key := srv.cachedResolveStatLoc(ctx, fishRollContext{uid: uid, cache: newFishingRollCache()}, "scene_a"); key != "lake_a" {
		t.Fatalf("roster alias: %s", key)
	}
	if near, ok := srv.waterWithinForOfcm(ctx, uid, "scene_a", 10, 20, 1); !ok || !near {
		t.Fatal("water alias")
	}
	if _, err := srv.TeleportOfcmMap(ctx, uid, "lake_a", 99, "author.a", "author.a.lake"); err == nil || err.Error() != "map_spot_unknown:author.a.lake:99" {
		t.Fatalf("unknown spot accepted: %v", err)
	}
	if loc, err := db.GetPlayerLocation(ctx, uid); err != nil || loc == nil || loc.Spot != 4 {
		t.Fatalf("unknown spot changed saved location: %+v", loc)
	}
	enter := func(s *Server, key, want, scene string) {
		t.Helper()
		req := proto.Args524()
		if key != "" {
			req = proto.Args524(proto.StrVal(key))
		}
		body, ok := hEnterMap(locationTestCtx(locationTestSession(s, uid), req))
		if !ok {
			t.Fatal("enter failed")
		}
		if k, n := decodeLocator(t, s, body); k != want || n != scene {
			t.Fatalf("got %s/%s, want %s/%s", k, n, want, scene)
		}
	}
	enter(newLocationTestServer(t, db), "", "lake_a", "scene_a")
	enter(srv, "scene_b", "lake_b", "scene_b")
	check := func(key string, spot int64) {
		t.Helper()
		loc, err := db.GetPlayerLocation(ctx, uid)
		if err != nil || loc == nil || loc.LevelKey != key || loc.Spot != spot {
			t.Fatalf("stored location: %+v %v", loc, err)
		}
	}
	check("lake_b", 11)
	exec("UPDATE gw_ofcm_binding SET accepted=0 WHERE userid=?", uid)
	enter(newLocationTestServer(t, db), "", spawnLevelKey, spawnScene)
	check("lake_b", 11)
	if _, err := settleTravelTx(ctx, srv, uid, "lake_a", "scene_a", 3, false); err == nil {
		t.Fatal("expired route committed")
	}
	exec("UPDATE gw_ofcm_binding SET accepted=1 WHERE userid=?", uid)
	enter(newLocationTestServer(t, db), "", "lake_b", "scene_b")
	if body, ok := hTravel(travelTestCtx(srv, uid, "lake_a")); !ok || len(body) == 0 {
		t.Fatal("1/14 failed")
	}
	check("lake_a", 7)
	enter(srv, spawnLevelKey, spawnLevelKey, spawnScene)
	if level := srv.independentFishingLevel(uid); level != "" {
		t.Fatalf("native zone still overridden after return: %s", level)
	}
	if body, ok := hPlace(locationTestCtx(sess, proto.Args524(proto.StrVal("lake_b")))); !ok || len(body) == 0 {
		t.Fatal("1/12 failed")
	}
	enter(newLocationTestServer(t, db), spawnLevelKey, spawnLevelKey, spawnScene)
	exec("UPDATE ofcm_map_travel SET scene_name='SCENE_A' WHERE mod_id='author.b'")
	if _, _, err := store.OfcmMapDestination(ctx, db.SQL, uid, "lake_a"); err == nil {
		t.Fatal("two owners sharing a scene were not rejected")
	}
	exec("UPDATE ofcm_mod_install SET enabled=0 WHERE mod_id='author.b'")
	if _, ok, err := store.OfcmMapDestination(ctx, db.SQL, uid, "lake_a"); err != nil || !ok {
		t.Fatalf("disabled owner leaked: %v", err)
	}
}
