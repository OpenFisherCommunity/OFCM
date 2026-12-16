package gameserver

import (
	"context"
	"database/sql"

	"rf4server/internal/store"
)

type ofcmStackQuery interface {
	QueryRowContext(context.Context, string, ...any) *sql.Row
}

// The pack hash includes unrelated Mods. Compare the actual item definitions,
// not that hash or the numbers assigned by the current client. Missing origin
// data is not evidence that an older stack is safe to change.
func ofcmStackGUID(ctx context.Context, q ofcmStackQuery, uid int64, container, itemID, hash string) (string, error) {
	var guid string
	err := q.QueryRowContext(ctx, `
		SELECT i.guid
		  FROM item i
		  JOIN ofcm_item_origin o ON o.guid=i.guid AND o.item_id=i.item_id
		  JOIN ofcm_item_definition src ON src.content_hash=o.content_hash AND src.item_id=o.item_id
		  JOIN ofcm_item_definition cur ON cur.content_hash=? AND cur.item_id=src.item_id
		 WHERE i.uid=? AND i.container=? AND i.item_id=?
		   AND src.category=cur.category AND src.config_type=cur.config_type
		   AND src.kind=cur.kind AND src.brand=cur.brand
		   AND src.attrs_json=cur.attrs_json AND src.config_json=cur.config_json
		   AND src.asset_ids_json=cur.asset_ids_json
		 ORDER BY i.slot, i.created_ts, i.guid LIMIT 1`, hash, uid, container, itemID).Scan(&guid)
	if err == sql.ErrNoRows {
		return "", nil
	}
	return guid, err
}

func findMergeStackTx(ctx context.Context, tx *sql.Tx, prepared *store.Item) (*store.Item, error) {
	if prepared.OfcmContentHash == "" {
		return scanTxItem(tx.QueryRowContext(ctx, `SELECT `+txItemCols+`
			FROM item WHERE uid=? AND container=? AND item_id=?
			ORDER BY slot, created_ts, guid LIMIT 1`, prepared.UID, prepared.Container, prepared.ItemID))
	}
	guid, err := ofcmStackGUID(ctx, tx, prepared.UID, prepared.Container, prepared.ItemID, prepared.OfcmContentHash)
	if err != nil {
		return nil, err
	}
	if guid == "" {
		return nil, sql.ErrNoRows
	}
	return getOwnedItemTx(ctx, tx, prepared.UID, guid)
}
