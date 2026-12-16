package store

import (
	"context"
	"encoding/json"
	"path/filepath"
	"testing"
	"time"

	"rf4server/internal/ofcmschema"
)

func TestOfcmWaterRectsArePlayerScoped(t *testing.T) {
	db, err := Open(filepath.Join(t.TempDir(), "ofcm-water.db"))
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { _ = db.Close() })
	if err := db.Migrate(); err != nil {
		t.Fatal(err)
	}

	ctx := context.Background()
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}

	const userID int64 = 1000001
	const contentHash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"
	mods, _ := json.Marshal([]map[string]string{{"id": "community.water", "version": "1.0.0"}})
	now := float64(time.Now().Unix())
	if _, err := db.SQL.ExecContext(ctx, `
		INSERT INTO gw_ofcm_binding(
		  userid,api_version,client_id,content_hash,mods_json,capabilities_json,
		  accepted,reason,updated_at,expires_at)
		VALUES(?,?,?,?,?,'["content.maps"]',1,'',?,?)`,
		userID, "ofcm.v1", "test", contentHash, string(mods), now, now+3600); err != nil {
		t.Fatal(err)
	}

	if err := db.SaveOfcmContentDefinitions(ctx, contentHash, []OfcmContentDefinition{{
		ContentHash: contentHash, ContentID: "community.water.map", ModID: "community.water",
		Kind: "map", DisplayName: "Community Water",
		PropertiesJSON: `{"serverLocationKey":"community_water"}`,
		DataJSON:       `{"waterRects":[{"x":10,"z":20,"sx":6,"sz":4}]}`,
	}, {
		ContentHash: contentHash, ContentID: "community.water.coast", ModID: "community.water",
		Kind: "map", DisplayName: "Coast",
		PropertiesJSON: `{"server_location_key":"harbor","map_key":"port"}`,
		DataJSON:       `{"scene_name":"CoastScene","waterBounds":{"HARBOR":[{"x":-10,"z":7,"sx":8,"sz":9}]}}`,
	}}); err != nil {
		t.Fatal(err)
	}

	rects, found, err := db.OfcmWaterRects(ctx, userID, "community_water")
	if err != nil || !found || len(rects) != 1 {
		t.Fatalf("rects=%+v found=%v err=%v", rects, found, err)
	}
	if rects[0].X != 10 || rects[0].Z != 20 || rects[0].SX != 6 || rects[0].SZ != 4 {
		t.Fatalf("unexpected water rect: %+v", rects[0])
	}

	for _, key := range []string{"harbor", "PORT", "CoastScene", "community.water.coast"} {
		rects, found, err := db.OfcmWaterRects(ctx, userID, key)
		if err != nil || !found || len(rects) != 1 || rects[0] != (OfcmWaterRect{X: -10, Z: 7, SX: 8, SZ: 9}) {
			t.Errorf("alias %q: rects=%+v found=%v err=%v", key, rects, found, err)
		}
		if _, found, err := db.OfcmWaterRects(ctx, 2000002, key); err != nil || found {
			t.Errorf("unbound player alias %q: found=%v err=%v", key, found, err)
		}
	}
	if _, found, err := db.OfcmWaterRects(ctx, 2000002, "community_water"); err != nil || found {
		t.Fatalf("unbound player found=%v err=%v", found, err)
	}
}

func TestOfcmWaterValidation(t *testing.T) {
	for _, bad := range []string{
		`{"waterRects":[{"x":10,"sx":6,"sz":4}]}`, `{"waterRects":[{"x":"10","z":2,"sx":6,"sz":4}]}`,
		`{"waterBounds":[{"x":0,"z":0,"sx":0,"sz":4}]}`, `{"waterRects":{"other":[]}}`,
		`{"waterRects":{"lake":[],"LAKE":[]}}`,
	} {
		if ValidateOfcmWater(bad, "lake") == nil {
			t.Errorf("accepted %s", bad)
		}
	}
	if err := ValidateOfcmWater(`{"waterBounds":{"LAKE":[{"x":0,"z":-1,"sx":2,"sz":4}]}}`, "lake"); err != nil {
		t.Fatal(err)
	}
}
