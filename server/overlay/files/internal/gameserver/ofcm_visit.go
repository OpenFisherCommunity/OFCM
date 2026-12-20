package gameserver

import (
	"context"
	"encoding/json"
	"errors"
	"fmt"

	"rf4server/internal/store"
)

// Additive visits use Host. Primary waters own Level; Key is the fishing location.
const visitSlot = "ofcm.map.visit"

type ofcmVisit struct {
	drive                           waterDrive
	Mod, ID, Key, Host, Level, Hash string
	Water                           *islandWater
}

type ofcmRodOrigin struct {
	loc  string
	spot uint64
}

// Caller holds the rod lock. Travel does not change the durable address
// of a rod. A recovered catch still has its own, independent LocLevel.
func (st *FishState) ofcmSetFishingArea(v ofcmVisit) {
	if v.Key == "" {
		if home := st.visitOrigin; home != nil {
			st.Loc, st.Spot = home.loc, home.spot
			st.visitOrigin = nil
			st.HasCastPos, st.HasPos = false, false
		}
		return
	}
	if st.visitOrigin == nil {
		st.visitOrigin = &ofcmRodOrigin{st.Loc, st.Spot}
		st.HasCastPos, st.HasPos = false, false
	}
	st.Loc = v.Key
}

func (s *Session) assignVisit(v ofcmVisit) bool {
	// Serialize publication with session replacement. A delayed disconnect or RPC
	// for the previous session must not remove or overwrite a newer visit.
	srv := s.Srv
	srv.mu.Lock()
	if srv.sessions[s.ID] != s || s.Closed() {
		srv.mu.Unlock()
		return false
	}
	s.SetState(visitSlot, v)
	if v.Water != nil {
		srv.ofcmWaters.Store(s.Userid, s)
		if s.Closed() {
			srv.ofcmWaters.CompareAndDelete(s.Userid, s)
		}
	} else {
		srv.ofcmWaters.CompareAndDelete(s.Userid, s)
	}
	srv.mu.Unlock()
	for _, st := range s.Srv.fishingStatesFor(s.Userid) {
		st.mu.Lock()
		st.ofcmSetFishingArea(v)
		st.mu.Unlock()
	}
	return true
}

type VisitResult struct {
	Vehicle string `json:"vehicle,omitempty"`
	MapID   string `json:"mapId"`
	Level   string `json:"level"`
	Active  bool   `json:"active"`
}

func (s *Session) ofcmVisit() ofcmVisit {
	if s == nil {
		return ofcmVisit{}
	}
	v, _ := s.GetState(visitSlot)
	m, _ := v.(ofcmVisit)
	return m
}

func (s *Session) endOfcmVisit() {
	if s.ofcmVisit().Key != "" {
		s.assignVisit(ofcmVisit{})
	}
}

func (s *Session) ofcmFishingLocation(native string) string {
	if key := s.ofcmVisit().Key; key != "" {
		return key
	}
	return native
}

func (s *Session) checkOfcmVisit(ctx context.Context) error {
	v := s.ofcmVisit()
	if v.Key == "" {
		return nil
	}
	match, ok, err := s.Srv.DB.ResolveOfcmContent(ctx, s.Userid, v.ID, "map")
	if err != nil {
		return err
	}
	if !ok || match.ContentHash != v.Hash || match.ModID != v.Mod || s.Srv.currentLevel(s.Userid) != v.levelKey() {
		s.endOfcmVisit()
		return errors.New("visit_unavailable")
	}
	if v.Water != nil {
		water, err := v.Water.withPlacements(ctx, s.Srv.DB, s.Userid, match)
		if err != nil {
			return err
		}
		if water != v.Water {
			v.Water = water
			s.SetState(visitSlot, v)
		}
		for key, p := range v.Water.profiles {
			if p.ModID == v.Mod {
				continue
			}
			active, ok, err := s.Srv.DB.OfcmFishProfile(ctx, s.Userid, key)
			if err != nil {
				return err
			}
			if !ok || active.ModID != p.ModID || active.ContentHash != p.ContentHash || active.PropertiesJSON != p.PropertiesJSON {
				s.endOfcmVisit()
				return fmt.Errorf("map_fish_provider_unavailable:%s:%s", p.ModID, key)
			}
		}
	}
	if v.driving() && !v.atHelm() {
		return errWaterDriving
	}
	return nil
}

// VisitOfcmMap is called after ResolveOfcmContent has checked ownership.
// Repeating the same enter or leave is safe even when an RPC reply was lost.
func (s *Server) VisitOfcmMap(ctx context.Context, uid int64, m store.OfcmContentMatch, action string, vehicle ...string) (VisitResult, error) {
	var dst waterRoute
	result := VisitResult{MapID: m.ContentID}
	if json.Unmarshal([]byte(m.PropertiesJSON), &dst) != nil || !dst.valid() {
		return result, errors.New("invalid_visit_definition")
	}
	sess := s.liveSessionByUID(uid)
	if sess == nil {
		return result, errors.New("session_not_found")
	}
	sess.visitMu.Lock()
	defer sess.visitMu.Unlock()
	current := sess.ofcmVisit()
	result.Level = s.currentLevel(uid)
	// A reconnect or a replacement pack must not inherit a stale visit.
	// The native shore may also have changed while the selector was open.
	if current.Key != "" && (current.levelKey() != result.Level ||
		(current.ID == m.ContentID && (current.Mod != m.ModID || current.Hash != m.ContentHash))) {
		sess.endOfcmVisit()
		current = ofcmVisit{}
	}
	result.Active = current.ID == m.ContentID && current.Mod == m.ModID && current.Hash == m.ContentHash
	if result.Active {
		result.Level = current.Key
	}
	if action == "drive" || action == "renew" || action == "park" {
		if len(vehicle) != 1 {
			return result, errors.New("unknown_water_vehicle")
		}
		return sess.changeDrive(current, result, action, vehicle[0])
	}
	if action == "status" || (action == "leave" && !result.Active) || (action == "enter" && result.Active) {
		return result, nil
	}
	// Primary map changes are committed exclusively by the native travel transaction.
	if dst.Mode == "independent" {
		return result, errors.New("use_native_travel")
	}
	if action != "leave" && action != "enter" {
		return result, errors.New("invalid_visit_action")
	}
	if current.Key != "" && !result.Active {
		return result, errors.New("visit_already_active")
	}
	if s.busyOnWater(uid) {
		return result, errors.New("retrieve_rig_first")
	}
	if action == "leave" {
		sess.endOfcmVisit()
		result.Level = s.currentLevel(uid)
		result.Active = false
		return result, nil
	}
	if result.Level != dst.Host {
		return result, fmt.Errorf("visit_requires_host:%s", dst.Host)
	}
	if err := s.checkWaterRoute(ctx, uid, m, dst); err != nil {
		return result, err
	}
	if !sess.assignVisit(ofcmVisit{Mod: m.ModID, ID: m.ContentID, Key: dst.Location, Host: dst.Host, Hash: m.ContentHash}) {
		return result, errors.New("session_not_found")
	}
	result.Level = dst.Location
	result.Active = true
	return result, nil
}
