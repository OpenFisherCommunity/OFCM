package ofcmgateway

import (
	"context"
	"database/sql"
	"encoding/json"
	"errors"
	"fmt"
	"strings"
	"time"

	"rf4server/internal/ofcmcontent"
	"rf4server/internal/store"
)

// Persistence is the OFCM-owned database adapter. Core SQLiteStore does not
// need to expose OFCM-specific methods.
type Persistence struct {
	db *store.DB
}

func NewPersistence(db *store.DB) *Persistence {
	return &Persistence{db: db}
}

func (s *Persistence) SaveOfcmContentPack(ctx context.Context, contentHash string, request ofcmcontent.HandshakeRequest) error {
	if s == nil || s.db == nil || s.db.SQL == nil {
		return fmt.Errorf("OFCM store unavailable")
	}
	manifestJSON, err := json.Marshal(request)
	if err != nil {
		return err
	}
	modsJSON, err := json.Marshal(request.Mods)
	if err != nil {
		return err
	}
	capabilitiesJSON, err := json.Marshal(request.Capabilities)
	if err != nil {
		return err
	}
	items := make([]store.OfcmItemDef, 0, len(request.Items))
	for _, item := range request.Items {
		attrs := string(item.ServerAttributes)
		if attrs == "" {
			attrs = "{}"
		}
		if item.TemplateSystemID != "" {
			template, templateErr := s.db.GetItemDefByItemID(ctx, item.TemplateSystemID)
			if templateErr == nil && template != nil {
				merged := map[string]json.RawMessage{}
				if template.AttrsJSON != "" {
					if err := json.Unmarshal([]byte(template.AttrsJSON), &merged); err != nil || merged == nil {
						return fmt.Errorf("invalid template attributes for %s", item.SystemID)
					}
				}
				var override map[string]json.RawMessage
				if err := json.Unmarshal([]byte(attrs), &override); err != nil || override == nil {
					return fmt.Errorf("invalid overrides for %s", item.SystemID)
				}
				for key, value := range override {
					merged[key] = value
				}
				mergedJSON, err := json.Marshal(merged)
				if err != nil {
					return err
				}
				attrs = string(mergedJSON)
			}
		}
		configJSON, err := json.Marshal(map[string]any{
			"fields": item.ConfigFields, "templateSystemId": item.TemplateSystemID,
		})
		if err != nil {
			return err
		}
		assetsJSON, err := json.Marshal(item.AssetIDs)
		if err != nil {
			return err
		}
		items = append(items, store.OfcmItemDef{
			ItemID: item.SystemID, NumericID: item.NumericID, ContentHash: contentHash,
			DisplayName: item.DisplayName, Category: item.CategoryID, Kind: item.Kind, Brand: item.Brand,
			ConfigType: item.ConfigType, AttrsJSON: attrs, ConfigJSON: string(configJSON),
			AssetIDsJSON: string(assetsJSON),
		})
	}
	if err := s.db.SaveOfcmContentPack(ctx, store.OfcmContentPack{
		ContentHash: contentHash, APIVersion: request.APIVersion, ClientID: request.ClientID,
		ModsJSON: string(modsJSON), CapabilitiesJSON: string(capabilitiesJSON), ManifestJSON: string(manifestJSON),
	}, items); err != nil {
		return err
	}
	definitions := make([]store.OfcmContentDefinition, 0, len(request.Content))
	for _, definition := range request.Content {
		properties, err := json.Marshal(definition.Properties)
		if err != nil {
			return err
		}
		data := definition.Data
		if len(data) == 0 {
			data = json.RawMessage("{}")
		}
		definitions = append(definitions, store.OfcmContentDefinition{
			ContentHash: contentHash, ContentID: definition.ID, ModID: definition.OwnerModID,
			Kind: definition.Kind, DisplayName: definition.DisplayName,
			PropertiesJSON: string(properties), DataJSON: string(data),
		})
	}
	return s.db.SaveOfcmContentDefinitions(ctx, contentHash, definitions)
}

func (s *Persistence) MapExists(ctx context.Context, userID int64, mapID string) bool {
	if s == nil || s.db == nil {
		return false
	}
	_, found, err := s.db.ResolveOfcmContent(ctx, userID, mapID, "map")
	return err == nil && found
}

func (s *Persistence) ShopExists(ctx context.Context, userID int64, shopID string) bool {
	if s == nil || s.db == nil {
		return false
	}
	_, found, err := s.db.ResolveOfcmShop(ctx, userID, shopID)
	return err == nil && found
}

type ShopDefinition struct {
	ContentHash string
	ShopID      string
	ModID       string
	DisplayName string
	DataJSON    string
}

type POIDefinition struct {
	ContentHash    string
	MapID          string
	ModID          string
	POIID          string
	Kind           string
	Interaction    string
	PropertiesJSON string
}

func (s *Persistence) GetShop(ctx context.Context, userID int64, shopID string) (ShopDefinition, bool) {
	if s == nil || s.db == nil {
		return ShopDefinition{}, false
	}
	shop, found, err := s.db.ResolveOfcmShop(ctx, userID, shopID)
	if err != nil || !found {
		return ShopDefinition{}, false
	}
	return ShopDefinition{
		ContentHash: shop.ContentHash, ShopID: shop.ShopID, ModID: shop.ModID,
		DisplayName: shop.DisplayName, DataJSON: shop.DataJSON,
	}, true
}

func (s *Persistence) GetPOI(ctx context.Context, userID int64, mapID, poiID string) (POIDefinition, bool) {
	if s == nil || s.db == nil {
		return POIDefinition{}, false
	}
	poi, found, err := s.db.ResolveOfcmPOI(ctx, userID, mapID, poiID)
	if err != nil || !found {
		return POIDefinition{}, false
	}
	return POIDefinition{
		ContentHash: poi.ContentHash, MapID: poi.MapID, ModID: poi.ModID, POIID: poi.POIID, Kind: poi.Kind,
		Interaction: poi.Interaction, PropertiesJSON: poi.PropertiesJSON,
	}, true
}

func (s *Persistence) POIExists(ctx context.Context, userID int64, mapID, poiID string) bool {
	_, found := s.GetPOI(ctx, userID, mapID, poiID)
	return found
}

type HookStatusUpdate struct {
	HookID  string
	State   string
	Detail  string
	Address string
}

func (s *Persistence) SaveHookStatuses(ctx context.Context, userID int64, modID string, statuses []HookStatusUpdate) error {
	if s == nil || s.db == nil || s.db.SQL == nil || userID <= 0 || strings.TrimSpace(modID) == "" || len(statuses) == 0 {
		return fmt.Errorf("invalid hook status update")
	}
	tx, err := s.db.SQL.BeginTx(ctx, nil)
	if err != nil {
		return err
	}
	defer tx.Rollback()
	now := float64(time.Now().Unix())
	for _, status := range statuses {
		if _, err := tx.ExecContext(ctx, `
			INSERT INTO ofcm_hook_status(userid,mod_id,hook_id,state,detail,address,updated_at)
			VALUES(?,?,?,?,?,?,?)
			ON CONFLICT(userid,mod_id,hook_id) DO UPDATE SET
			  state=excluded.state, detail=excluded.detail, address=excluded.address,
			  updated_at=excluded.updated_at`,
			userID, strings.TrimSpace(modID), status.HookID, status.State,
			status.Detail, status.Address, now); err != nil {
			return err
		}
	}
	return tx.Commit()
}

func (s *Persistence) ModScope(ctx context.Context, modID string) (string, error) {
	if s == nil || s.db == nil {
		return "", fmt.Errorf("OFCM store unavailable")
	}
	return s.db.OfcmModScope(ctx, modID)
}

func (s *Persistence) UserBoundToMod(ctx context.Context, userID int64, modID string) (bool, error) {
	if s == nil || s.db == nil {
		return false, fmt.Errorf("OFCM store unavailable")
	}
	return s.db.OfcmUserBoundToMod(ctx, userID, modID)
}

func (s *Persistence) SaveOfcmBinding(ctx context.Context, binding ofcmcontent.Binding, ttl time.Duration) error {
	if s == nil || s.db == nil || s.db.SQL == nil {
		return fmt.Errorf("OFCM store unavailable")
	}
	mods, err := json.Marshal(binding.Mods)
	if err != nil {
		return err
	}
	capabilities, err := json.Marshal(binding.Capabilities)
	if err != nil {
		return err
	}
	now := time.Now()
	_, err = s.db.SQL.ExecContext(ctx, `
		INSERT INTO gw_ofcm_binding(userid,api_version,client_id,content_hash,mods_json,capabilities_json,
		                            accepted,reason,updated_at,expires_at)
		VALUES(?,?,?,?,?,?,?,?,?,?)
		ON CONFLICT(userid) DO UPDATE SET
		  api_version=excluded.api_version, client_id=excluded.client_id, content_hash=excluded.content_hash,
		  mods_json=excluded.mods_json, capabilities_json=excluded.capabilities_json,
		  accepted=excluded.accepted, reason=excluded.reason, updated_at=excluded.updated_at,
		  expires_at=excluded.expires_at`,
		binding.UserID, binding.APIVersion, binding.ClientID, binding.ContentHash, string(mods), string(capabilities),
		boolInt(binding.Accepted), binding.Reason, float64(now.Unix()), float64(now.Add(ttl).Unix()))
	return err
}

func (s *Persistence) LookupOfcmBinding(ctx context.Context, userID int64) (ofcmcontent.Binding, bool, error) {
	if s == nil || s.db == nil || s.db.SQL == nil {
		return ofcmcontent.Binding{}, false, fmt.Errorf("OFCM store unavailable")
	}
	var (
		binding        ofcmcontent.Binding
		modsJSON       string
		capabilitiesJS string
		accepted       int
		updated        float64
		expires        float64
	)
	err := s.db.SQL.QueryRowContext(ctx, `
		SELECT userid,api_version,client_id,content_hash,mods_json,capabilities_json,
		       accepted,reason,updated_at,expires_at
		  FROM gw_ofcm_binding WHERE userid=?`, userID).
		Scan(&binding.UserID, &binding.APIVersion, &binding.ClientID, &binding.ContentHash,
			&modsJSON, &capabilitiesJS, &accepted, &binding.Reason, &updated, &expires)
	if err != nil {
		if errors.Is(err, sql.ErrNoRows) {
			return ofcmcontent.Binding{}, false, nil
		}
		return ofcmcontent.Binding{}, false, err
	}
	if float64(time.Now().Unix()) > expires {
		return ofcmcontent.Binding{}, false, nil
	}
	if err := json.Unmarshal([]byte(modsJSON), &binding.Mods); err != nil {
		return ofcmcontent.Binding{}, false, err
	}
	if err := json.Unmarshal([]byte(capabilitiesJS), &binding.Capabilities); err != nil {
		return ofcmcontent.Binding{}, false, err
	}
	binding.Accepted = accepted != 0
	binding.UpdatedAt = int64(updated)
	binding.ExpiresAt = int64(expires)
	return binding, true, nil
}

func (s *Persistence) BindOfcmItemNumericIDs(ctx context.Context, userID int64, contentHash string, bindings []ofcmcontent.ItemBinding) error {
	items := make([]store.OfcmItemBinding, 0, len(bindings))
	for _, binding := range bindings {
		items = append(items, store.OfcmItemBinding{SystemID: binding.SystemID, NumericID: binding.NumericID})
	}
	return s.db.BindOfcmItemNumericIDs(ctx, userID, contentHash, items)
}

type ModStateConflictError struct {
	CurrentRevision int64
}

func (e *ModStateConflictError) Error() string {
	return fmt.Sprintf("state_revision_conflict:%d", e.CurrentRevision)
}

func (s *Persistence) GetPlayerModState(
	ctx context.Context,
	userID int64,
	modID string,
) (ofcmcontent.ModStateSnapshot, bool, error) {
	modID = strings.TrimSpace(modID)
	snapshot := ofcmcontent.ModStateSnapshot{
		ModID: modID,
		State: json.RawMessage("{}"),
	}
	if s == nil || s.db == nil || s.db.SQL == nil {
		return snapshot, false, fmt.Errorf("OFCM store unavailable")
	}
	if userID <= 0 || modID == "" {
		return snapshot, false, fmt.Errorf("invalid Mod state key")
	}

	var updatedAt float64
	var stateJSON string
	err := s.db.SQL.QueryRowContext(ctx, `
		SELECT revision, state_json, updated_at
		  FROM ofcm_player_mod_state WHERE userid=? AND mod_id=?`,
		userID, modID).Scan(&snapshot.Revision, &stateJSON, &updatedAt)
	if errors.Is(err, sql.ErrNoRows) {
		return snapshot, false, nil
	}
	if err != nil {
		return snapshot, false, err
	}
	snapshot.State = json.RawMessage(stateJSON)
	snapshot.UpdatedAt = int64(updatedAt)
	return snapshot, true, nil
}

func (s *Persistence) SetPlayerModState(
	ctx context.Context,
	userID int64,
	modID string,
	expectedRevision int64,
	state json.RawMessage,
) (ofcmcontent.ModStateSnapshot, error) {
	modID = strings.TrimSpace(modID)
	if s == nil || s.db == nil || s.db.SQL == nil {
		return ofcmcontent.ModStateSnapshot{}, fmt.Errorf("OFCM store unavailable")
	}
	if userID <= 0 || modID == "" || expectedRevision < 0 {
		return ofcmcontent.ModStateSnapshot{}, fmt.Errorf("invalid Mod state key")
	}
	normalized, err := ofcmcontent.NormalizeModState(modID, state)
	if err != nil {
		return ofcmcontent.ModStateSnapshot{}, err
	}

	tx, err := s.db.SQL.BeginTx(ctx, nil)
	if err != nil {
		return ofcmcontent.ModStateSnapshot{}, err
	}
	defer tx.Rollback()

	var currentRevision int64
	err = tx.QueryRowContext(ctx, `
		SELECT revision FROM ofcm_player_mod_state WHERE userid=? AND mod_id=?`,
		userID, modID).Scan(&currentRevision)
	if err != nil && !errors.Is(err, sql.ErrNoRows) {
		return ofcmcontent.ModStateSnapshot{}, err
	}
	if currentRevision != expectedRevision {
		return ofcmcontent.ModStateSnapshot{}, &ModStateConflictError{
			CurrentRevision: currentRevision,
		}
	}

	nextRevision := currentRevision + 1
	now := time.Now()
	if _, err := tx.ExecContext(ctx, `
		INSERT INTO ofcm_player_mod_state(userid,mod_id,revision,state_json,updated_at)
		VALUES(?,?,?,?,?)
		ON CONFLICT(userid,mod_id) DO UPDATE SET
		  revision=excluded.revision,
		  state_json=excluded.state_json,
		  updated_at=excluded.updated_at`,
		userID, modID, nextRevision, string(normalized), float64(now.Unix())); err != nil {
		return ofcmcontent.ModStateSnapshot{}, err
	}
	if err := tx.Commit(); err != nil {
		return ofcmcontent.ModStateSnapshot{}, err
	}
	return ofcmcontent.ModStateSnapshot{
		ModID:     modID,
		Revision:  nextRevision,
		State:     normalized,
		UpdatedAt: now.Unix(),
	}, nil
}
func boolInt(value bool) int {
	if value {
		return 1
	}
	return 0
}
