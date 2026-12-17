package store

import (
	"context"
	"database/sql"
	"fmt"
	"time"
)

type OfcmMapTravel struct {
	ModID, MapID, LevelKey, SceneName, TemplateKey string
	DefaultSpot                                    int64
	Location, ContentHash                          string
}

type travelQuery interface {
	QueryContext(context.Context, string, ...any) (*sql.Rows, error)
}

// OfcmMapDestination considers only server-installed routes. Resolve all active
// claims before choosing an owner, including overlaps between global and player Mods.
func OfcmMapDestination(ctx context.Context, db travelQuery, uid int64, key string) (OfcmMapTravel, bool, error) {
	var dest OfcmMapTravel
	if uid <= 0 || key == "" {
		return dest, false, nil
	}
	rows, err := db.QueryContext(ctx, `
        WITH active AS (
            SELECT t.* FROM ofcm_map_travel t
            JOIN ofcm_mod_install mi ON mi.mod_id=t.mod_id AND mi.enabled=1
            WHERE lower(json_extract(mi.manifest_json,'$.scope'))='global'
               OR EXISTS (SELECT 1 FROM gw_ofcm_binding b,json_each(b.mods_json) j
                          WHERE b.userid=? AND b.accepted=1 AND b.expires_at>=?
                            AND json_extract(j.value,'$.id')=t.mod_id)
        ), requested AS (
            SELECT * FROM active WHERE level_key=? OR scene_name=?
        )
        SELECT a.mod_id,a.map_id,a.level_key,a.scene_name,a.template_key,a.default_spot,
            CASE WHEN a.template_key='' THEN COALESCE(json_extract(d.properties_json,'$.serverLocationKey'),'') ELSE a.level_key END,
            COALESCE(d.content_hash,'')
        FROM active a
        JOIN ofcm_mod_install mi ON mi.mod_id=a.mod_id
        LEFT JOIN ofcm_content_definition d ON d.mod_id=a.mod_id AND d.content_id=a.map_id AND lower(d.kind)='map'
            AND d.content_hash=COALESCE(NULLIF(mi.contract_hash,''),mi.server_hash)
            AND json_extract(d.data_json,'$.travel.mode')='independent'
            AND json_extract(d.properties_json,'$.mapKey')=a.level_key
        WHERE EXISTS (
            SELECT 1 FROM requested r WHERE a.level_key IN (r.level_key,r.scene_name)
               OR a.scene_name IN (r.level_key,r.scene_name))
        ORDER BY a.mod_id,a.map_id LIMIT 2`, uid, float64(time.Now().Unix()), key, key)
	if err != nil {
		if isMissingOfcmTable(err) {
			return dest, false, nil
		}
		return dest, false, err
	}
	defer rows.Close()
	for rows.Next() {
		var next OfcmMapTravel
		if err := rows.Scan(&next.ModID, &next.MapID, &next.LevelKey, &next.SceneName, &next.TemplateKey, &next.DefaultSpot, &next.Location, &next.ContentHash); err != nil {
			return dest, false, err
		}
		if dest.MapID != "" {
			return OfcmMapTravel{}, false, fmt.Errorf("map_alias_conflict:%s:%s:%s", key, dest.MapID, next.MapID)
		}
		dest = next
	}
	if err := rows.Err(); err != nil {
		return OfcmMapTravel{}, false, err
	}
	if dest.MapID != "" {
		// Resolve the roster before persisting a move. Exhausting rows releases
		// the reader first, including when the caller owns a transaction.
		if dest.TemplateKey == "" && (dest.Location == "" || dest.ContentHash == "" || dest.LevelKey != dest.SceneName) {
			return OfcmMapTravel{}, false, fmt.Errorf("invalid independent map registration: %s", dest.MapID)
		}
		if _, err := mapRoster(ctx, db, uid, dest.Location); err != nil {
			return OfcmMapTravel{}, false, err
		}
	}
	return dest, dest.MapID != "", nil
}

// OfcmMapRegistered distinguishes a temporarily unavailable route from a corrupt
// vanilla save. Never expose the route's scene or template through this query.
func (d *DB) OfcmMapRegistered(ctx context.Context, key string) (bool, error) {
	var exists bool
	err := d.SQL.QueryRowContext(ctx, "SELECT EXISTS(SELECT 1 FROM ofcm_map_travel WHERE level_key=?)", key).Scan(&exists)
	if isMissingOfcmTable(err) {
		return false, nil
	}
	return exists, err
}

// CheckOfcmSpot runs inside the settlement transaction. Only the installed
// definition can constrain a route. Older maps without bindings stay open.
func CheckOfcmSpot(ctx context.Context, tx *sql.Tx, dest OfcmMapTravel, spot int64) error {
	var restricted, found bool
	err := tx.QueryRowContext(ctx, `SELECT COUNT(*)>0,COUNT(*) FILTER (WHERE json_extract(s.value,'$.spot')=?)>0
        FROM ofcm_content_definition d
        JOIN ofcm_mod_install mi ON mi.mod_id=d.mod_id AND mi.enabled=1
        JOIN json_each(d.data_json,'$.spotSpawns') s
        WHERE d.mod_id=? AND d.content_id=? AND lower(d.kind)='map'
          AND d.content_hash=COALESCE(NULLIF(mi.contract_hash,''),mi.server_hash)`,
		spot, dest.ModID, dest.MapID).Scan(&restricted, &found)
	if err != nil {
		return err
	}
	if restricted && !found {
		return fmt.Errorf("map_spot_unknown:%s:%d", dest.MapID, spot)
	}
	return nil
}
