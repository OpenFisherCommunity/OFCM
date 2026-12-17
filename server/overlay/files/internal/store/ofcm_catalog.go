package store

import (
	"context"
	"database/sql"
	"time"
)

type catalogKey struct{}

// WithLoginCatalog scopes outgoing inventory to this login. Keep server-side
// repair, storage and migration routines able to decode uninstalled items.
func WithLoginCatalog(ctx context.Context, epoch int64) context.Context {
	if epoch <= 0 {
		return ctx
	}
	return context.WithValue(ctx, catalogKey{}, epoch)
}

func loginEpoch(ctx context.Context) int64 {
	epoch, _ := ctx.Value(catalogKey{}).(int64)
	return epoch
}

// Native inventories need no handshake. A later login supersedes this one;
// stale or rejected bindings must never unlock a previous numeric catalog.
func (d *DB) LoginCatalogPending(ctx context.Context, uid int64) (bool, error) {
	epoch := loginEpoch(ctx)
	if epoch == 0 {
		return false, nil
	}
	var pending bool
	err := d.SQL.QueryRowContext(ctx, `
 SELECT EXISTS(SELECT 1 FROM item i JOIN ofcm_item_origin o ON i.guid=o.guid WHERE i.uid=?)
 AND NOT EXISTS(SELECT 1 FROM ofcm_login_catalog c JOIN gw_ofcm_binding b ON b.userid=c.userid
 WHERE c.userid=? AND (c.login_epoch>? OR (c.login_epoch=? AND
  (b.accepted=0 OR c.ready=1))))`, uid, uid, epoch, epoch).Scan(&pending)
	return pending, err
}

// The same predicate runs before counting, paging, and projecting individual
// instances. A new mod reusing an old numeric ID cannot impersonate the owner.
const visibleOrigin = ` AND (NOT EXISTS(SELECT 1 FROM ofcm_item_origin o WHERE o.guid=item.guid)
 OR EXISTS(
 SELECT 1 FROM ofcm_item_origin o
 JOIN ofcm_item_definition original ON original.content_hash=o.content_hash AND original.item_id=o.item_id
 JOIN ofcm_login_catalog c ON c.userid=item.uid AND c.login_epoch=? AND c.ready=1
 JOIN gw_ofcm_binding b ON b.userid=c.userid AND b.content_hash=c.content_hash AND b.accepted=1 AND b.expires_at>=?
 JOIN ofcm_player_item_numeric n ON n.userid=b.userid AND n.content_hash=b.content_hash AND n.item_id=o.item_id
 JOIN ofcm_item_definition live ON live.content_hash=n.content_hash AND live.item_id=n.item_id
 WHERE o.guid=item.guid AND o.item_id=item.item_id
 AND original.category=live.category AND original.config_type=live.config_type))`

func visibleInventory(ctx context.Context, query string, args []any) (string, []any) {
	if epoch := loginEpoch(ctx); epoch > 0 {
		return query + visibleOrigin, append(args, epoch, time.Now().Unix())
	}
	return query, args
}

func (d *DB) CheckLoginItem(ctx context.Context, it *Item) error {
	if loginEpoch(ctx) == 0 {
		return nil
	}
	// Purchases also project a not-yet-inserted row for preflight.
	query, args := visibleInventory(ctx, "SELECT 1 FROM item WHERE uid=? AND guid=?", []any{it.UID, it.GUID})
	var hidden bool
	err := d.SQL.QueryRowContext(ctx, "SELECT EXISTS(SELECT 1 FROM ofcm_item_origin WHERE guid=?) AND NOT EXISTS("+query+")", append([]any{it.GUID}, args...)...).Scan(&hidden)
	if err == nil && hidden {
		return sql.ErrNoRows
	}
	return err
}
