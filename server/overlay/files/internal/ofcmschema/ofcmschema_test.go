package ofcmschema_test

import (
	"context"
	"database/sql"
	"path/filepath"
	"testing"

	"rf4server/internal/ofcmschema"
	"rf4server/internal/store"
)

func TestApplyIsIdempotentAndSeparateFromCoreMigrations(t *testing.T) {
	db, err := store.Open(filepath.Join(t.TempDir(), "ofcm-schema.db"))
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { _ = db.Close() })
	if err := db.Migrate(); err != nil {
		t.Fatal(err)
	}
	ctx := context.Background()
	if err := store.ValidateTableOwnership(ctx, db); err != nil {
		t.Fatalf("first seed before OFCM migrations: %v", err)
	}
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	// On restart seed validates the same database after the overlay has run.
	if err := store.ValidateTableOwnership(ctx, db); err != nil {
		t.Fatalf("restart with OFCM tables: %v", err)
	}
	for _, table := range []string{
		"ofcm_schema_migrations", "gw_ofcm_binding", "ofcm_mod_state",
		"ofcm_content_pack", "ofcm_item_definition",
		"ofcm_player_item_numeric", "ofcm_item_origin",
		"ofcm_mod_install", "ofcm_content_definition", "ofcm_map_poi", "ofcm_shop",
		"ofcm_player_mod_state", "ofcm_hook_status", "ofcm_fish_definition",
		"ofcm_map_fish_roster", "ofcm_map_travel", "ofcm_shop_receipt", "ofcm_placement", "ofcm_login_catalog", "ofcm_water_ticket",
	} {
		var count int
		if err := db.SQL.QueryRowContext(ctx,
			`SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=?`, table).Scan(&count); err != nil {
			t.Fatal(err)
		}
		if count != 1 {
			t.Fatalf("table %s missing", table)
		}
	}
	var coreOfcmMigrations int
	if err := db.SQL.QueryRowContext(ctx,
		`SELECT COUNT(*) FROM schema_migrations WHERE name LIKE '%ofcm%'`).Scan(&coreOfcmMigrations); err != nil {
		t.Fatal(err)
	}
	if coreOfcmMigrations != 0 {
		t.Fatalf("OFCM migrations leaked into core schema_migrations: %d", coreOfcmMigrations)
	}
	if _, err := db.SQL.ExecContext(ctx, "CREATE TABLE ofcm_unregistered(id INTEGER)"); err != nil {
		t.Fatal(err)
	}
	if err := store.ValidateTableOwnership(ctx, db); err == nil {
		t.Fatal("unknown OFCM table passed ownership validation")
	}
}

func TestApplyMigratesLegacyTables(t *testing.T) {
	db, err := sql.Open("sqlite", "file:"+t.TempDir()+"/legacy.db?mode=rwc")
	if err != nil {
		t.Fatal(err)
	}
	defer db.Close()
	ctx := context.Background()
	legacy := "for" + "ge_"
	statements := []string{
		`CREATE TABLE ` + legacy + `schema_migrations(version INTEGER PRIMARY KEY,name TEXT NOT NULL,applied_at REAL NOT NULL)`,
		`CREATE TABLE gw_` + legacy + `binding(userid INTEGER PRIMARY KEY,api_version TEXT NOT NULL,client_id TEXT NOT NULL,content_hash TEXT NOT NULL,mods_json TEXT NOT NULL DEFAULT '[]',capabilities_json TEXT NOT NULL DEFAULT '[]',accepted INTEGER NOT NULL DEFAULT 0,reason TEXT NOT NULL DEFAULT '',updated_at REAL NOT NULL,expires_at REAL NOT NULL)`,
		`INSERT INTO gw_` + legacy + `binding(userid,api_version,client_id,content_hash,updated_at,expires_at) VALUES(7,'ofcm.v1','legacy','hash',1,2)`,
	}
	for _, statement := range statements {
		if _, err := db.ExecContext(ctx, statement); err != nil {
			t.Fatal(err)
		}
	}
	if err := ofcmschema.Apply(ctx, db); err != nil {
		t.Fatal(err)
	}
	var count int
	if err := db.QueryRowContext(ctx, `SELECT COUNT(*) FROM gw_ofcm_binding WHERE userid=7`).Scan(&count); err != nil {
		t.Fatal(err)
	}
	if count != 1 {
		t.Fatalf("legacy binding count=%d", count)
	}
}

func TestContentIsolationMigrationPreservesLegacyRows(t *testing.T) {
	db, err := sql.Open("sqlite", "file:"+filepath.Join(t.TempDir(), "legacy-content.db")+"?mode=rwc")
	if err != nil {
		t.Fatal(err)
	}
	defer db.Close()
	ctx := context.Background()
	statements := []string{
		`CREATE TABLE ofcm_schema_migrations(version INTEGER PRIMARY KEY,name TEXT NOT NULL,applied_at REAL NOT NULL)`,
		`INSERT INTO ofcm_schema_migrations(version,name,applied_at) VALUES
		 (1,'0001',1),(2,'0002',1),(3,'0003',1),(4,'0004',1),(5,'0005',1)`,
		`CREATE TABLE ofcm_content_definition(
		 content_id TEXT PRIMARY KEY,mod_id TEXT NOT NULL,kind TEXT NOT NULL,display_name TEXT NOT NULL DEFAULT '',
		 properties_json TEXT NOT NULL DEFAULT '{}',data_json TEXT NOT NULL DEFAULT '{}',
		 content_hash TEXT NOT NULL DEFAULT '',updated_at REAL NOT NULL)`,
		`CREATE TABLE ofcm_map_poi(
		 map_content_id TEXT NOT NULL,poi_id TEXT NOT NULL,kind TEXT NOT NULL DEFAULT '',
		 position_x REAL NOT NULL DEFAULT 0,position_y REAL NOT NULL DEFAULT 0,position_z REAL NOT NULL DEFAULT 0,
		 rotation_x REAL NOT NULL DEFAULT 0,rotation_y REAL NOT NULL DEFAULT 0,rotation_z REAL NOT NULL DEFAULT 0,
		 rotation_w REAL NOT NULL DEFAULT 1,interaction TEXT NOT NULL DEFAULT '',
		 properties_json TEXT NOT NULL DEFAULT '{}',PRIMARY KEY(map_content_id,poi_id))`,
		`CREATE TABLE ofcm_shop(
		 shop_id TEXT PRIMARY KEY,mod_id TEXT NOT NULL,display_name TEXT NOT NULL DEFAULT '',
		 data_json TEXT NOT NULL DEFAULT '{}',updated_at REAL NOT NULL)`,
		`INSERT INTO ofcm_content_definition(content_id,mod_id,kind,display_name,content_hash,updated_at)
		 VALUES('legacy.shop','legacy.mod','shop','Legacy Shop','legacy-pack',1),
		       ('legacy.map','legacy.mod','map','Legacy Map','legacy-pack',1)`,
		`INSERT INTO ofcm_map_poi(map_content_id,poi_id,kind,interaction) VALUES('legacy.map','dock','shop','legacy.interact')`,
		`INSERT INTO ofcm_shop(shop_id,mod_id,display_name,data_json,updated_at)
		 VALUES('legacy.shop','legacy.mod','Legacy Shop','{}',1)`,
	}
	for _, statement := range statements {
		if _, err := db.ExecContext(ctx, statement); err != nil {
			t.Fatal(err)
		}
	}
	if err := ofcmschema.Apply(ctx, db); err != nil {
		t.Fatal(err)
	}
	var contentHash, poiHash, shopHash string
	if err := db.QueryRowContext(ctx,
		`SELECT content_hash FROM ofcm_content_definition WHERE content_id='legacy.shop'`).Scan(&contentHash); err != nil {
		t.Fatal(err)
	}
	if err := db.QueryRowContext(ctx,
		`SELECT content_hash FROM ofcm_map_poi WHERE map_content_id='legacy.map'`).Scan(&poiHash); err != nil {
		t.Fatal(err)
	}
	if err := db.QueryRowContext(ctx,
		`SELECT content_hash FROM ofcm_shop WHERE shop_id='legacy.shop'`).Scan(&shopHash); err != nil {
		t.Fatal(err)
	}
	if contentHash != "legacy-pack" || poiHash != "legacy-pack" || shopHash != "legacy-pack" {
		t.Fatalf("hashes content=%q poi=%q shop=%q", contentHash, poiHash, shopHash)
	}
	if _, err := db.ExecContext(ctx, `
		INSERT INTO ofcm_content_definition(content_hash,content_id,mod_id,kind,updated_at)
		VALUES('another-pack','legacy.shop','other.mod','shop',1)`); err != nil {
		t.Fatalf("same content id in another pack must be allowed: %v", err)
	}
}
