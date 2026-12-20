package gameserver

import (
	"context"
	"fmt"
	"strings"
	"testing"
	"time"

	"rf4server/internal/ofcmschema"
	"rf4server/internal/proto"
	"rf4server/internal/store"
)

// Exercise the public 1/12, 1/13 and 1/14 handlers with two separately
// scoped maps. No host, scene slot or visit RPC is part of this fixture.
func TestOfcmDirectDestinations(t *testing.T) {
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
	const a, b, pond = "level_test_a", "level_test_b", "level_019_american_pond"
	hash := strings.Repeat("b", 64)
	now := time.Now().Unix()
	seedTravelTestPlayer(t, db, uid, 3200)
	_, err := db.SQL.ExecContext(ctx, `INSERT INTO gw_ofcm_binding(userid,api_version,client_id,content_hash,mods_json,capabilities_json,accepted,reason,updated_at,expires_at)
    VALUES(?,'ofcm.v1','test',?,'[{"id":"sample.isles","version":"1.0.0"}]','["content.fish","content.maps"]',1,'',?,?)`, uid, hash, now, now+600)
	must(err)
	def := func(id, kind, props, data string) store.OfcmContentDefinition {
		return store.OfcmContentDefinition{ContentHash: hash, ContentID: "sample.isles." + id, ModID: "sample.isles", Kind: kind, DisplayName: id, PropertiesJSON: props, DataJSON: data}
	}
	water := func(name, loc string, tier int) store.OfcmContentDefinition {
		return def(name, "map", fmt.Sprintf(`{"travelMode":"independent","mapKey":%q,"sceneName":%q,"serverLocationKey":%q,"minLevel":"%d"}`, name, name, loc, tier), strings.Replace(waterTestMap, "{", `{"travel":{"mode":"independent"},`, 1))
	}
	must(db.SaveOfcmContentDefinitions(ctx, hash, []store.OfcmContentDefinition{
		water(a, "shoal_a", 1), water(b, b, 1), water("level_test_locked", "deep", 88),
		def("a", "fish", `{"fishKey":"a"}`, `{"minWeightG":120,"maxWeightG":480}`),
		def("b", "fish", `{"fishKey":"b"}`, `{"minWeightG":130,"maxWeightG":630}`),
	}))
	_, err = db.SQL.ExecContext(ctx, `INSERT INTO ofcm_mod_install(mod_id,version,protocol,server_hash,installed_at,updated_at)
    VALUES('sample.isles','1.0.0','ofcm.mod.v1',?,1,1)`, hash)
	must(err)
	for _, key := range []string{a, b, "level_test_locked"} {
		_, err = db.SQL.ExecContext(ctx, `INSERT INTO ofcm_map_travel VALUES('sample.isles',?,?,?,'',0)`, "sample.isles."+key, key, key)
		must(err)
	}
	login := func(expected string) *Session {
		t.Helper()
		srv := newLocationTestServer(t, db)
		sess := locationTestSession(srv, uid)
		srv.sessions[sess.ID] = sess
		raw, ok := hEnterMap(locationTestCtx(sess, proto.Args524()))
		if !ok || len(raw) == 0 {
			t.Fatalf("no locator for %q", expected)
		}
		key, _ := decodeLocator(t, srv, raw)
		if key != expected || srv.currentLevel(uid) != key {
			t.Fatalf("wrong locator %q, want %q", key, expected)
		}
		return sess
	}
	session := login(spawnLevelKey)
	assertPlace := func(key, area string) {
		t.Helper()
		// The default public channel follows the travel level, even when
		// the map uses a separate fishing location or a teleport RPC.
		raw, ok := hSocialCurrent(miscCtx(session, 24, 3, proto.Args524()))
		channel, _, err := proto.DecodeValue(raw, 0, session.Srv.Table())
		if !ok || err != nil || channel == nil || channel.TypeID != 402 {
			t.Fatalf("current channel after entering %q: %+v, err=%v", key, channel, err)
		}
		id := channel.Field(0)
		if id.StrOr() != key {
			t.Fatalf("current channel=%q, want %q", id.StrOr(), key)
		}
		loc, err := db.GetPlayerLocation(ctx, uid)
		must(err)
		if loc == nil || loc.LevelKey != key || session.Srv.currentLevel(uid) != key || session.ofcmVisit().Key != area {
			t.Fatalf("saved=%+v current=%q area=%q; expected %s/%s", loc, session.Srv.currentLevel(uid), session.ofcmVisit().Key, key, area)
		}
	}
	travel := func(level string) {
		t.Helper()
		c := travelTestCtx(session.Srv, uid, level)
		c.Sess = session
		if raw, ok := hTravel(c); !ok || len(raw) == 0 {
			t.Fatalf("travel to %s failed", level)
		}
	}
	travel(a)
	assertPlace(a, "shoal_a")
	if session.ofcmFishingLocation(a) != "shoal_a" {
		t.Fatal("roster address leaked")
	}
	if _, err := session.Srv.primaryWater(ctx, uid+1, a); err == nil {
		t.Fatal("foreign session saw a private map")
	}
	if _, err := session.Srv.primaryWater(ctx, uid, "level_test_locked"); err == nil {
		t.Fatal("ignored required level")
	}
	preview := locationTestCtx(session, proto.Args524(proto.StrVal(b)))
	preview.Sub = 12
	if raw, ok := hPlace(preview); !ok || len(raw) == 0 {
		t.Fatal("no preview")
	}
	assertPlace(a, "shoal_a")
	current := session.ofcmVisit()
	driving := current
	driving.drive = waterDrive{node: "v", until: time.Now().Add(time.Minute)}
	session.assignVisit(driving)
	if _, err := session.Srv.TeleportOfcmPlayer(ctx, uid, b, 0); err != errWaterDriving {
		t.Fatalf("driver moved: %v", err)
	}
	session.assignVisit(current)
	for _, bad := range []string{"level_test_locked", "level_unknown"} {
		if _, err := session.Srv.TeleportOfcmPlayer(ctx, uid, bad, 0); err == nil {
			t.Fatalf("teleported to %q", bad)
		}
		assertPlace(a, "shoal_a")
	}
	travel(b)
	assertPlace(b, b)
	session = login(b)
	assertPlace(b, b)
	travel(pond)
	assertPlace(pond, "")
	travel(a)
	assertPlace(a, "shoal_a")
	_, err = session.Srv.TeleportOfcmPlayer(ctx, uid, b, 1)
	must(err)
	assertPlace(b, b)
	_, err = session.Srv.TeleportOfcmPlayer(ctx, uid, "", 2)
	must(err)
	assertPlace(b, b)
	travel(spawnLevelKey)
	assertPlace(spawnLevelKey, "")
	travel(b)
	_, err = db.SQL.ExecContext(ctx, "DELETE FROM ofcm_mod_install WHERE mod_id='sample.isles'; DELETE FROM ofcm_map_travel WHERE mod_id='sample.isles'; DELETE FROM gw_ofcm_binding WHERE userid=?", uid)
	must(err)
	session = login(spawnLevelKey)
	assertPlace(spawnLevelKey, "")
	if balance := travelTestSilver(t, db, uid); balance != 3200 {
		t.Fatalf("unexpected charge: %d", balance)
	}
}
