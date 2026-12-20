package seed

import (
	"context"
	"testing"

	"rf4server/internal/ofcmschema"
	"rf4server/internal/store"
)

func TestOfcmSeedPreservesConfiguredWaters(t *testing.T) {
	cfg := geoWeightTestConfig(t)
	ctx := context.Background()
	db, err := store.Open(cfg.SQLite.Path)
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
	if _, err = db.SQL.Exec(`INSERT INTO fish_weight_override(loc,fish_key,weight,enabled,updated_ts,updated_by)
 VALUES('廓里湖','n.pike',999999,1,123,'manual'),('level_test_harbour','n.pike',50,1,124,'manual')`); err != nil {
		t.Fatal(err)
	}
	for i := 0; i < 2; i++ {
		if _, err = Ensure(ctx, cfg, repoStaticPath(t), "", "", testLogger{}); err != nil {
			t.Fatal(err)
		}
		if countRows(t, db.SQL, `SELECT COUNT(*) FROM fish_weight_override`) != 2 ||
			countRows(t, db.SQL, `SELECT COUNT(*) FROM fish_weight_override WHERE updated_by='manual' AND ((loc='廓里湖' AND weight=999999 AND updated_ts=123) OR (loc='level_test_harbour' AND weight=50 AND updated_ts=124))`) != 2 ||
			countRows(t, db.SQL, `SELECT COUNT(*) FROM fish_weight_geo_seed_state WHERE applied=1`) != 1 {
			t.Fatalf("configured world changed at seed run %d", i+1)
		}
	}
}

func TestOfcmSeedStillInitializesStockRows(t *testing.T) {
	cfg := geoWeightTestConfig(t)
	ctx := context.Background()
	db, err := store.Open(cfg.SQLite.Path)
	if err != nil {
		t.Fatal(err)
	}
	defer db.Close()
	if err = db.Migrate(); err != nil {
		t.Fatal(err)
	}
	if err = ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	if _, err = db.SQL.Exec(`INSERT OR REPLACE INTO fish_weight_override(loc,fish_key,weight,enabled,updated_ts,updated_by) VALUES('test_lake','n.pike',10,1,1795000000,'rf4info')`); err != nil {
		t.Fatal(err)
	}
	if _, err = Ensure(ctx, cfg, repoStaticPath(t), "", "", testLogger{}); err != nil {
		t.Fatal(err)
	}
	if countRows(t, db.SQL, `SELECT COUNT(*) FROM fish_weight_override WHERE updated_by LIKE 'fish_config_all_geo%'`) == 0 {
		t.Fatal("stock-only world skipped geographic defaults")
	}
}
