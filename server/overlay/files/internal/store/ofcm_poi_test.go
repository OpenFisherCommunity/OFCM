package store

import (
	"context"
	"path/filepath"
	"testing"

	"rf4server/internal/ofcmschema"
)

func TestBadPOIDoesNotDropValidSiblings(t *testing.T) {
	ctx := context.Background()
	db, err := Open(filepath.Join(t.TempDir(), "poi.db"))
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
	save := func(position string) error {
		return db.SaveOfcmContentDefinitions(ctx, "test-hash", []OfcmContentDefinition{{
			ContentID: "example.map", ModID: "example", Kind: "map",
			DataJSON: `{"pointsOfInterest":[{"id":"pier","kind":"spawn","position":[1,2]},{"id":"shop","position":` + position + `}]}`,
		}})
	}
	if err := save(`["bad"]`); err == nil {
		t.Error("accepted malformed coordinates")
	}
	var n int
	if err := db.SQL.QueryRowContext(ctx, "SELECT count(*) FROM ofcm_content_definition").Scan(&n); err != nil || n != 0 {
		t.Errorf("definitions after failure: %d (%v)", n, err)
	}
	if err := save("[3,4,5]"); err != nil {
		t.Fatal(err)
	}
	if err := db.SQL.QueryRowContext(ctx, "SELECT count(*) FROM ofcm_map_poi").Scan(&n); err != nil || n != 2 {
		t.Errorf("points after retry: %d (%v)", n, err)
	}
	var x, y, z, w float64
	err = db.SQL.QueryRowContext(ctx, "SELECT position_x,position_y,position_z,rotation_w FROM ofcm_map_poi WHERE poi_id='pier'").Scan(&x, &y, &z, &w)
	if err != nil || x != 1 || y != 2 || z != 0 || w != 1 {
		t.Fatalf("legacy defaults: %v %v %v %v (%v)", x, y, z, w, err)
	}
}

func TestResolveLegacyMapServiceKind(t *testing.T) {
	db := openIntegrityTestDB(t)
	ctx := context.Background()
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	if err := db.SaveOfcmContentDefinitions(ctx, "places", []OfcmContentDefinition{{
		ContentID: "a.map", ModID: "a", Kind: "map", DataJSON: `{"pointsOfInterest":[{"id":"dock","kind":"shop"}]}`,
	}}); err != nil {
		t.Fatal(err)
	}
	activateTestOfcmBindingWithMods(t, db.SQL, 2001, "places", []string{"a"})
	// Simulate a point persisted before service kind normalization.
	if _, err := db.SQL.ExecContext(ctx, "UPDATE ofcm_map_poi SET kind=' shop ' WHERE poi_id='dock'"); err != nil {
		t.Fatal(err)
	}
	poi, ok, err := db.ResolveOfcmPOI(ctx, 2001, "a.map", "dock")
	if err != nil || !ok || poi.Kind != "shop" {
		t.Fatalf("legacy shop: %+v %v %v", poi, ok, err)
	}
}
