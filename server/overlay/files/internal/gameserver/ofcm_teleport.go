package gameserver

import (
	"context"
	"fmt"
	"strings"
	"time"

	"rf4server/internal/proto"
)

// OfcmTeleportResult 是 OFCM 传送桥的结果视图，经 tunnel RPC 返回给 gateway。
type OfcmTeleportResult struct {
	UserID  int64  `json:"userId"`
	Level   string `json:"level"`
	Scene   string `json:"scene"`
	Spot    int64  `json:"spot"`
	Charged bool   `json:"charged"`
}

// OfcmTeleportBound 判断玩家当前绑定的已安装 Mod 中是否有声明
// player.teleport 服务端能力的。命中后原版 1/14 切图跨湖免旅费。
func (s *Server) OfcmTeleportBound(ctx context.Context, uid int64) bool {
	if s == nil || s.DB == nil || uid <= 0 {
		return false
	}
	bound, err := s.DB.OfcmUserHasTeleportCapability(ctx, uid)
	return err == nil && bound
}

// TeleportOfcmPlayer 把玩家权威地移动到指定地图/钓点（免旅费）。
// 提交位置与游程状态后向在线会话推送切图响应体。
// levelKey 为空时使用玩家当前所在地图（同图换钓点）。
func (s *Server) TeleportOfcmPlayer(ctx context.Context, userID int64, levelKey string, spot int64) (OfcmTeleportResult, error) {
	return s.TeleportOfcmMap(ctx, userID, levelKey, spot, "", "")
}

// TeleportOfcmMap also checks that an RPC's content ID owns the dynamic destination.
func (s *Server) TeleportOfcmMap(ctx context.Context, userID int64, levelKey string, spot int64, modID, mapID string) (OfcmTeleportResult, error) {
	var result OfcmTeleportResult
	if spot < 0 || spot > 1<<32-1 {
		return result, fmt.Errorf("invalid travel spot")
	}
	if s == nil || s.DB == nil {
		return result, fmt.Errorf("store unavailable")
	}
	result.UserID = userID
	sessions := s.sessionsForUID(userID)
	if len(sessions) == 0 {
		return result, fmt.Errorf("session_not_found")
	}
	sess := sessions[0]
	key := strings.TrimSpace(levelKey)
	if key == "" {
		key = s.currentLevel(userID)
		if key == "" {
			key = travelLevelKey("")
		}
	}
	dest, found, err := s.mapDestination(userID, key)
	if err != nil {
		return result, err
	}
	if !found {
		return result, fmt.Errorf("level_invalid: unknown OFCM destination %q", key)
	}
	if dest.MapID != "" && mapID != "" && (mapID != dest.MapID || modID != dest.ModID) {
		return result, fmt.Errorf("content_mod_mismatch")
	}
	key, scene := dest.LevelKey, dest.SceneName
	oldLevel := s.currentLevel(userID)
	nowUnix := time.Now().Unix()
	// Build before settling so a bad template never commits a player move.
	if _, err := s.buildTravelBodyAt(sess, key, nowUnix); err != nil {
		return result, fmt.Errorf("level_invalid: %w", err)
	}
	cctx := sess.pushCtx()
	charged, err := settleTravelTx(cctx, s, userID, key, scene, spot, false)
	if err != nil {
		return result, err
	}
	s.moveLocationMember(userID, oldLevel, key)
	sess.rememberWeather(key, nowUnix)
	if s.startTripTimers(cctx, userID, key) {
		sess.Push2_1()
	}
	s.syncTripEquipment(cctx, userID, key)

	// 向客户端推送 1/14 切图响应体：vanilla 客户端按切图响应完成角色重定位
	// 与场景切换（与玩家在地图 UI 上点击钓点的行为一致）。客户端若不接受
	// 未请求的 1/14 帧，此推送被静默忽略——位置已在服务端提交，重登后恢复。
	if raw, buildErr := s.buildTravelBodyAt(sess, key, nowUnix); buildErr == nil {
		if value, _, decodeErr := proto.DecodeValue(raw, 0, s.table); decodeErr == nil {
			for _, session := range s.sessionsForUID(userID) {
				session.Push(1, 14, value)
			}
		}
	}
	result = OfcmTeleportResult{UserID: userID, Level: key, Scene: scene, Spot: spot, Charged: charged}
	return result, nil
}
