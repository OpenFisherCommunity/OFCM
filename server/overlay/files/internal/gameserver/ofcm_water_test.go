package gameserver

import (
	"context"
	"encoding/json"
	"path/filepath"
	"testing"
	"time"

	"rf4server/internal/config"
	"rf4server/internal/logging"
	"rf4server/internal/ofcmschema"
	"rf4server/internal/store"
)

func TestOfcmWaterBoundsFeedCastGate(t *testing.T) {
	db, err := store.Open(filepath.Join(t.TempDir(), "ofcm-water-gameserver.db"))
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
	const contentHash = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"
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

	if err := db.SaveOfcmContentDefinitions(ctx, contentHash, []store.OfcmContentDefinition{{
		ContentHash: contentHash, ContentID: "community.water.map", ModID: "community.water",
		Kind: "map", DisplayName: "Community Water",
		PropertiesJSON: `{"serverLocationKey":"community_water"}`,
		DataJSON:       `{"waterBounds":[{"x":10,"z":20,"sx":6,"sz":4}]}`,
	}}); err != nil {
		t.Fatal(err)
	}

	srv := NewServer(config.Game{Tunnel: config.Tunnel{PSK: "ofcm-water"}}, logging.Discard(), nil)
	srv.attachDB(db, logging.Discard())

	near, hasData := srv.waterWithinForOfcm(ctx, userID, "community_water", 12, 20, 1)
	if !hasData || !near {
		t.Fatalf("near water hasData=%v near=%v", hasData, near)
	}

	far, hasData := srv.waterWithinForOfcm(ctx, userID, "community_water", 40, 20, 1)
	if !hasData || far {
		t.Fatalf("far water hasData=%v near=%v", hasData, far)
	}
}
