package ofcmstore_test

import (
	"context"
	"maps"
	"os"
	"path/filepath"
	"strings"
	"testing"

	"rf4server/internal/ofcmmod"
	"rf4server/internal/ofcmschema"
	"rf4server/internal/ofcmstore"
	"rf4server/internal/store"
)

func TestInstalledFishMapKeysFollowTravelLocation(t *testing.T) {
	ctx := context.Background()
	db, err := store.Open(filepath.Join(t.TempDir(), "routes.db"))
	if err != nil {
		t.Fatal(err)
	}
	defer db.Close()
	if err := db.Migrate(); err != nil {
		t.Fatal(err)
	}
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}

	root := t.TempDir()
	if err := os.WriteFile(filepath.Join(root, "mod.json"), []byte(`{"id":"example.water","version":"1.0.0","scope":"global","server":{"contentFiles":["content.json"]}}`), 0600); err != nil {
		t.Fatal(err)
	}
	// Installation sorts definitions by ID. Exercise implicit entries on both sides of the map.
	doc := `{"content":[
  {"id":"example.water.a","kind":"fish","fishKey":"silver","mapKeys":["lake","other"],"weight":2.5},
  {"id":"example.water.b","kind":"fish","fishKey":"perch","mapKeys":["lake"],"weight":1},
  {"id":"example.water.map","kind":"map","mapKey":"lake","sceneName":"lake_scene","serverLocationKey":"lake_level",
   "data":{"travel":{"templateLevelKey":"level_001_lake"},"fishRoster":[{"fishKey":"perch","weight":5}]}},
  {"id":"example.water.z","kind":"fish","fishKey":"bream","properties":{"map_keys":"lake, lake_level","weight":"4"}}
 ]}`
	if err := os.WriteFile(filepath.Join(root, "content.json"), []byte(doc), 0600); err != nil {
		t.Fatal(err)
	}
	m, err := ofcmmod.Load(root)
	if err != nil {
		t.Fatal(err)
	}
	if err := ofcmstore.New(db).InstallPackage(ctx, ofcmmod.Package{Manifest: m, ServerHash: strings.Repeat("a", 64)}); err != nil {
		t.Fatal(err)
	}
	dest, ok, err := store.OfcmMapDestination(ctx, db.SQL, 1, "lake_scene")
	if err != nil || !ok || dest.LevelKey != "lake_level" {
		t.Fatalf("destination: %+v %v", dest, err)
	}
	check := func(level string, want map[string]float64) {
		t.Helper()
		rows, err := db.LocRosterForOfcm(ctx, 1, level)
		if err != nil {
			t.Fatal(err)
		}
		got := map[string]float64{}
		for _, r := range rows {
			got[r.FishKey] = r.Catches
		}
		if len(rows) != len(want) || !maps.Equal(got, want) {
			t.Errorf("roster for %q: got %v, want %v", level, got, want)
		}
	}
	check(dest.LevelKey, map[string]float64{"silver": 2.5, "perch": 5, "bream": 4})
	check("other", map[string]float64{"silver": 2.5})
	if db.OfcmMapRosterExists(ctx, 1, "lake") {
		t.Error("local map key leaked as a second fishing location")
	}
}
