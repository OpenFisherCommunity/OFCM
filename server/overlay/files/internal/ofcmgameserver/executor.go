package ofcmgameserver

import (
	"context"
	"database/sql"
	"encoding/json"
	"fmt"
	"strings"
	"time"

	"rf4server/internal/gameserver"
)

type Executor struct {
	server *gameserver.Server
}

func NewExecutor(server *gameserver.Server) *Executor {
	return &Executor{server: server}
}

func (e *Executor) ExecuteServerAction(ctx context.Context, modID, actionType string, payload json.RawMessage) error {
	if e == nil || e.server == nil {
		return fmt.Errorf("gameserver unavailable")
	}
	switch strings.ToLower(strings.TrimSpace(actionType)) {
	case "grantitem":
		var value struct {
			UserID    int64  `json:"userId"`
			ItemID    string `json:"itemId"`
			Container string `json:"container"`
			Count     int64  `json:"count"`
		}
		if err := json.Unmarshal(payload, &value); err != nil {
			return err
		}
		if err := e.requirePlayerBound(ctx, modID, value.UserID); err != nil {
			return err
		}
		return e.server.GrantModItem(ctx, value.UserID, value.ItemID, value.Container, value.Count)
	case "consumeitem":
		var value struct {
			UserID int64  `json:"userId"`
			GUID   string `json:"guid"`
			Count  int64  `json:"count"`
		}
		if err := json.Unmarshal(payload, &value); err != nil {
			return err
		}
		if err := e.requirePlayerBound(ctx, modID, value.UserID); err != nil {
			return err
		}
		return e.server.ConsumeModItem(ctx, value.UserID, value.GUID, value.Count)
	case "sendchat", "sendnotification":
		var value struct {
			UserID  int64  `json:"userId"`
			Message string `json:"message"`
		}
		if err := json.Unmarshal(payload, &value); err != nil {
			return err
		}
		if err := e.requirePlayerBound(ctx, modID, value.UserID); err != nil {
			return err
		}
		return e.server.SendModChat(value.UserID, value.Message)
	case "setmodstate":
		return e.setModState(ctx, modID, payload)
	default:
		return fmt.Errorf("unsupported server action: %s", actionType)
	}
}

func (e *Executor) modScope(ctx context.Context, modID string) (string, error) {
	var raw string
	err := e.server.DB.SQL.QueryRowContext(ctx,
		`SELECT manifest_json FROM ofcm_mod_install WHERE mod_id=?`, modID).Scan(&raw)
	if err == sql.ErrNoRows {
		return "player", nil
	}
	if err != nil {
		return "", err
	}
	var manifest struct {
		Scope string `json:"scope"`
	}
	if err := json.Unmarshal([]byte(raw), &manifest); err != nil {
		return "", fmt.Errorf("read Mod scope: %w", err)
	}
	if strings.TrimSpace(manifest.Scope) == "" {
		return "player", nil
	}
	return strings.ToLower(strings.TrimSpace(manifest.Scope)), nil
}

func (e *Executor) requirePlayerBound(ctx context.Context, modID string, userID int64) error {
	if userID <= 0 {
		return fmt.Errorf("invalid Mod action user")
	}
	scope, err := e.modScope(ctx, modID)
	if err != nil {
		return err
	}
	if scope == "global" {
		return nil
	}
	bound, err := e.playerBoundToMod(ctx, userID, modID)
	if err != nil {
		return err
	}
	if !bound {
		return fmt.Errorf("player %d is not bound to Mod %s", userID, modID)
	}
	return nil
}

func (e *Executor) playerBoundToMod(ctx context.Context, userID int64, modID string) (bool, error) {
	var modsJSON string
	err := e.server.DB.SQL.QueryRowContext(ctx, `
		SELECT mods_json FROM gw_ofcm_binding
		 WHERE userid=? AND accepted=1 AND expires_at>=?`,
		userID, float64(time.Now().Unix())).Scan(&modsJSON)
	if err == sql.ErrNoRows {
		return false, nil
	}
	if err != nil {
		return false, err
	}
	var mods []struct {
		ID string `json:"id"`
	}
	if err := json.Unmarshal([]byte(modsJSON), &mods); err != nil {
		return false, err
	}
	for _, mod := range mods {
		if strings.EqualFold(strings.TrimSpace(mod.ID), modID) {
			return true, nil
		}
	}
	return false, nil
}
func (e *Executor) setModState(ctx context.Context, modID string, payload json.RawMessage) error {
	scope, err := e.modScope(ctx, modID)
	if err != nil {
		return err
	}
	if scope != "global" {
		return fmt.Errorf("setModState requires global Mod scope")
	}
	var value struct {
		Namespace string          `json:"namespace"`
		Key       string          `json:"key"`
		Value     json.RawMessage `json:"value"`
	}
	if err := json.Unmarshal(payload, &value); err != nil {
		return err
	}
	modID = strings.TrimSpace(modID)
	namespace := strings.TrimSpace(value.Namespace)
	key := strings.TrimSpace(value.Key)
	if modID == "" || namespace == "" || key == "" || len(namespace) > 128 || len(key) > 256 {
		return fmt.Errorf("invalid Mod state key")
	}
	raw := value.Value
	if len(raw) == 0 || string(raw) == "null" {
		raw = json.RawMessage("{}")
	}
	var object map[string]any
	if err := json.Unmarshal(raw, &object); err != nil || object == nil {
		return fmt.Errorf("Mod state must be a JSON object")
	}
	_, err = e.server.DB.SQL.ExecContext(ctx, `
		INSERT INTO ofcm_mod_state(mod_id,namespace,state_key,value_json,updated_at)
		VALUES(?,?,?,?,?)
		ON CONFLICT(mod_id,namespace,state_key) DO UPDATE SET
		  value_json=excluded.value_json, updated_at=excluded.updated_at`,
		modID, namespace, key, string(raw), float64(time.Now().Unix()))
	return err
}

var _ gameserver.ServerActionExecutor = (*Executor)(nil)
