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
		if e == nil && ((action == "drive") != (r.Vehicle == node)) {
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
	if op("park", "a") == nil || op("drive", "a") == nil || op("park", "b") != nil || s.ofcmVisit().driving() {
		t.Fatal("another vehicle affected this reservation")
	}
	if op("drive", "a") != nil {
		t.Fatal("re-entry")
	}
	stale := s.ofcmVisit()
	stale.drive.until = time.Now().Add(-time.Second)
	s.SetState(visitSlot, stale)
	if stale.driving() || op("drive", "b") != nil {
		t.Fatal("expired reservation")
	}
	s.endOfcmVisit()
	if s.ofcmVisit().driving() || op("drive", "a") == nil {
		t.Fatal("drive survived visit")
	}
}
