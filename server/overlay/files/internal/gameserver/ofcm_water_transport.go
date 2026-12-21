package gameserver

import (
	"errors"
	"math"
	"regexp"
	"strings"
	"time"
	"unicode"
	"unicode/utf8"
)

type waterVehicle struct {
	Node, Name, Kind string
	X, Z, Yaw        float64
}
type waterTransport struct {
	Version  int
	Vehicles []waterVehicle
}

var vehicleNode = regexp.MustCompile(`^[a-zA-Z0-9_-]{1,48}$`)

func (t *waterTransport) valid(b islandRect) bool {
	if t.Version != 1 || len(t.Vehicles) == 0 || len(t.Vehicles) > 12 {
		return false
	}
	for i, v := range t.Vehicles {
		if !vehicleNode.MatchString(v.Node) || strings.TrimSpace(v.Name) == "" || utf8.RuneCountInString(v.Name) > 28 ||
			strings.ContainsAny(v.Name, "[]<>") || strings.IndexFunc(v.Name, unicode.IsControl) >= 0 ||
			(v.Kind != "atv" && v.Kind != "skiff") || v.Yaw < 0 || v.Yaw >= 360 ||
			!b.contains(islandRect{v.X, v.Z, 8, 8}) {
			return false
		}
		for _, p := range t.Vehicles[:i] {
			if p.Node == v.Node || math.Hypot(p.X-v.X, p.Z-v.Z) < 4 {
				return false
			}
		}
	}
	return true
}

// A drive/park is a short reservation on this visit only. Disconnects,
// missed replies and pack replacement cannot leave a saved rod locked.
// The RPC and hCast serialize on the same session.visitMu.
type waterDrive struct {
	node  string
	until time.Time
}

func (v ofcmVisit) driving() bool { return v.drive.node != "" && time.Now().Before(v.drive.until) }

const skiffRodLimit = 2

var errSkiffRodLimit = errors.New("water_skiff_rod_limit")
var errWaterDriving = errors.New("water_vehicle_active")

func (sess *Session) changeDrive(current ofcmVisit, result VisitResult, action, node string) (VisitResult, error) {
	if !result.Active || current.Water == nil || current.Water.Transport == nil {
		return result, errors.New("visit_unavailable")
	}
	kind := ""
	for _, v := range current.Water.Transport.Vehicles {
		if v.Node == node {
			kind = v.Kind
			break
		}
	}
	if kind == "" {
		return result, errors.New("unknown_water_vehicle")
	}
	if current.driving() && current.drive.node != node {
		return result, errWaterDriving
	}
	renewing := action == "renew"
	if renewing && (!current.driving() || current.drive.node != node) {
		return result, errors.New("water_vehicle_inactive")
	}
	if renewing {
		action = "drive"
	}
	if action == "drive" {
		if sess.Srv.waterDriveBlocked(sess.Userid, kind, current.Key, renewing) {
			return result, errors.New("retrieve_rig_first")
		}
		until := time.Now().Add(16 * time.Second)
		if p := current.services(); p != nil && len(p.TicketItemIDs) > 0 {
			expires, err := sess.useWaterTicket(current, kind, !renewing && !current.driving())
			if err != nil {
				return result, err
			}
			if expires.Before(until) {
				until = expires
			}
		}
		current.drive = waterDrive{node, until}
		result.Vehicle = node
	} else {
		current.drive = waterDrive{}
	}
	// Do not re-assign the visit (which touches rod locations).
	sess.SetState(visitSlot, current)
	return result, nil
}

func (v ofcmVisit) atHelm() bool {
	if !v.driving() || v.Water == nil || v.Water.Transport == nil {
		return false
	}
	for _, m := range v.Water.Transport.Vehicles {
		if m.Node == v.drive.node {
			return m.Kind == "skiff"
		}
	}
	return false
}

func (s *Server) busyOnWater(uid int64) bool {
	return s.waterDriveBlocked(uid, "", "", false)
}

// Both cast handlers hold visitMu from admission through rod selection.
// A heartbeat may retain two live lines during a bite, but a new cast
// needs one free slot. Do not apply this limit to unrelated visit actions.
func (sess *Session) checkOfcmCast() error {
	if err := sess.checkOfcmVisit(sess.pushCtx()); err != nil {
		return err
	}
	v := sess.ofcmVisit()
	if v.atHelm() && !sess.Srv.skiffLinesFit(sess.Userid, v.Key, 1) {
		return errSkiffRodLimit
	}
	return nil
}

func (s *Server) skiffLinesFit(uid int64, key string, count int) bool {
	for _, st := range s.fishingStatesFor(uid) {
		st.mu.Lock()
		active, loc := st.CastActive && !st.Resolved, st.Loc
		st.mu.Unlock()
		if active {
			count++
			if count > skiffRodLimit || loc != key || key == "" {
				return false
			}
		}
	}
	return true
}

// The server tracks 17/8 put-away via the current hand. A line in the water
// is not itself a reason to evict a driver. Keep the lease alive on a bite.
func (s *Server) waterDriveBlocked(uid int64, kind, key string, renewing bool) bool {
	if kind == "skiff" && renewing {
		return !s.skiffLinesFit(uid, key, 0)
	}
	rods := 0
	for _, st := range s.fishingStatesFor(uid) {
		st.mu.Lock()
		fish := st.Pending
		busy := st.pushing != nil || fish != nil || st.Hooked && !st.Resolved
		if st.CastActive && !st.Resolved {
			rods++
			racked := kind == "skiff" && rods <= skiffRodLimit && key != "" && st.Loc == key &&
				st.GearGuid != ""
			// Reconnect restores the fight but not the transient InWater flag.
			// Only a matching, already delivered fish on a released rod may
			// substitute for that flag. Never consume or re-roll the catch.
			if racked && st.pushing == nil && fish != nil && st.PushSent &&
				fish.FishGUID != "" && fish.LocLevel == key && strings.EqualFold(fish.GearGUID, st.GearGuid) &&
				(st.InWater || st.Hooked) {
				busy = false
			} else if !racked || !st.InWater {
				busy = true
			}
		}
		st.mu.Unlock()
		if busy {
			return true
		}
	}
	// Missing hand data must not count as a confirmed 17/8 put-away.
	if rods > 0 {
		if s.DB == nil {
			return true
		}
		ctx, cancel := newDBContext()
		defer cancel()
		held, known, err := s.DB.KVGet(ctx, skillHandKey(uid))
		return err != nil || !known || held != ""
	}
	return false
}

func ofcmCastError(err error) string {
	if errors.Is(err, errSkiffRodLimit) {
		return "快艇最多同时使用两根钓竿，请先收回钓组"
	}
	if errors.Is(err, errWaterDriving) {
		return "请先停车或停船，再抛竿"
	}
	return "钓场已关闭，请先返回岸边"
}
