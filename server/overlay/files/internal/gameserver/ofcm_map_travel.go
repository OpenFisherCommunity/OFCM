package gameserver

import (
	"encoding/json"
	"fmt"

	"rf4server/internal/store"
)

// Original maps never depend on a database query or a Mod declaration.
func (s *Server) mapDestination(uid int64, key string) (store.OfcmMapTravel, bool, error) {
	if validLevelKey(key) {
		return store.OfcmMapTravel{LevelKey: key, SceneName: sceneForLevel(key), TemplateKey: key}, true, nil
	}
	if s == nil || s.DB == nil || s.DB.SQL == nil {
		return store.OfcmMapTravel{}, false, nil
	}
	ctx, cancel := newDBContext()
	defer cancel()
	return store.OfcmMapDestination(ctx, s.DB.SQL, uid, key)
}

// Decode a fresh tree. Reanchor while the original weather profile is still
// selected, then replace only the level identifier in the outgoing map.
func (s *Server) mapTree(uid int64, key string, nowUnix int64) (*irNode, error) {
	location, ok, err := s.mapDestination(uid, key)
	if err != nil {
		return nil, err
	}
	if !ok {
		return nil, fmt.Errorf("level_invalid: %s", key)
	}
	if location.TemplateKey == "" {
		return s.waterTree(uid, location.LevelKey, nowUnix)
	}
	maps, err := loadMapDefs()
	if err != nil {
		return nil, err
	}
	var root irNode
	if err := json.Unmarshal(maps[location.TemplateKey], &root); err != nil {
		return nil, err
	}
	if err := materializeIR(&root); err != nil {
		return nil, err
	}
	if root.Class != "dobfogbcggd" || len(root.Fields) == 0 || root.Fields[0].F != "str" {
		return nil, fmt.Errorf("invalid map template %q", location.TemplateKey)
	}
	reanchorWeather(&root, nowUnix)
	if location.MapID != "" {
		root.Fields[0].V, err = json.Marshal(location.LevelKey)
		if err != nil {
			return nil, err
		}
	}
	return &root, nil
}

// Never use an unavailable explicit destination as a request to travel home.
func requestedMap(ctx *Ctx, key string) (store.OfcmMapTravel, bool) {
	dest, ok, err := ctx.Sess.Srv.mapDestination(ctx.Sess.Userid, key)
	if err != nil || !ok {
		ctx.Log.Warn("OFCM map unavailable", "level", key, "err", err)
		ctx.ReplyFailure("System.InvalidOperationException", "level_invalid: "+key)
		return store.OfcmMapTravel{}, false
	}
	return dest, true
}

// Independent scenes can still report the template's native fishing zone.
// Only successful travel and validated profile restores populate this cache.
// Never resolve a destination in the per-frame fishing path.
func (s *Server) independentFishingLevel(uid int64) string {
	if s != nil && uid > 0 {
		if level, ok := s.levelByUID(uid); ok && level != "" && !validLevelKey(level) {
			return level
		}
	}
	return ""
}

// Fishing reports a scene name on some clients. Weather and map rosters
// are stored under the server location key.
func (s *Server) ofcmFishingLevel(uid int64, loc string) string {
	if s == nil || s.DB == nil || uid <= 0 || validLevelKey(loc) {
		return loc
	}
	if dest, ok, err := s.mapDestination(uid, loc); err == nil && ok {
		return dest.LevelKey
	}
	return loc
}
