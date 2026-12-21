// Package ofcmschema owns OFCM-only database migrations. It deliberately uses
// its own migration table so the OFCM overlay never depends on upstream main's
// numeric migration sequence.
package ofcmschema

import (
	"context"
	"database/sql"
	"embed"
	"fmt"
	"io/fs"
	"sort"
	"strconv"
	"strings"
	"time"
)

//go:embed migrations/*.sql
var migrationFS embed.FS

const legacyTablePrefix = "for" + "ge_"

type migration struct {
	version int
	name    string
	sql     string
}

// Apply runs all pending OFCM migrations in filename order.
func Apply(ctx context.Context, db *sql.DB) error {
	if db == nil {
		return fmt.Errorf("database is required")
	}
	if err := migrateLegacyTables(ctx, db); err != nil {
		return err
	}
	if _, err := db.ExecContext(ctx, `CREATE TABLE IF NOT EXISTS ofcm_schema_migrations(
		version INTEGER PRIMARY KEY,
		name TEXT NOT NULL,
		applied_at REAL NOT NULL
	)`); err != nil {
		return fmt.Errorf("create ofcm migration table: %w", err)
	}
	migrations, err := loadMigrations()
	if err != nil {
		return err
	}
	for _, item := range migrations {
		var exists int
		if err := db.QueryRowContext(ctx,
			`SELECT COUNT(*) FROM ofcm_schema_migrations WHERE version=?`, item.version).Scan(&exists); err != nil {
			return fmt.Errorf("check ofcm migration %s: %w", item.name, err)
		}
		if exists != 0 {
			continue
		}
		tx, err := db.BeginTx(ctx, nil)
		if err != nil {
			return err
		}
		if _, err := tx.ExecContext(ctx, item.sql); err != nil {
			_ = tx.Rollback()
			return fmt.Errorf("apply ofcm migration %s: %w", item.name, err)
		}
		if _, err := tx.ExecContext(ctx,
			`INSERT INTO ofcm_schema_migrations(version,name,applied_at) VALUES(?,?,?)`,
			item.version, item.name, float64(time.Now().Unix())); err != nil {
			_ = tx.Rollback()
			return fmt.Errorf("record ofcm migration %s: %w", item.name, err)
		}
		if err := tx.Commit(); err != nil {
			return fmt.Errorf("commit ofcm migration %s: %w", item.name, err)
		}
	}
	// Gateway-only databases have no core inventory. Install the hooks once
	// it exists, even if the gateway already ran the ledger migration.
	present, err := sqliteObjectExists(ctx, db, "table", "item")
	if err != nil || !present {
		return err
	}
	_, err = db.ExecContext(ctx, `
        CREATE TRIGGER IF NOT EXISTS ofcm_ticket_delete AFTER DELETE ON item BEGIN
            DELETE FROM ofcm_water_ticket WHERE guid=OLD.guid;
        END;
        CREATE TRIGGER IF NOT EXISTS ofcm_ticket_transfer AFTER UPDATE OF uid,item_id,guid ON item
        WHEN NEW.uid<>OLD.uid OR NEW.item_id<>OLD.item_id OR NEW.guid<>OLD.guid BEGIN
            DELETE FROM ofcm_water_ticket WHERE guid=OLD.guid;
        END;
        DELETE FROM ofcm_water_ticket AS t WHERE NOT EXISTS
            (SELECT 1 FROM item i WHERE i.guid=t.guid AND i.uid=t.userid AND i.item_id=t.item_id);`)
	return err
}

func migrateLegacyTables(ctx context.Context, db *sql.DB) error {
	renames := []struct{ oldName, newName string }{
		{legacyTablePrefix + "schema_migrations", "ofcm_schema_migrations"},
		{"gw_" + legacyTablePrefix + "binding", "gw_ofcm_binding"},
		{legacyTablePrefix + "content_pack", "ofcm_content_pack"},
		{legacyTablePrefix + "item_def", "ofcm_item_def"},
		{legacyTablePrefix + "mod_install", "ofcm_mod_install"},
		{legacyTablePrefix + "content_definition", "ofcm_content_definition"},
		{legacyTablePrefix + "map_poi", "ofcm_map_poi"},
		{legacyTablePrefix + "shop", "ofcm_shop"},
		{legacyTablePrefix + "mod_state", "ofcm_mod_state"},
	}
	for _, rename := range renames {
		oldExists, err := sqliteObjectExists(ctx, db, "table", rename.oldName)
		if err != nil {
			return err
		}
		if !oldExists {
			continue
		}
		newExists, err := sqliteObjectExists(ctx, db, "table", rename.newName)
		if err != nil {
			return err
		}
		if newExists {
			continue
		}
		if _, err := db.ExecContext(ctx, `ALTER TABLE `+rename.oldName+` RENAME TO `+rename.newName); err != nil {
			return fmt.Errorf("rename legacy table %s: %w", rename.oldName, err)
		}
	}
	legacyIndexes := []string{
		"idx_gw_" + legacyTablePrefix + "binding_expires",
		"idx_" + legacyTablePrefix + "item_def_content",
		"idx_" + legacyTablePrefix + "content_definition_mod",
		"idx_" + legacyTablePrefix + "content_definition_kind",
		"idx_" + legacyTablePrefix + "shop_mod",
	}
	for _, index := range legacyIndexes {
		_, _ = db.ExecContext(ctx, `DROP INDEX IF EXISTS `+index)
	}
	_, _ = db.ExecContext(ctx, `
		CREATE INDEX IF NOT EXISTS idx_gw_ofcm_binding_expires ON gw_ofcm_binding(expires_at);
		CREATE INDEX IF NOT EXISTS idx_ofcm_item_def_content ON ofcm_item_def(content_hash);
		CREATE INDEX IF NOT EXISTS idx_ofcm_content_definition_mod ON ofcm_content_definition(mod_id);
		CREATE INDEX IF NOT EXISTS idx_ofcm_content_definition_kind ON ofcm_content_definition(kind);
		CREATE INDEX IF NOT EXISTS idx_ofcm_shop_mod ON ofcm_shop(mod_id);
	`)
	return nil
}

func sqliteObjectExists(ctx context.Context, db *sql.DB, kind, name string) (bool, error) {
	var count int
	if err := db.QueryRowContext(ctx,
		`SELECT COUNT(*) FROM sqlite_master WHERE type=? AND name=?`, kind, name).Scan(&count); err != nil {
		return false, err
	}
	return count > 0, nil
}

func loadMigrations() ([]migration, error) {
	entries, err := fs.ReadDir(migrationFS, "migrations")
	if err != nil {
		return nil, err
	}
	items := make([]migration, 0, len(entries))
	for _, entry := range entries {
		if entry.IsDir() || !strings.HasSuffix(entry.Name(), ".sql") {
			continue
		}
		prefix, _, ok := strings.Cut(entry.Name(), "_")
		if !ok {
			return nil, fmt.Errorf("invalid OFCM migration name: %s", entry.Name())
		}
		version, err := strconv.Atoi(prefix)
		if err != nil || version <= 0 {
			return nil, fmt.Errorf("invalid OFCM migration version: %s", entry.Name())
		}
		data, err := migrationFS.ReadFile("migrations/" + entry.Name())
		if err != nil {
			return nil, err
		}
		items = append(items, migration{version: version, name: entry.Name(), sql: string(data)})
	}
	sort.Slice(items, func(i, j int) bool { return items[i].version < items[j].version })
	for index := 1; index < len(items); index++ {
		if items[index].version == items[index-1].version {
			return nil, fmt.Errorf("duplicate OFCM migration version: %d", items[index].version)
		}
	}
	return items, nil
}
