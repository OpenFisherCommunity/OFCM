package gameserver

import (
	"testing"
	"time"

	"rf4server/internal/config"
	"rf4server/internal/logging"
)

func TestWaterDrive(t *testing.T) {
	srv := NewServer(config.Game{}, logging.Discard(), nil)
	s := locationTestSession(srv, 101)
	srv.sessions[s.ID] = s
	f := &waterTransport{Version: 1, Vehicles: []waterVehicle{
		{Name: "甲", Node: "a", Kind: "atv", X: 8},
		{Name: "乙", Node: "b", Kind: "skiff", Z: 8},
	}}
	b := islandRect{0, 0, 32, 32}
	if !f.valid(b) {
		t.Fatal("valid fleet rejected")
	}
	for _, bad := range []waterVehicle{
		{Name: "新", Node: "c", Kind: "skiff", X: 10},
		{Name: "新", Node: "a", Kind: "atv", Z: -6},
		{Name: "新", Node: "c", Kind: "ship", Z: -6},
		{Name: "新", Node: "c", Kind: "skiff", Z: -14},
	} {
		f.Vehicles = append(f.Vehicles, bad)
		if f.valid(b) {
			t.Fatal("bad vehicle accepted", bad)
		}
		f.Vehicles = f.Vehicles[:2]
	}
	s.assignVisit(ofcmVisit{Key: "water", Water: &islandWater{Transport: f}})
	st := srv.stateFor(101)
	op := func(action, node string) error {
		r, e := s.changeDrive(s.ofcmVisit(), VisitResult{Active: true}, action, node)
		if e == nil && ((action == "drive" || action == "renew") != (r.Vehicle == node)) {
			t.Fatal("bad drive receipt", r)
		}
		return e
	}
	st.Pending = &RolledFish{FishGUID: "waiting"}
	if op("drive", "a") == nil {
		t.Fatal("moved with pending catch")
	}
	st.Pending = nil
	st.CastActive = true
	if op("drive", "a") == nil {
		t.Fatal("moved with cast in the water")
	}
	st.CastActive = false
	if op("drive", "unknown") == nil || op("drive", "b") != nil || op("drive", "b") != nil || !s.ofcmVisit().driving() {
		t.Fatal("admission/renewal")
	}
	if op("renew", "b") != nil || op("renew", "a") == nil {
		t.Fatal("renewal must match the driver")
	}
	if op("park", "a") == nil || op("drive", "a") == nil || op("park", "b") != nil || s.ofcmVisit().driving() {
		t.Fatal("another vehicle affected this reservation")
	}
	if op("drive", "a") != nil {
		t.Fatal("re-entry")
	}
	stale := s.ofcmVisit()
	stale.drive.until = time.Now().Add(-time.Second)
	s.SetState(visitSlot, stale)
	if stale.driving() || op("renew", "a") == nil || op("drive", "b") != nil {
		t.Fatal("expired reservation")
	}
	s.endOfcmVisit()
	if s.ofcmVisit().driving() || op("drive", "a") == nil {
		t.Fatal("drive survived visit")
	}
}

func TestWaterDriveReleasedCatch(t *testing.T) {
	const uid int64 = 101
	db := openItemTestDB(t)
	srv := newLocationTestServer(t, db)
	sess := locationTestSession(srv, uid)
	srv.sessions[sess.ID] = sess
	fleet := &waterTransport{Version: 1, Vehicles: []waterVehicle{{Node: "boat", Kind: "skiff"}, {Node: "bike", Kind: "atv"}}}
	sess.assignVisit(ofcmVisit{Key: "lake", Water: &islandWater{Transport: fleet}})
	rod := srv.fishingStateForRod(uid, "rod1")
	fish := &RolledFish{FishGUID: "catch", GearGUID: "rod1", LocLevel: "lake"}
	rod.Loc, rod.CastActive, rod.InWater, rod.Hooked, rod.PushSent, rod.Pending = "lake", true, false, true, true, fish
	check := func(label string, wantBlocked bool) {
		t.Helper()
		if got := srv.waterDriveBlocked(uid, "skiff", "lake", false); got != wantBlocked {
			t.Fatalf("%s: blocked=%v", label, got)
		}
		if rod.Pending != fish || rod.Resolved {
			t.Fatal("changed pending catch")
		}
	}
	check("no hand record", true)
	srv.saveSkillHand(uid, "rod1")
	check("still held", true)
	srv.saveSkillHand(uid, "")
	check("restored fight after 17/8", false)
	if !srv.waterDriveBlocked(uid, "atv", "lake", false) || !srv.busyOnWater(uid) {
		t.Fatal("non-boat check weakened")
	}
	rod.pushing = fish
	check("push in flight", true)
	rod.pushing = nil
	fish.LocLevel = "elsewhere"
	check("fish from another water", true)
	fish.LocLevel = "lake"
	fish.GearGUID = "rod2"
	check("fish from another rod", true)
	fish.GearGUID = "rod1"
	rod.Hooked = false
	check("unconfirmed cast", true)
	rod.InWater = true
	check("live bite", false)
	rod.Hooked = true
	rod.PushSent = false
	check("fish not delivered", true)
	rod.PushSent = true
	second := srv.fishingStateForRod(uid, "rod2")
	second.Loc, second.CastActive, second.InWater = "lake", true, true
	check("two sockets", false)
	third := srv.fishingStateForRod(uid, "rod3")
	third.Loc, third.CastActive, third.InWater = "lake", true, true
	check("three rods", true)
	third.CastActive = false
	if _, err := sess.changeDrive(sess.ofcmVisit(), VisitResult{Active: true}, "drive", "boat"); err != nil {
		t.Fatal(err)
	}
	if _, err := sess.changeDrive(sess.ofcmVisit(), VisitResult{Active: true}, "renew", "boat"); err != nil {
		t.Fatal("a bite must not evict the skipper", err)
	}
	third.CastActive = true
	if _, err := sess.changeDrive(sess.ofcmVisit(), VisitResult{Active: true}, "renew", "boat"); err == nil {
		t.Fatal("renewed with three active rods")
	}
	third.CastActive = false
	second.Loc = "elsewhere"
	if _, err := sess.changeDrive(sess.ofcmVisit(), VisitResult{Active: true}, "renew", "boat"); err == nil {
		t.Fatal("renewed with a line from another water")
	}
	second.Loc = "lake"
	if !sess.ofcmVisit().atHelm() || rod.Pending != fish || !rod.Hooked || rod.Resolved {
		t.Fatal("boarding lost the fight")
	}
}

func TestWaterDriveNeedsReleasedRod(t *testing.T) {
	const uid int64 = 103
	srv := newLocationTestServer(t, openItemTestDB(t))
	rod := srv.fishingStateForRod(uid, "rod1")
	rod.Loc, rod.CastActive, rod.InWater = "lake", true, true
	blocked := func() bool { return srv.waterDriveBlocked(uid, "skiff", "lake", false) }
	if !blocked() {
		t.Fatal("missing hand record accepted")
	}
	srv.saveSkillHand(uid, "rod1")
	if !blocked() {
		t.Fatal("held rod accepted")
	}
	srv.saveSkillHand(uid, "rod2")
	if !blocked() {
		t.Fatal("another held rod accepted")
	}
	srv.saveSkillHand(uid, "")
	if blocked() {
		t.Fatal("released line should permit boarding")
	}
	rod.Loc = "other"
	if !blocked() {
		t.Fatal("line in another water accepted")
	}
}
