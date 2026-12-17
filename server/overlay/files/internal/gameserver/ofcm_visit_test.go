package gameserver

import (
	"context"
	"rf4server/internal/config"
	"rf4server/internal/logging"
	"rf4server/internal/ofcmschema"
	"rf4server/internal/store"
	"testing"
	"time"
)

func TestOfcmVisitScopesLakeAndRestoresHost(t *testing.T) {
	db := openItemTestDB(t)
	ctx := context.Background()
	check := func(err error) {
		t.Helper()
		if err != nil {
			t.Fatal(err)
		}
	}
	check(ofcmschema.Apply(ctx, db.SQL))
	const uid int64 = 1000001
	const hash = "ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff"
	_, err := db.EnsureProfile(ctx, uid)
	check(err)
	now := time.Now().Unix()
	_, err = db.SQL.ExecContext(ctx, `INSERT INTO gw_ofcm_binding(userid,api_version,client_id,content_hash,mods_json,capabilities_json,accepted,reason,updated_at,expires_at)
 VALUES(?,'ofcm.v1','test',?,'[{"id":"sample.lake","version":"1.0.0"}]','["content.fish","content.maps"]',1,'',?,?)`, uid, hash, now, now+600)
	check(err)
	check(db.SaveOfcmContentDefinitions(ctx, hash, []store.OfcmContentDefinition{
		{ContentHash: hash, ContentID: "sample.lake.isle", ModID: "sample.lake", Kind: "map", DisplayName: "Isle", PropertiesJSON: `{"hostLevel":"level_001_lake","travelMode":"additive","mapKey":"demo_isle","serverLocationKey":"demo_isle"}`, DataJSON: `{"waterRects":[{"x":20,"z":20,"sx":48,"sz":48}],"fishRoster":[{"fishKey":"demo_fish","weight":1}]}`},
		{ContentHash: hash, ContentID: "sample.lake.fish", ModID: "sample.lake", Kind: "fish", DisplayName: "Glimmer", PropertiesJSON: `{"fishKey":"demo_fish"}`, DataJSON: `{"minWeightG":120,"maxWeightG":880}`},
	}))

	srv := NewServer(config.Game{}, logging.Discard(), nil)
	srv.SetDB(db)
	sess := locationTestSession(srv, uid)
	srv.sessions[sess.ID] = sess
	m, ok, err := db.ResolveOfcmContent(ctx, uid, "sample.lake.isle", "map")
	check(err)
	if !ok {
		t.Fatal("missing definition")
	}
	srv.setLevel(uid, "level_004_torfyanoe_ozero")
	if _, err = srv.VisitOfcmMap(ctx, uid, m, "enter"); err == nil {
		t.Fatal("wrong lake")
	}
	srv.setLevel(uid, spawnLevelKey)
	for _, field := range []string{`"minLevel":"50"`, `"fareSilver":"1"`} {
		invalid := m
		invalid.PropertiesJSON = "{" + field + "," + m.PropertiesJSON[1:]
		if _, err = srv.VisitOfcmMap(ctx, uid, invalid, "enter"); err == nil {
			t.Fatal("accepted route", field)
		}
	}
	st := srv.stateFor(uid)
	st.Loc, st.Spot = "loc1_02", 42
	for _, action := range []string{"enter", "enter", "status"} {
		r, err := srv.VisitOfcmMap(ctx, uid, m, action)
		check(err)
		if !r.Active || r.Level != "demo_isle" || sess.ofcmFishingLocation("loc1_02") != "demo_isle" {
			t.Fatal(r)
		}
	}
	check(sess.checkOfcmVisit(ctx))
	if srv.currentLevel(uid) != spawnLevelKey || locationTestSession(srv, uid+1).ofcmFishingLocation("loc1_02") != "loc1_02" {
		t.Fatal("visit leaked")
	}

	st.InWater, st.CastActive = true, true
	snapshot := fishingStateSnapshot(st)
	if snapshot.Loc != "loc1_02" || snapshot.Spot != 42 || snapshot.CastActive || st.Loc != "demo_isle" {
		t.Fatal("transient rod address leaked into save")
	}
	st.Pending = &RolledFish{FishGUID: "abc", LocLevel: "demo_isle"}
	if snap := fishingStateSnapshot(st); snap.Pending == nil || snap.Pending.LocLevel != "demo_isle" {
		t.Fatal("lost pending catch origin")
	}
	st.Pending = nil
	if _, err = srv.VisitOfcmMap(ctx, uid, m, "leave"); err == nil {
		t.Fatal("left with cast in water")
	}
	st.InWater, st.CastActive = false, false
	for _, action := range []string{"leave", "leave"} {
		r, err := srv.VisitOfcmMap(ctx, uid, m, action)
		check(err)
		if r.Active || r.Level != spawnLevelKey || sess.ofcmFishingLocation("loc1_02") != "loc1_02" {
			t.Fatal(r)
		}
	}
	_, err = srv.VisitOfcmMap(ctx, uid, m, "enter")
	check(err)
	replacement := m
	replacement.ContentHash = "different-pack-hash"
	res, err := srv.VisitOfcmMap(ctx, uid, replacement, "status")
	check(err)
	if res.Active || res.Level != spawnLevelKey || sess.ofcmVisit().Key != "" || st.Loc != "loc1_02" || st.Spot != 42 {
		t.Fatal("replacement pack adopted an old visit", res)
	}
	_, err = srv.VisitOfcmMap(ctx, uid, m, "enter")
	check(err)
	_, err = db.SQL.ExecContext(ctx, "UPDATE gw_ofcm_binding SET accepted=0 WHERE userid=?", uid)
	check(err)
	if sess.checkOfcmVisit(ctx) == nil || sess.ofcmFishingLocation("loc1_02") != "loc1_02" {
		t.Fatal("lost binding retained visit")
	}
	if st.Loc != "loc1_02" || st.Spot != 42 || st.visitOrigin != nil {
		t.Fatal("old shore lost")
	}
}
