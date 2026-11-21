package gameserver

import (
	"context"
	"testing"
	"time"

	"rf4server/internal/config"
	"rf4server/internal/logging"
	"rf4server/internal/ofcmschema"
	"rf4server/internal/store"
)

func TestPurchaseOfcmShopItemIsAtomic(t *testing.T) {
	db := openItemTestDB(t)
	ctx := context.Background()
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	const uid int64 = 1000001
	if _, err := db.EnsureProfile(ctx, uid); err != nil {
		t.Fatal(err)
	}
	if _, err := db.SQL.ExecContext(ctx, `UPDATE profile SET silver=1000,gold=50 WHERE uid=?`, uid); err != nil {
		t.Fatal(err)
	}
	seedVisibleOfcmShop(t, db, uid, "shop-pack", "community.test", "ofcm_test_shop",
		`{"items":[{"id":"test_item","itemId":"mono_15065","displayName":"Test Item","price":100,"currency":"silver"}]}`)
	srv := NewServer(config.Game{}, logging.Discard(), nil)
	srv.SetDB(db)
	result, err := srv.PurchaseOfcmShopItem(ctx, uid, "community.test", "ofcm_test_shop", "test_item", 1)
	if err != nil {
		t.Fatal(err)
	}
	if result.ChargedSilver != 100 || result.ChargedGold != 0 || result.ItemGUID == "" {
		t.Fatalf("result=%+v", result)
	}
	var silver, gold, items, txns int64
	if err := db.SQL.QueryRowContext(ctx, `SELECT silver,gold FROM profile WHERE uid=?`, uid).Scan(&silver, &gold); err != nil {
		t.Fatal(err)
	}
	if err := db.SQL.QueryRowContext(ctx, `SELECT COUNT(*) FROM item WHERE uid=? AND item_id='mono_15065'`, uid).Scan(&items); err != nil {
		t.Fatal(err)
	}
	if err := db.SQL.QueryRowContext(ctx, `SELECT COUNT(*) FROM txn WHERE uid=? AND kind='ofcm_shop_buy'`, uid).Scan(&txns); err != nil {
		t.Fatal(err)
	}
	if silver != 900 || gold != 50 || items != 1 || txns != 1 {
		t.Fatalf("silver=%d gold=%d items=%d txns=%d", silver, gold, items, txns)
	}
}

func TestPurchaseOfcmShopItemInsufficientFundsLeavesNoItem(t *testing.T) {
	db := openItemTestDB(t)
	ctx := context.Background()
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	const uid int64 = 1000001
	if _, err := db.EnsureProfile(ctx, uid); err != nil {
		t.Fatal(err)
	}
	if _, err := db.SQL.ExecContext(ctx, `UPDATE profile SET silver=10 WHERE uid=?`, uid); err != nil {
		t.Fatal(err)
	}
	seedVisibleOfcmShop(t, db, uid, "shop-pack", "community.test", "ofcm_test_shop",
		`{"items":[{"id":"test_item","itemId":"mono_15065","displayName":"Test Item","price":100,"currency":"silver"}]}`)
	srv := NewServer(config.Game{}, logging.Discard(), nil)
	srv.SetDB(db)
	if _, err := srv.PurchaseOfcmShopItem(ctx, uid, "community.test", "ofcm_test_shop", "test_item", 1); err == nil {
		t.Fatal("insufficient funds should fail")
	}
	var items, txns int64
	if err := db.SQL.QueryRowContext(ctx, `SELECT COUNT(*) FROM item WHERE uid=? AND item_id='mono_15065'`, uid).Scan(&items); err != nil {
		t.Fatal(err)
	}
	if err := db.SQL.QueryRowContext(ctx, `SELECT COUNT(*) FROM txn WHERE uid=? AND kind='ofcm_shop_buy'`, uid).Scan(&txns); err != nil {
		t.Fatal(err)
	}
	if items != 0 || txns != 0 {
		t.Fatalf("items=%d txns=%d", items, txns)
	}
}

func seedVisibleOfcmShop(t *testing.T, db *store.DB, uid int64, contentHash, modID, shopID, dataJSON string) {
	t.Helper()
	ctx := context.Background()
	now := float64(time.Now().Unix())
	if _, err := db.SQL.ExecContext(ctx, `
		INSERT INTO ofcm_content_definition(content_hash,content_id,mod_id,kind,display_name,
		                                    properties_json,data_json,updated_at)
		VALUES(?,?,?,?,?,?,?,?)`,
		contentHash, shopID, modID, "shop", shopID, `{}`, dataJSON, now); err != nil {
		t.Fatal(err)
	}
	if _, err := db.SQL.ExecContext(ctx, `
		INSERT INTO ofcm_shop(content_hash,shop_id,mod_id,display_name,data_json,updated_at)
		VALUES(?,?,?,?,?,?)`, contentHash, shopID, modID, shopID, dataJSON, now); err != nil {
		t.Fatal(err)
	}
	modsJSON := `[{"id":"` + modID + `","version":"1.0.0"}]`
	if _, err := db.SQL.ExecContext(ctx, `
		INSERT INTO gw_ofcm_binding(userid,api_version,client_id,content_hash,mods_json,capabilities_json,
		                            accepted,reason,updated_at,expires_at)
		VALUES(?,?,?,?,?,?,?,?,?,?)
		ON CONFLICT(userid) DO UPDATE SET content_hash=excluded.content_hash,mods_json=excluded.mods_json,
		  accepted=1,updated_at=excluded.updated_at,expires_at=excluded.expires_at`,
		uid, "ofcm.v1", "test", contentHash, modsJSON, `["content.items"]`, 1, "", now, now+3600); err != nil {
		t.Fatal(err)
	}
}

func TestPurchaseOfcmShopRejectsUnboundPlayer(t *testing.T) {
	db := openItemTestDB(t)
	ctx := context.Background()
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	const ownerID int64 = 1000001
	seedVisibleOfcmShop(t, db, ownerID, "owner-pack", "community.owner", "private_shop",
		`{"items":[{"id":"test_item","itemId":"mono_15065","displayName":"Test Item","price":100,"currency":"silver"}]}`)
	srv := NewServer(config.Game{}, logging.Discard(), nil)
	srv.SetDB(db)
	if _, err := srv.PurchaseOfcmShopItem(ctx, 2000002, "community.owner", "private_shop", "test_item", 1); err == nil || err.Error() != "shop_not_found" {
		t.Fatalf("unbound buyer err=%v", err)
	}
}
