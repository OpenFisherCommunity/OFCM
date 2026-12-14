package gameserver

import (
	"context"
	"testing"
	"time"

	"rf4server/internal/config"
	"rf4server/internal/logging"
	"rf4server/internal/ofcmschema"
)

// OFCM 权威传送：免旅费落位 + 当前地图缓存同步；无会话时报错。
func TestTeleportOfcmPlayerMovesAuthoritatively(t *testing.T) {
	db := openItemTestDB(t)
	ctx := context.Background()
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	const uid int64 = 1000001
	if _, err := db.EnsureProfile(ctx, uid); err != nil {
		t.Fatal(err)
	}
	if _, err := db.SQL.ExecContext(ctx, `UPDATE profile SET silver=100 WHERE uid=?`, uid); err != nil {
		t.Fatal(err)
	}
	srv := NewServer(config.Game{}, logging.Discard(), nil)
	srv.SetDB(db)
	sess := locationTestSession(srv, uid)
	srv.sessions[sess.ID] = sess

	result, err := srv.TeleportOfcmPlayer(ctx, uid, "level_004_torfyanoe_ozero", 7)
	if err != nil {
		t.Fatal(err)
	}
	if result.Level != "level_004_torfyanoe_ozero" || result.Spot != 7 || result.Charged {
		t.Fatalf("result=%+v", result)
	}
	loc, err := db.GetPlayerLocation(ctx, uid)
	if err != nil || loc == nil || loc.LevelKey != "level_004_torfyanoe_ozero" || loc.Spot != 7 {
		t.Fatalf("teleport 未落库: loc=%+v err=%v", loc, err)
	}
	if got := srv.currentLevel(uid); got != "level_004_torfyanoe_ozero" {
		t.Fatalf("currentLevel=%q", got)
	}
	var silver int64
	if err := db.SQL.QueryRowContext(ctx, `SELECT silver FROM profile WHERE uid=?`, uid).Scan(&silver); err != nil {
		t.Fatal(err)
	}
	if silver != 100 {
		t.Fatalf("传送不应扣款: silver=%d", silver)
	}

	if _, err := srv.TeleportOfcmPlayer(ctx, uid, "unknown_ofcm_destination", 2); err == nil {
		t.Fatal("unknown destination should fail before travel")
	}
	if loc, err := db.GetPlayerLocation(ctx, uid); err != nil || loc == nil ||
		loc.LevelKey != result.Level || loc.Spot != result.Spot || srv.currentLevel(uid) != result.Level {
		t.Fatalf("rejected destination changed the player location: %+v err=%v", loc, err)
	}

	if _, err := srv.TeleportOfcmPlayer(ctx, uid, "", 3); err != nil {
		t.Fatalf("同图换钓点失败: %v", err)
	}
	if loc, _ := db.GetPlayerLocation(ctx, uid); loc == nil || loc.Spot != 3 ||
		loc.LevelKey != "level_004_torfyanoe_ozero" {
		t.Fatalf("同图换钓点未落库: %+v", loc)
	}

	if _, err := srv.TeleportOfcmPlayer(ctx, 9999999, "level_004_torfyanoe_ozero", 1); err == nil {
		t.Fatal("无会话玩家应报 session_not_found")
	}
}

// 绑定声明 player.teleport 的 Mod 后，切图结算免旅费；未绑定的玩家仍按原价扣款。
func TestTravelFeeWaivedForTeleportBoundPlayers(t *testing.T) {
	db := openItemTestDB(t)
	ctx := context.Background()
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	const uid int64 = 1000002
	if _, err := db.EnsureProfile(ctx, uid); err != nil {
		t.Fatal(err)
	}
	if _, err := db.SQL.ExecContext(ctx, `UPDATE profile SET silver=10000 WHERE uid=?`, uid); err != nil {
		t.Fatal(err)
	}
	target := "level_004_torfyanoe_ozero"
	cost := placeTravelCost(target)
	if cost <= 0 {
		t.Fatalf("测试假设跨湖有旅费，实得 %d", cost)
	}

	now := float64(time.Now().Unix())
	if _, err := db.SQL.ExecContext(ctx, `
		INSERT INTO ofcm_mod_install(mod_id, version, protocol, contract_hash, server_hash,
		                             expected_client_hash, capabilities_json, manifest_json, enabled,
		                             installed_at, updated_at)
		VALUES('community.tp', '1.0.0', 'ofcm.mod.v1', '', '', '', '["player.teleport"]', '{}', 1, ?, ?)`,
		now, now); err != nil {
		t.Fatal(err)
	}
	if _, err := db.SQL.ExecContext(ctx, `
		INSERT INTO gw_ofcm_binding(userid, api_version, client_id, content_hash, mods_json,
		                            capabilities_json, accepted, reason, updated_at, expires_at)
		VALUES(?, 'ofcm.v1', 'test', 'tp-pack', '[{"id":"community.tp","version":"1.0.0"}]', '[]', 1, '', ?, ?)`,
		uid, now, float64(time.Now().Add(time.Hour).Unix())); err != nil {
		t.Fatal(err)
	}
	srv := newLocationTestServer(t, db)
	if !srv.OfcmTeleportBound(ctx, uid) {
		t.Fatal("绑定传送 Mod 后 OfcmTeleportBound 应为真")
	}
	if srv.OfcmTeleportBound(ctx, 1000003) {
		t.Fatal("未绑定玩家 OfcmTeleportBound 应为假")
	}

	// 免旅费判定经 settleTravelTx 验证（与 1/14 共用同一核心）。
	charged, err := settleTravelTx(ctx, srv, uid, target, sceneForLevel(target), 5, true)
	if err != nil {
		t.Fatal(err)
	}
	if charged {
		t.Fatal("绑定了传送 Mod 的玩家跨湖不应扣款")
	}
	var silver int64
	if err := db.SQL.QueryRowContext(ctx, `SELECT silver FROM profile WHERE uid=?`, uid).Scan(&silver); err != nil {
		t.Fatal(err)
	}
	if silver != 10000 {
		t.Fatalf("免旅费通行后余额不应变化: silver=%d", silver)
	}

	// 未绑定的普通玩家仍按原价扣款。
	const plain int64 = 1000003
	if _, err := db.EnsureProfile(ctx, plain); err != nil {
		t.Fatal(err)
	}
	if _, err := db.SQL.ExecContext(ctx, `UPDATE profile SET silver=10000 WHERE uid=?`, plain); err != nil {
		t.Fatal(err)
	}
	charged, err = settleTravelTx(ctx, srv, plain, target, sceneForLevel(target), 5, true)
	if err != nil {
		t.Fatal(err)
	}
	if !charged {
		t.Fatal("未绑定玩家跨湖应扣款")
	}
	if err := db.SQL.QueryRowContext(ctx, `SELECT silver FROM profile WHERE uid=?`, plain).Scan(&silver); err != nil {
		t.Fatal(err)
	}
	if silver != 10000-cost {
		t.Fatalf("普通玩家应扣旅费 %d: silver=%d", cost, silver)
	}
}
