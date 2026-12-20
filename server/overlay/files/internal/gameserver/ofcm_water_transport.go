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
		if sess.Srv.busyOnWater(sess.Userid) {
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

func (s *Server) busyOnWater(uid int64) bool {
	for _, st := range s.fishingStatesFor(uid) {
		st.mu.Lock()
		busy := st.pushing != nil || st.Pending != nil || st.CastActive && !st.Resolved
		st.mu.Unlock()
		if busy {
			return true
		}
	}
	return false
}

func ofcmCastError(err error) string {
	if errors.Is(err, errWaterDriving) {
		return "请先停车或停船，再抛竿"
	}
	return "钓场已关闭，请先返回岸边"
}
