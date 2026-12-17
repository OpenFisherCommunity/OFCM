package gameserver

import (
	"context"
	"math"
	"strings"
	"testing"
	"time"

	"rf4server/internal/ofcmschema"
	"rf4server/internal/store"
)

func TestWaterEcologyCycleAndShelf(t *testing.T) {
	const profile = `"habitat":{"source":"native","depthM":[1,3],"activity":[2,1,1,3,1,1],"rainFactor":2}`
	data := strings.ReplaceAll(waterTestMap, `"fishKey":`, profile+`,"fishKey":`)
	w, err := readIslandWater(data)
	if err != nil {
		t.Fatal(err)
	}
	w.Climate = &waterClimate{hours: make([]fishingWeatherHour, 24)}
	w.Climate.hours[22].rain = .5
	query := func(x float64, hour int64) float64 {
		c := fishRollContext{hasPos: true, x: x, z: 1, now: time.Unix(worldDayEpochUnix+hour*int64(realSecPerGameHour), 0)}
		ids, wt := w.candidates(c, []string{"b"}, []float64{1})
		if len(ids) != 1 {
			t.Fatal("lost roster")
		}
		return wt[0]
	}
	// At 22:00 the nocturnal rise is halfway through, in half-strength rain.
	for _, pair := range [][2]float64{
		{query(-2, 22), .5 * 1.5 * 1.5}, {query(-2, -2), .5 * 1.5 * 1.5},
		{query(-2, 24), 1}, {query(-2, 12), 1.5}, {query(6, 12), 1.5 * 3 * (.12 + .88/5)},
	} {
		if math.Abs(pair[0]-pair[1]) > 1e-6 {
			t.Errorf("got %g want %g", pair[0], pair[1])
		}
	}
	for _, change := range [][2]string{{"native", "shore"}, {profile + ",", ""}, {"[1,3]", "[3,1]"}, {"[2,1,1,3,1,1]", "[1,1,1]"},
		{`"rainFactor":2`, `"rainFactor":-1`}, {`"a":2,`, ""}} {
		if _, e := readIslandWater(strings.Replace(data, change[0], change[1], 1)); e == nil {
			t.Errorf("accepted %v", change)
		}
	}
}

// A narrow blue band exposes both the traditional 1.15x overshoot and
// inspection returning chances for fish impossible under the current gear.
func TestIndependentDeclaredFishDietAndWeightLaw(t *testing.T) {
	srv, db := newDetachTestServer(t)
	sess := locationTestSession(srv, 43)
	srv.sessions[sess.ID] = sess
	w, err := readIslandWater(waterTestMap)
	if err != nil {
		t.Fatal(err)
	}
	const key = "b"
	p := store.OfcmFishProfile{MinWeightG: 90, MaxWeightG: 650, TrophyWeightG: 150, TrophyLineG: 420, SuperTrophyLineG: 640,
		DataJSON: `{"baits":["maggot","sample.lure"]}`, PropertiesJSON: `{"baits":"worm"}`}
	w.profiles = map[string]store.OfcmFishProfile{key: p}
	w.habitats = map[string]fishHabitat{key: {Source: "pack", DepthM: []float64{0, 15}, Activity: []float64{1, 1, 1, 1, 1, 1}, RainFactor: 1}}
	w.diets = map[string][]string{key: declaredBaits(p)}
	if !sess.assignVisit(ofcmVisit{Key: "test", Water: w}) {
		t.Fatal("visit")
	}
	defer sess.endOfcmVisit()
	c := fishRollContext{uid: 43, loc: "test", x: -2, z: 1, hasPos: true, cache: newFishingRollCache()}
	for _, bait := range []string{"worm", "sample.lure", "maggot"} {
		c.baits = []string{bait}
		got, _ := w.candidates(c, []string{key}, []float64{1})
		if (len(got) != 0) != (bait != "worm") {
			t.Fatal("diet", bait, got)
		}
	}
	p.DataJSON = "{}"
	if !matchesDiet(declaredBaits(p), []string{"worm"}) {
		t.Fatal("legacy diet")
	}
	ctx := context.Background()
	for _, ratio := range []string{"0", "1"} {
		setGradeRatioTunables(t, srv, db, map[string]string{"grade_ratio_enabled": ratio})
		for _, scale := range []float64{.8, 1, 1.3} {
			law := srv.weightLawDB(ctx, key, 1, scale, 0, c)
			if law.retainedMass(90, 0) < .9999 || law.retainedMass(651, 0) != 0 {
				t.Fatal("inspection outside declared range", ratio, scale)
			}
			for range 64 {
				w := srv.sampleWeightDB(ctx, key, 1, scale, 0, c)
				if w < 90 || w > 650 {
					t.Fatal("sample outside declared range", ratio, scale, w)
				}
			}
			if srv.sampleWeightDB(ctx, key, 1, scale, 89, c) != 0 {
				t.Fatal("gear below minimum")
			}
		}
	}
}

func TestWaterUnmeasuredNativeSpecies(t *testing.T) {
	ctx := context.Background()
	db := openItemTestDB(t)
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	if _, err := db.SQL.Exec(`INSERT INTO species_weight
		(fish_key,min_g,max_g,trophy_g,trophy_line_g,super_trophy_line_g) VALUES
		('reef',NULL,NULL,100,500,900),('shoal',22,95,NULL,NULL,NULL),
		('empty',NULL,NULL,NULL,NULL,NULL),('bad',NULL,NULL,500,300,800)`); err != nil {
		t.Fatal(err)
	}
	for key, allowed := range map[string]bool{"reef": true, "shoal": true, "empty": false, "bad": false, "absent": false} {
		w := &islandWater{
			roster:   []store.FishRosterRow{{FishKey: key, Catches: 1}},
			habitats: map[string]fishHabitat{key: {Source: "native"}},
		}
		err := w.bindSpecies(ctx, db, 1122, store.OfcmContentMatch{})
		if (err == nil) != allowed || len(w.profiles) > 0 {
			t.Errorf("%s: expected native allowed=%t, got %v", key, allowed, err)
		}
	}
}
