package store

import (
	"context"
	"errors"
	"time"
)

// ResolveOfcmMapKey uses the same negotiated scope and version priority as
// ResolveOfcmContent. A key claimed by two different owners is not routable.
func (d *DB) ResolveOfcmMapKey(ctx context.Context, uid int64, key string) (OfcmContentMatch, bool, error) {
	var m OfcmContentMatch
	if d == nil || d.SQL == nil || uid <= 0 || key == "" {
		return m, false, nil
	}
	rows, err := d.SQL.QueryContext(ctx, `WITH current AS (
 SELECT content_hash, mods_json FROM gw_ofcm_binding WHERE userid=? AND accepted=1 AND expires_at>=?
 )
 SELECT d.content_id,d.mod_id FROM ofcm_content_definition d
 LEFT JOIN current b ON 1=1
 LEFT JOIN ofcm_mod_install mi ON mi.mod_id=d.mod_id
 WHERE lower(d.kind)='map' AND json_extract(d.properties_json,'$.mapKey')=?
 AND json_extract(d.properties_json,'$.travelMode')='independent'
 `+ofcmVisibleDefinition+` GROUP BY d.content_id,d.mod_id LIMIT 2`, uid, float64(time.Now().Unix()), key)
	if err != nil {
		if isMissingOfcmTable(err) {
			return m, false, nil
		}
		return m, false, err
	}
	defer rows.Close()
	if !rows.Next() {
		return m, false, rows.Err()
	}
	var id, owner string
	if err = rows.Scan(&id, &owner); err != nil {
		return m, false, err
	}
	if rows.Next() {
		return m, false, errors.New("ambiguous_ofcm_destination")
	}
	if err = rows.Err(); err != nil {
		return m, false, err
	}
	if err = rows.Close(); err != nil {
		return m, false, err
	}
	m, ok, err := d.ResolveOfcmContent(ctx, uid, id, "map")
	if err != nil || !ok || m.ModID != owner {
		return OfcmContentMatch{}, false, err
	}
	return m, true, nil
}

// Presence is used only to distinguish a removed save target from a pending
// handshake. Visibility and authority always use ResolveOfcmMapKey.
func (d *DB) OfcmDestinationInstalled(ctx context.Context, key string) (bool, error) {
	var present int
	err := d.SQL.QueryRowContext(ctx, `SELECT EXISTS (
 SELECT 1 FROM ofcm_content_definition d
 JOIN ofcm_mod_install mi ON mi.mod_id=d.mod_id
 WHERE mi.enabled=1 AND d.kind='map'
 AND d.content_hash=COALESCE(NULLIF(mi.contract_hash,''),NULLIF(mi.server_hash,''))
 AND json_extract(d.properties_json,'$.mapKey')=?
 AND json_extract(d.properties_json,'$.travelMode')='independent')`, key).Scan(&present)
	if err != nil && isMissingOfcmTable(err) {
		return false, nil
	}
	return present == 1, err
}
