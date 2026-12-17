package gameserver

import (
	"rf4server/internal/config"
	"rf4server/internal/logging"
	"rf4server/internal/store"
	"strings"
	"testing"
)

const waterTestMap = `{"spawn":{"position":[4,1,1]},"waterRects":[{"x":0,"z":0,"sx":20,"sz":10}],
"fishRoster":[{"fishKey":"a","weight":1},{"fishKey":"b","weight":2}],
"waterRuntime":{"version":1,"islands":[{"x":-4,"z":2,"radius":1}],
"dryRects":[{"x":4,"z":1,"sx":2,"sz":2}],
"zones":[{"id":"shelf","x":-5,"z":0,"sx":10,"sz":10,"depthM":2,"weights":{"a":2,"b":0.5}},
{"id":"drop","x":5,"z":0,"sx":10,"sz":10,"depthM":5,"weights":{"b":1.5}}]}}`

func TestIslandHabitat(t *testing.T) {
	w, err := readIslandWater(waterTestMap)
	if err != nil {
		t.Fatal(err)
	}
	rows := w.rows()
	rows[0].Catches = 100
	if fresh := w.rows(); len(fresh) != 2 || fresh[0].Catches != 1 {
		t.Fatal("roster mutated across casts")
	}
	for _, p := range [][2]float64{{-4, 2}, {-3, 2}, {4, 1}, {5, 2}, {11, 0}, {0, 5.01}} {
		if w.at(p[0], p[1]) != nil {
			t.Fatal("land or off-map had fish", p)
		}
	}
	if w.at(0, 0).ID != "shelf" || w.at(10, 5).ID != "drop" {
		t.Fatal("shared or outer edge")
	}
	keys := []string{"a", "b", "c"}
	weights := []float64{4, 6, 100}
	c := fishRollContext{x: -1, z: 1, hasPos: true}
	a, b := w.candidates(c, keys, weights)
	if len(a) != 2 || b[0] != 8 || b[1] != 3 {
		t.Fatal("shelf", a, b)
	}
	c.x = 8
	a, b = w.candidates(c, keys, weights)
	if len(a) != 1 || a[0] != "b" || b[0] != 9 || weights[0] != 4 || weights[1] != 6 {
		t.Fatal("cross-cast contamination", a, b)
	}
	c.playerPosOnly = true
	if a, _ = w.candidates(c, keys, weights); len(a) > 0 {
		t.Fatal("player is not bait")
	}
}

// A deliberately asymmetric 2x2 heightmap distinguishes triangle sampling
// from averaging all four corners. Opposite corners have dry land and water.
func TestIslandTerrainSamples(t *testing.T) {
	g := &islandGrid{X: 10, Z: -4, Width: 2, Height: 2, Step: 2,
		DepthCM: []byte{156, 255, 100, 0, 200, 0, 144, 1}} // -1,1,2,4
	box := islandRect{11, -3, 2, 2}
	if !g.covers(box) || g.covers(islandRect{11, -3, 3, 2}) {
		t.Fatal("grid extent")
	}
	w := islandWater{bounds: box, Grid: g, Zones: []islandHabitat{{islandRect: box, ID: "bay", DepthM: 9}}}
	if w.at(10, -4) != nil || w.depth(12, -2) != 4 || w.depth(11, -3) != 1.5 || w.depth(11.5, -3.5) != 1.25 || w.depth(10.5, -2.5) != 1.75 {
		t.Fatal("signed shore or terrain interpolation", w.depth(11, -3))
	}
	g.DepthCM = g.DepthCM[:7]
	if g.covers(box) {
		t.Fatal("truncated depth grid")
	}
}
func TestIslandDefinition(t *testing.T) {
	for _, pair := range [][2]string{
		{"\"depthM\":2", "\"depthM\":0"}, {"\"a\":2", "\"x\":2"}, {"\"drop\"", "\"shelf\""},
		{"\"x\":5", "\"x\":4"}, {"\"sx\":10", "\"sx\":8"}, {"\"radius\":1", "\"radius\":-1"},
		{"\"version\":1", "\"version\":2"}, {"[4,1,1]", "[14,1,1]"},
	} {
		if _, err := readIslandWater(strings.Replace(waterTestMap, pair[0], pair[1], 1)); err == nil {
			t.Fatal("accepted invalid habitat", pair)
		}
	}
}

func TestIslandReconnect(t *testing.T) {
	srv := NewServer(config.Game{}, logging.Discard(), nil)
	first := locationTestSession(srv, 101)
	srv.sessions[first.ID] = first
	one := &islandWater{}
	if !first.assignVisit(ofcmVisit{Key: "one", Water: one}) || srv.ofcmWaterFor(101, "one") != one {
		t.Fatal("first visit")
	}
	next := locationTestSession(srv, 101)
	srv.sessions[first.ID] = next
	two := &islandWater{}
	if !next.assignVisit(ofcmVisit{Key: "two", Water: two}) {
		t.Fatal("second visit")
	}
	first.endOfcmVisit()
	if first.assignVisit(ofcmVisit{Key: "late", Water: one}) || srv.ofcmWaterFor(101, "two") != two || srv.ofcmWaterFor(101, "one") != nil || srv.ofcmWaterFor(102, "two") != nil {
		t.Fatal("visit leaked across sessions")
	}
	next.endOfcmVisit()
	if srv.ofcmWaterFor(101, "two") != nil {
		t.Fatal("retained session")
	}
}

// A shared roll cache and the same native host do not imply a shared fishery.
func TestIslandParallelWaters(t *testing.T) {
	srv := NewServer(config.Game{}, logging.Discard(), nil)
	visit := func(uid int64, key, body string) *Session {
		t.Helper()
		area, e := readIslandWater(body)
		if e != nil {
			t.Fatal(e)
		}
		sess := locationTestSession(srv, uid)
		if uid == 202 {
			sess.ID = 2
		}
		srv.sessions[sess.ID] = sess
		if !sess.assignVisit(ofcmVisit{Host: spawnLevelKey, Key: key, Water: area}) {
			t.Fatal("visit not accepted")
		}
		return sess
	}
	a := visit(101, "bay", waterTestMap)
	b := visit(202, "river", `{"spawn":{"position":[20,1,30]},"waterRects":[{"x":20,"z":30,"sx":20,"sz":10}],
        "fishRoster":[{"fishKey":"c","weight":1}],
        "waterRuntime":{"version":1,"zones":[{"id":"stream","x":20,"z":30,"sx":20,"sz":10,"depthM":3,"weights":{"c":1}}]}}`)
	bay, river := srv.ofcmWaterFor(101, "bay"), srv.ofcmWaterFor(202, "river")
	if bay == nil || river == nil || srv.ofcmWaterFor(101, "river") != nil || srv.ofcmWaterFor(202, "bay") != nil {
		t.Fatal("mixed leases")
	}
	if bay.depth(6, 0) != 5 || river.depth(6, 0) != 0 || river.depth(20, 30) != 3 || bay.depth(20, 30) != 0 {
		t.Fatal("mixed bathymetry")
	}
	cache := newFishingRollCache()
	// Stale aggregate data may exist under the same key as the current trip.
	cache.rosters["bay"] = []*store.FishRosterRow{{FishKey: "old", Catches: 100}}
	cache.statLocs["river"] = spawnLevelKey
	check := func(uid int64, level, first string, count int) {
		t.Helper()
		c := fishRollContext{uid: uid, loc: level, cache: cache}
		rows, e := srv.cachedLocRoster(t.Context(), c, level)
		if e != nil || len(rows) != count || rows[0].FishKey != first || srv.cachedResolveStatLoc(t.Context(), c, level) != level {
			t.Fatal("stale or crossed roster", level, e)
		}
		rows[0].FishKey = "mutated"
	}
	check(101, "bay", "a", 2)
	check(202, "river", "c", 1)
	check(101, "bay", "a", 2)
	a.endOfcmVisit()
	if srv.ofcmWaterFor(101, "bay") != nil || srv.ofcmWaterFor(202, "river") != river {
		t.Fatal("affected other visit")
	}
	if !a.assignVisit(b.ofcmVisit()) {
		t.Fatal("cannot revisit")
	}
	b.endOfcmVisit()
	check(101, "river", "c", 1)
	a.endOfcmVisit()
}
