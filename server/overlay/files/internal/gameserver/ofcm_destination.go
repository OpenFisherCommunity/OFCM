package gameserver

import (
	"context"
	"encoding/json"
	"errors"
	"math"
	"strconv"
	"strings"
	"time"

	"rf4server/internal/proto"
	"rf4server/internal/store"
)

// The level key lives in the profile. A different river may share rendering
// APIs but never its identity, access checks, forecast or catch roster.
type waterRoute struct {
	Mode     string `json:"travelMode"`
	Host     string `json:"hostLevel"`
	Key      string `json:"mapKey"`
	Scene    string `json:"sceneName"`
	Location string `json:"serverLocationKey"`
	MinLevel string `json:"minLevel"`
	Fare     string `json:"fareSilver"`
}

func (r waterRoute) valid() bool {
	if r.Key == "" || strings.TrimSpace(r.Key) != r.Key || validLevelKey(r.Key) || r.Location == "" || r.Location != strings.TrimSpace(r.Location) || validLevelKey(r.Location) {
		return false
	}
	switch r.Mode {
	case "additive":
		return r.Key == r.Location && validLevelKey(r.Host)
	case "independent":
		return (r.Scene == "" || r.Scene == r.Key) && strings.HasPrefix(r.Key, "level_") && len(r.Key) > 6 && len(r.Key) <= 96 && strings.IndexFunc(r.Key, func(c rune) bool {
			return !(c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '_' || c == '-')
		}) < 0
	}
	return false
}

func (s *Server) resolveWater(ctx context.Context, uid int64, key string) (store.OfcmContentMatch, waterRoute, bool, error) {
	m, ok, err := s.DB.ResolveOfcmMapKey(ctx, uid, key)
	var route waterRoute
	if !ok || err != nil {
		return m, route, false, err
	}
	if json.Unmarshal([]byte(m.PropertiesJSON), &route) != nil || route.Mode != "independent" || route.Key != key || !route.valid() {
		return m, route, false, errors.New("invalid_water_destination")
	}
	return m, route, true, nil
}

// Do not register definitions in the process-wide stock map table.
func (s *Server) primaryWater(ctx context.Context, uid int64, key string) (ofcmVisit, error) {
	if validLevelKey(key) {
		return ofcmVisit{}, nil
	}
	m, r, ok, err := s.resolveWater(ctx, uid, key)
	if err != nil {
		return ofcmVisit{}, err
	}
	if !ok {
		return ofcmVisit{}, errWaterNotBound
	}
	if err := s.checkWaterRoute(ctx, uid, m, r); err != nil {
		return ofcmVisit{}, err
	}
	w, err := readIslandWater(m.DataJSON)
	if err != nil {
		return ofcmVisit{}, err
	}
	if err = s.verifyWaterServices(ctx, uid, m, w.Services, r.Location); err != nil {
		return ofcmVisit{}, err
	}
	if err = w.bindSpecies(ctx, s.DB, uid, m); err != nil {
		return ofcmVisit{}, err
	}
	w, err = w.withPlacements(ctx, s.DB, uid, m)
	if err != nil {
		return ofcmVisit{}, err
	}
	return ofcmVisit{Mod: m.ModID, ID: m.ContentID, Key: r.Location, Level: r.Key, Hash: m.ContentHash, Water: w}, nil
}

func (s *Server) checkWaterRoute(ctx context.Context, uid int64, m store.OfcmContentMatch, r waterRoute) error {
	if r.Fare != "" && r.Fare != "0" {
		return errors.New("visit_requires_free_route")
	}
	if r.MinLevel != "" {
		n, err := strconv.Atoi(r.MinLevel)
		if err != nil || n < 1 || n > 100 {
			return errors.New("invalid_visit_level")
		}
		var level int
		if err = s.DB.SQL.QueryRowContext(ctx, "SELECT level FROM profile WHERE uid=?", uid).Scan(&level); err != nil {
			return err
		}
		if level < n {
			return errors.New("visit_level_required")
		}
	}
	if !s.DB.OfcmMapRosterExists(ctx, uid, r.Location) {
		return errors.New("empty_visit_roster")
	}
	if rects, ok, err := s.DB.OfcmWaterRects(ctx, uid, r.Location); err != nil || !ok || len(rects) == 0 {
		return errors.New("missing_visit_water")
	}
	return nil
}

func (v ofcmVisit) levelKey() string {
	if v.Level != "" {
		return v.Level
	}
	return v.Host
}

// Encode the water's own schedule using the same 205 schema as stock
// destinations. No borrowed location, ticket fields or foreign weather.
func (s *Server) waterTree(uid int64, key string, now int64) (*irNode, error) {
	ctx, cancel := newDBContext()
	defer cancel()
	v, err := s.primaryWater(ctx, uid, key)
	if err != nil {
		return nil, err
	}
	if v.Water == nil {
		return nil, errors.New("missing_primary_water")
	}
	c := v.Water.Climate
	sample := func(t int64) (fishingWeatherHour, int) {
		if c == nil || len(c.hours) == 0 {
			return fishingWeatherHour{airTemp: 18, cloud: 0.2, wind: 2, waterCategory: 2}, 0
		}
		n := int64(len(c.hours))
		i := (t%n + n) % n
		return c.hours[i], c.directions[i]
	}
	number := func(tag string, value int64) irField {
		return irField{F: tag, V: json.RawMessage(strconv.FormatInt(value, 10))}
	}
	integer := func(n int64) irField { return number("u32", n) }
	small := func(n int) irField { return number("byte", int64(n)) }
	fl := func(n float64) irField { return integer(int64(math.Float32bits(float32(n)))) }
	sub := func(n irNode) irField { return irField{F: "val", Sub: &n} }
	obj := func(id uint32, class string, fields ...irField) irNode {
		return irNode{T: "obj", Class: class, TypeID: &id, Fields: fields}
	}
	day, hour := worldDayAndHour(now)
	hours := irNode{T: "args", Code: proto.S("98")}
	for i := int64(0); i < 24; i++ {
		t := day*24 + hour + i
		h, dir := sample(t)
		hours.Items = append(hours.Items, obj(201, hourPlanClass, integer(t/24), integer(t%24), fl(h.airTemp), fl(h.cloud), fl(h.rain), fl(h.thunder), fl(h.wind*3.6), small(dir), fl(h.fog), small(h.waterCategory)))
	}

	days := irNode{T: "args", Code: proto.S("101")}
	for d := day; d < day+8; d++ {
		h, _ := sample(d*24 + 12)
		temp, wind, sky := h.airTemp, h.wind, h.kind()
		for i := int64(0); i < 24; i++ {
			t, _ := sample(d*24 + i)
			temp = max(temp, t.airTemp)
			wind = max(wind, t.wind)
			sky = max(sky, t.kind())
		}
		days.Items = append(days.Items, obj(204, forecastClass, integer(d), small(sky), fl(temp), fl(wind*3.6), small(h.waterCategory)))
	}
	raw, _ := json.Marshal(key)
	dob := obj(205, "dobfogbcggd", irField{F: "str", V: raw}, small(0), sub(obj(202, "kcpjalejcog", sub(hours))), sub(obj(203, "paboeegkcmj", sub(days))), number("opt", 0), integer(0))
	return &dob, nil
}

// An installed pack can be indexed before the gateway has published this
// player's content and numeric bindings. Do not mistake that for removal.
// Never hold a SQL cursor, profile transaction or the session travel mutex
// while waiting for the separate handshake.
func (s *Server) restoreWater(ctx context.Context, uid int64, key string) (bool, error) {
	if validLevelKey(key) {
		return true, nil
	}
	installed, err := s.DB.OfcmDestinationInstalled(ctx, key)
	if err != nil {
		return false, err
	}
	if !installed {
		_, err = s.primaryWater(ctx, uid, key)
		if errors.Is(err, errWaterNotBound) {
			return false, nil
		}
		return err == nil, err
	}
	wait, cancel := context.WithTimeout(ctx, 6*time.Second)
	defer cancel()
	delay := 20 * time.Millisecond
	for {
		_, err = s.primaryWater(wait, uid, key)
		if err == nil {
			return true, nil
		}
		if !errors.Is(err, errWaterNotBound) && !errors.Is(err, errWaterCatalogPending) {
			return false, err
		}
		select {
		case <-wait.Done():
			return false, err
		case <-time.After(delay):
			delay = min(delay*2, 250*time.Millisecond)
		}
	}
}

var errWaterNotBound = errors.New("water_destination_unavailable")
var errWaterCatalogPending = errors.New("water_catalog_pending")

type destinationSettlement struct {
	charged, refunded bool
	aborted           *store.Competition
}

// commitDestination is shared by normal travel, profile restore and the
// capability-gated teleport bridge. A failed lookup or settlement retains the
// previous map and its active fishing area. Publish only after the SQL commit.
func (sess *Session) commitDestination(ctx context.Context, level, scene string, spot int64, charge bool) (destinationSettlement, error) {
	sess.visitMu.Lock()
	defer sess.visitMu.Unlock()

	srv, uid := sess.Srv, sess.Userid
	var next ofcmVisit
	if !validLevelKey(level) {
		route, ok, err := srv.mapDestination(uid, level)
		if err != nil {
			return destinationSettlement{}, err
		}
		if !ok {
			return destinationSettlement{}, errWaterNotBound
		}
		if route.TemplateKey == "" {
			next, err = srv.primaryWater(ctx, uid, level)
			if err != nil {
				return destinationSettlement{}, err
			}
		}
	}
	if current := sess.ofcmVisit(); current.Key != "" || next.Key != "" {
		if current.driving() {
			return destinationSettlement{}, errWaterDriving
		}
		if srv.busyOnWater(uid) {
			return destinationSettlement{}, errFishingInProgress
		}
		if !srv.currentSession(sess) {
			return destinationSettlement{}, errors.New("water_session_replaced")
		}
	}
	before := srv.currentLevel(uid)
	result, err := settleDestinationTx(ctx, srv, uid, level, scene, spot, charge, next)
	if err != nil {
		return destinationSettlement{}, err
	}

	sess.enterDestination(before, level)
	if next.Key != "" {
		sess.assignVisit(next)
	} else {
		sess.endOfcmVisit()
	}
	return result, nil
}

// Publish the channel marker together with the location, including on RPC
// teleports and temporary spawn while the saved destination is unavailable.
func (sess *Session) enterDestination(before, level string) {
	sess.Srv.moveLocationMember(sess.Userid, before, level)
	sess.SetState("chat.entered", level)
}

var errFishingInProgress = errors.New("water_fishing_in_progress")

func (srv *Server) currentSession(sess *Session) bool {
	srv.mu.Lock()
	defer srv.mu.Unlock()
	return srv.sessions[sess.ID] == sess && !sess.Closed()
}
