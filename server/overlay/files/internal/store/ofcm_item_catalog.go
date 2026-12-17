package store

import (
	"context"
	"database/sql"
	"fmt"
	"strings"
	"time"
)

// OfcmItemCatalog is stateless. Each request supplies its own player and the
// exact DB or transaction from which to read the current binding.
type OfcmItemCatalog struct{}

func WithItemOwner(ctx context.Context, userID int64) context.Context {
	if ctx == nil {
		ctx = context.Background()
	}
	if userID > 0 && ItemCatalogOwner(ctx) == userID {
		return ctx
	}
	return WithItemCatalog(ctx, userID, OfcmItemCatalog{})
}

func ItemOwnerFromContext(ctx context.Context) int64 {
	if ctx == nil {
		return 0
	}
	return ItemCatalogOwner(ctx)
}

const ofcmDefColumns = `n.numeric_id, d.item_id, d.category, d.kind, d.brand, d.attrs_json, d.content_hash`
const ofcmActiveDefs = `
	FROM ofcm_player_item_numeric n
	JOIN gw_ofcm_binding b ON b.userid=n.userid AND b.content_hash=n.content_hash
	JOIN ofcm_item_definition d ON d.content_hash=n.content_hash AND d.item_id=n.item_id
	WHERE n.userid=? AND b.accepted=1 AND b.expires_at>=?`

func (OfcmItemCatalog) ByNumericID(ctx context.Context, q ItemQuery, owner, id int64) (*ItemDef, error) {
	return scanOfcmItemDefRow(q.QueryRowContext(ctx, "SELECT "+ofcmDefColumns+ofcmActiveDefs+
		" AND n.numeric_id=? ORDER BY b.updated_at DESC LIMIT 1", owner, time.Now().Unix(), id))
}

func (OfcmItemCatalog) ByItemID(ctx context.Context, q ItemQuery, owner int64, id string) (*ItemDef, error) {
	id = strings.TrimSpace(id)
	if owner <= 0 || id == "" {
		return nil, sql.ErrNoRows
	}
	return scanOfcmItemDefRow(q.QueryRowContext(ctx, "SELECT "+ofcmDefColumns+ofcmActiveDefs+
		" AND n.item_id=? ORDER BY b.updated_at DESC LIMIT 1", owner, time.Now().Unix(), id))
}

// Keep creation-time attributes. Only the outgoing number follows a compatible
// active binding. A missing origin may use the system ID, never a recycled number.
func (c OfcmItemCatalog) ForItem(ctx context.Context, q ItemQuery, owner int64, it *Item) (*ItemDef, error) {
	row := q.QueryRowContext(ctx, `
		SELECT CASE WHEN live.category=d.category AND live.config_type=d.config_type
		            THEN n.numeric_id ELSE ? END,
		       d.item_id, d.category, d.kind, d.brand, d.attrs_json, d.content_hash
		  FROM ofcm_item_origin o
		  JOIN ofcm_item_definition d ON d.content_hash=o.content_hash AND d.item_id=o.item_id
		  LEFT JOIN gw_ofcm_binding b ON b.userid=? AND b.accepted=1 AND b.expires_at>=?
		  LEFT JOIN ofcm_player_item_numeric n
		    ON n.userid=b.userid AND n.content_hash=b.content_hash AND n.item_id=o.item_id
		  LEFT JOIN ofcm_item_definition live ON live.content_hash=n.content_hash AND live.item_id=n.item_id
		 WHERE o.guid=?`, it.NumericID, owner, time.Now().Unix(), strings.TrimSpace(it.GUID))
	def, err := scanOfcmItemDefRow(row)
	if err == sql.ErrNoRows {
		return c.ByItemID(ctx, q, owner, it.ItemID)
	}
	return def, err
}

func (OfcmItemCatalog) Categories(ctx context.Context, q ItemQuery, owner int64, ids []int64) (map[int64]int64, error) {
	marks := make([]string, len(ids))
	args := []any{owner, time.Now().Unix()}
	for i, id := range ids {
		marks[i] = "?"
		args = append(args, id)
	}
	rows, err := q.QueryContext(ctx, "SELECT n.numeric_id, d.category"+ofcmActiveDefs+
		" AND n.numeric_id IN ("+strings.Join(marks, ",")+")", args...)
	if isMissingOfcmTable(err) {
		return nil, nil
	}
	if err != nil {
		return nil, err
	}
	defer rows.Close()
	out := make(map[int64]int64, len(ids))
	for rows.Next() {
		var id, cat int64
		if err := rows.Scan(&id, &cat); err != nil {
			return nil, err
		}
		out[id] = cat
	}
	return out, rows.Err()
}

func (OfcmItemCatalog) ListByCategory(ctx context.Context, q ItemQuery, owner, category int64) ([]*ItemDef, error) {
	rows, err := q.QueryContext(ctx, "SELECT "+ofcmDefColumns+ofcmActiveDefs+
		" AND d.category=? ORDER BY n.numeric_id", owner, time.Now().Unix(), category)
	if isMissingOfcmTable(err) {
		return nil, nil
	}
	if err != nil {
		return nil, err
	}
	defer rows.Close()
	var out []*ItemDef
	for rows.Next() {
		def, err := scanOfcmItemDefRow(rows)
		if err != nil {
			return nil, err
		}
		out = append(out, def)
	}
	return out, rows.Err()
}

func scanOfcmItemDefRow(row interface{ Scan(...any) error }) (*ItemDef, error) {
	def := &ItemDef{}
	var hash string
	if err := row.Scan(&def.NumericID, &def.ItemID, &def.Category, &def.Kind,
		&def.Brand, &def.AttrsJSON, &hash); err != nil {
		if isMissingOfcmTable(err) {
			return nil, sql.ErrNoRows
		}
		return nil, err
	}
	def.Origin = OfcmItemOrigin(hash)
	return def, nil
}

// OfcmItemOrigin carries the immutable pack identity between construction and INSERT.
type OfcmItemOrigin string

func (d *ItemDef) OfcmHash() string {
	origin, _ := d.Origin.(OfcmItemOrigin)
	return string(origin)
}

func (o OfcmItemOrigin) Record(ctx context.Context, tx SQLExecer, guid, itemID string) error {
	if o == "" || guid == "" || itemID == "" {
		return fmt.Errorf("invalid OFCM item origin")
	}
	return requireItemWrite(tx.ExecContext(ctx, `
		INSERT INTO ofcm_item_origin(guid,content_hash,item_id,created_at) VALUES(?,?,?,?)
		ON CONFLICT(guid) DO UPDATE SET content_hash=excluded.content_hash,item_id=excluded.item_id`,
		guid, string(o), itemID, time.Now().Unix()))
}

// Packs may differ only because an unrelated Mod changed. Compare the actual
// definitions, including assets, and never assume a missing origin is compatible.
func (o OfcmItemOrigin) CanMerge(ctx context.Context, q ItemQuery, guid string) (bool, error) {
	var compatible bool
	err := q.QueryRowContext(ctx, `SELECT EXISTS(
		SELECT 1 FROM item i
		  JOIN ofcm_item_origin o ON o.guid=i.guid AND o.item_id=i.item_id
		  JOIN ofcm_item_definition src ON src.content_hash=o.content_hash AND src.item_id=o.item_id
		  JOIN ofcm_item_definition cur ON cur.content_hash=? AND cur.item_id=src.item_id
		 WHERE i.guid=?
		   AND src.category=cur.category AND src.config_type=cur.config_type
		   AND src.kind=cur.kind AND src.brand=cur.brand
		   AND src.attrs_json=cur.attrs_json AND src.config_json=cur.config_json
		   AND src.asset_ids_json=cur.asset_ids_json)`, string(o), guid).Scan(&compatible)
	return compatible, err
}
