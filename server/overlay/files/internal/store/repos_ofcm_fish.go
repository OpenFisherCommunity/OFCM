package store

import (
	"context"
	"database/sql"
	"encoding/json"
	"fmt"
	"strconv"
	"strings"
	"time"
)

// OfcmFishProfile is the runtime view of a fish definition supplied by an
// active OFCM content pack. Static species_weight rows always remain the
// fallback and the read-only source of truth for upstream species.
type OfcmFishProfile struct {
	ContentHash       string
	ContentID         string
	ModID             string
	FishKey           string
	DisplayName       string
	MinWeightG        int64
	MaxWeightG        int64
	TrophyWeightG     int64
	TrophyLineG       int64
	SuperTrophyLineG  int64
	Rarity            int64
	LengthK           float64
	LengthP           float64
	ModelAssetIDsJSON string
	PropertiesJSON    string
	DataJSON          string
}

// IndexOfcmFishContent validates the fish/map subset of a content pack and
// projects it into query-friendly OFCM tables. It never writes static tables.
func (d *DB) IndexOfcmFishContent(
	ctx context.Context,
	contentHash string,
	definitions []OfcmContentDefinition,
) error {
	contentHash = strings.TrimSpace(contentHash)
	if d == nil || d.SQL == nil || contentHash == "" {
		return fmt.Errorf("invalid OFCM fish content")
	}

	tx, err := d.SQL.BeginTx(ctx, nil)
	if err != nil {
		return err
	}
	defer tx.Rollback()
	if _, err := tx.ExecContext(ctx,
		`DELETE FROM ofcm_fish_definition WHERE content_hash=?`, contentHash); err != nil {
		return err
	}
	if _, err := tx.ExecContext(ctx,
		`DELETE FROM ofcm_map_fish_roster WHERE content_hash=?`, contentHash); err != nil {
		return err
	}

	now := float64(time.Now().Unix())
	seenFish := map[string]struct{}{}
	for _, definition := range definitions {
		switch strings.ToLower(strings.TrimSpace(definition.Kind)) {
		case "fish":
			profile, err := parseOfcmFishDefinition(contentHash, definition, now)
			if err != nil {
				return err
			}
			if _, exists := seenFish[profile.FishKey]; exists {
				return fmt.Errorf("duplicate OFCM fish key in content pack: %s", profile.FishKey)
			}
			seenFish[profile.FishKey] = struct{}{}
			if _, err := tx.ExecContext(ctx, `
				INSERT INTO ofcm_fish_definition(
				  content_hash,content_id,mod_id,fish_key,display_name,min_weight_g,max_weight_g,
				  trophy_weight_g,trophy_line_g,super_trophy_line_g,rarity,length_k,length_p,
				  model_asset_ids_json,properties_json,data_json,updated_at)
				VALUES(?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?)`,
				profile.ContentHash, profile.ContentID, profile.ModID, profile.FishKey, profile.DisplayName,
				profile.MinWeightG, profile.MaxWeightG, profile.TrophyWeightG, profile.TrophyLineG,
				profile.SuperTrophyLineG, profile.Rarity, profile.LengthK, profile.LengthP,
				profile.ModelAssetIDsJSON, profile.PropertiesJSON, profile.DataJSON, now); err != nil {
				return err
			}
			properties := parseOfcmJSONObject(definition.PropertiesJSON)
			data := parseOfcmJSONObject(definition.DataJSON)
			mapKeys := ofcmStringSlice(data["mapKeys"])
			if len(mapKeys) == 0 {
				mapKeys = splitOfcmCSV(firstOfcmString(data, properties, "mapKeys", "map_keys"))
			}
			weight := firstOfcmFloat64(data, properties, 1, "weight")
			for _, mapKey := range mapKeys {
				if _, err := tx.ExecContext(ctx, `
					INSERT INTO ofcm_map_fish_roster(content_hash,map_key,fish_key,weight,updated_at)
					VALUES(?,?,?,?,?)
					ON CONFLICT(content_hash,map_key,fish_key) DO NOTHING`,
					contentHash, mapKey, profile.FishKey, weight, now); err != nil {
					return err
				}
			}
		case "map":
			if err := indexOfcmMapFishRoster(ctx, tx, contentHash, definition, now); err != nil {
				return err
			}
		}
	}
	return tx.Commit()
}

func parseOfcmFishDefinition(
	contentHash string,
	definition OfcmContentDefinition,
	now float64,
) (OfcmFishProfile, error) {
	properties := parseOfcmJSONObject(definition.PropertiesJSON)
	data := parseOfcmJSONObject(definition.DataJSON)
	fishKey := firstOfcmString(data, properties, "fishKey", "fish_key", "systemId")
	if fishKey == "" {
		parts := strings.Split(definition.ContentID, ".")
		fishKey = parts[len(parts)-1]
	}
	fishKey = strings.TrimSpace(fishKey)
	if fishKey == "" {
		return OfcmFishProfile{}, fmt.Errorf("fish %s has no fishKey", definition.ContentID)
	}
	modelAssetIDs := ofcmStringSlice(data["modelAssetIds"])
	if len(modelAssetIDs) == 0 {
		modelAssetIDs = splitOfcmCSV(firstOfcmString(data, properties, "modelAssetIds", "assetIds"))
	}
	modelsJSON, _ := json.Marshal(modelAssetIDs)
	displayName := firstOfcmString(data, properties, "displayName", "name_zh", "name")
	if displayName == "" {
		displayName = definition.DisplayName
	}
	propertiesJSON := definition.PropertiesJSON
	if strings.TrimSpace(propertiesJSON) == "" {
		propertiesJSON = "{}"
	}
	dataJSON := definition.DataJSON
	if strings.TrimSpace(dataJSON) == "" {
		dataJSON = "{}"
	}
	_ = now
	return OfcmFishProfile{
		ContentHash:       contentHash,
		ContentID:         definition.ContentID,
		ModID:             definition.ModID,
		FishKey:           fishKey,
		DisplayName:       displayName,
		MinWeightG:        firstOfcmInt64(data, properties, "minWeightG", "min_g"),
		MaxWeightG:        firstOfcmInt64(data, properties, "maxWeightG", "max_g"),
		TrophyWeightG:     firstOfcmInt64(data, properties, "trophyWeightG", "trophy_g"),
		TrophyLineG:       firstOfcmInt64(data, properties, "trophyLineG", "trophy_line_g"),
		SuperTrophyLineG:  firstOfcmInt64(data, properties, "superTrophyLineG", "super_trophy_line_g"),
		Rarity:            maxOfcmInt64(0, minOfcmInt64(2, firstOfcmInt64(data, properties, "rarity"))),
		LengthK:           firstOfcmFloat64(data, properties, 0.0355, "lengthK", "length_k"),
		LengthP:           firstOfcmFloat64(data, properties, 1.0/3.0, "lengthP", "length_p"),
		ModelAssetIDsJSON: string(modelsJSON),
		PropertiesJSON:    propertiesJSON,
		DataJSON:          dataJSON,
	}, nil
}

// MapLocationKey resolves the same level for authoritative travel and fish rosters.
func (m OfcmContentMatch) MapLocationKey() string {
	return mapLocationKey(parseOfcmJSONObject(m.DataJSON), parseOfcmJSONObject(m.PropertiesJSON))
}

func mapLocationKey(data, properties map[string]any) string {
	for _, keys := range [][]string{{"serverLocationKey", "server_location_key"}, {"mapKey", "map_key"}, {"sceneName", "scene_name"}} {
		if key := firstOfcmString(data, properties, keys...); key != "" {
			return key
		}
	}
	return ""
}

func indexOfcmMapFishRoster(
	ctx context.Context,
	tx *sql.Tx,
	contentHash string,
	definition OfcmContentDefinition,
	now float64,
) error {
	properties := parseOfcmJSONObject(definition.PropertiesJSON)
	data := parseOfcmJSONObject(definition.DataJSON)
	mapKey := mapLocationKey(data, properties)
	if mapKey == "" {
		mapKey = definition.ContentID
	}

	roster := ofcmRosterEntries(data["fishRoster"])
	if len(roster) == 0 {
		for _, fishKey := range splitOfcmCSV(firstOfcmString(data, properties, "fishRoster")) {
			roster = append(roster, ofcmRosterEntry{fishKey: fishKey, weight: 1})
		}
	}
	if len(roster) == 0 {
		return nil
	}

	seen := make(map[string]struct{}, len(roster))
	for _, entry := range roster {
		entry.fishKey = strings.TrimSpace(entry.fishKey)
		if entry.fishKey == "" {
			return fmt.Errorf("map %s contains a fish roster entry without fishKey", definition.ContentID)
		}
		if _, exists := seen[entry.fishKey]; exists {
			continue
		}
		seen[entry.fishKey] = struct{}{}
		weight := entry.weight
		if weight <= 0 {
			weight = 1
		}
		if _, err := tx.ExecContext(ctx, `
			INSERT INTO ofcm_map_fish_roster(content_hash,map_key,fish_key,weight,updated_at)
			VALUES(?,?,?,?,?)
			ON CONFLICT(content_hash,map_key,fish_key) DO UPDATE SET
			  weight=excluded.weight, updated_at=excluded.updated_at`,
			contentHash, mapKey, entry.fishKey, weight, now); err != nil {
			return err
		}
	}
	return nil
}

// OfcmFishProfile resolves a fish using the active player binding first and
// globally installed server Mods second.
func (d *DB) OfcmFishProfile(
	ctx context.Context,
	userID int64,
	fishKey string,
) (OfcmFishProfile, bool, error) {
	var profile OfcmFishProfile
	if d == nil || d.SQL == nil || userID <= 0 || strings.TrimSpace(fishKey) == "" {
		return profile, false, nil
	}
	err := d.SQL.QueryRowContext(ctx, `
		WITH current AS (
		  SELECT content_hash,mods_json FROM gw_ofcm_binding
		   WHERE userid=? AND accepted=1 AND expires_at>=?
		)
		SELECT f.content_hash,f.content_id,f.mod_id,f.fish_key,f.display_name,
		       f.min_weight_g,f.max_weight_g,f.trophy_weight_g,f.trophy_line_g,f.super_trophy_line_g,
		       f.rarity,f.length_k,f.length_p,f.model_asset_ids_json,f.properties_json,f.data_json
		  FROM ofcm_fish_definition f
		  LEFT JOIN current b ON 1=1
		  LEFT JOIN ofcm_mod_install mi ON mi.mod_id=f.mod_id
		 WHERE f.fish_key=?
		   AND (
		     COALESCE(mi.enabled,1)=1
		     AND lower(COALESCE(json_extract(mi.manifest_json,'$.scope'),'player'))='global'
		     OR (COALESCE(mi.enabled,1)=1 AND EXISTS (
		       SELECT 1 FROM json_each(COALESCE(b.mods_json,'[]')) j
		        WHERE lower(COALESCE(json_extract(j.value,'$.id'),''))=lower(f.mod_id)
		     ))
		   )
		 ORDER BY CASE
		            WHEN f.content_hash=COALESCE(b.content_hash,'') THEN 0
		            WHEN f.content_hash=COALESCE(NULLIF(mi.contract_hash,''),NULLIF(mi.server_hash,''),'#') THEN 1
		            ELSE 2
		          END,
		          f.updated_at DESC
		 LIMIT 1`,
		userID, float64(time.Now().Unix()), strings.TrimSpace(fishKey)).
		Scan(&profile.ContentHash, &profile.ContentID, &profile.ModID, &profile.FishKey,
			&profile.DisplayName, &profile.MinWeightG, &profile.MaxWeightG, &profile.TrophyWeightG,
			&profile.TrophyLineG, &profile.SuperTrophyLineG, &profile.Rarity, &profile.LengthK,
			&profile.LengthP, &profile.ModelAssetIDsJSON, &profile.PropertiesJSON, &profile.DataJSON)
	if err == sql.ErrNoRows {
		return profile, false, nil
	}
	if err != nil {
		if isMissingOfcmTable(err) {
			return profile, false, nil
		}
		return profile, false, err
	}
	return profile, true, nil
}

func (d *DB) OfcmFishRoster(
	ctx context.Context,
	userID int64,
	mapKey string,
) ([]*FishRosterRow, error) {
	mapKey = strings.TrimSpace(mapKey)
	if d == nil || d.SQL == nil || userID <= 0 || mapKey == "" {
		return nil, nil
	}
	rows, err := d.SQL.QueryContext(ctx, `
		WITH current AS (
		  SELECT content_hash,mods_json FROM gw_ofcm_binding
		   WHERE userid=? AND accepted=1 AND expires_at>=?
		)
		SELECT r.fish_key,MAX(r.weight)
		  FROM ofcm_map_fish_roster r
		  JOIN ofcm_content_definition d
		    ON d.content_hash=r.content_hash AND lower(d.kind)='map'
		  LEFT JOIN current b ON 1=1
		  LEFT JOIN ofcm_mod_install mi ON mi.mod_id=d.mod_id
		 WHERE r.map_key=?
		   AND (
		     COALESCE(mi.enabled,1)=1
		     AND lower(COALESCE(json_extract(mi.manifest_json,'$.scope'),'player'))='global'
		     OR (COALESCE(mi.enabled,1)=1 AND EXISTS (
		       SELECT 1 FROM json_each(COALESCE(b.mods_json,'[]')) j
		        WHERE lower(COALESCE(json_extract(j.value,'$.id'),''))=lower(d.mod_id)
		     ))
		   )
		 GROUP BY r.fish_key
		 ORDER BY r.fish_key`,
		userID, float64(time.Now().Unix()), mapKey)
	if err != nil {
		if isMissingOfcmTable(err) {
			return nil, nil
		}
		return nil, err
	}
	return scanRoster(rows)
}

// LocRosterForOfcm prefers a player-visible OFCM map roster, then falls back
// to the unchanged static roster.
func (d *DB) LocRosterForOfcm(
	ctx context.Context,
	userID int64,
	statLoc string,
) ([]*FishRosterRow, error) {
	if roster, err := d.OfcmFishRoster(ctx, userID, statLoc); err != nil {
		return nil, err
	} else if len(roster) > 0 {
		return roster, nil
	}
	return d.LocRoster(ctx, statLoc)
}

func (d *DB) OfcmMapRosterExists(ctx context.Context, userID int64, mapKey string) bool {
	roster, err := d.OfcmFishRoster(ctx, userID, mapKey)
	return err == nil && len(roster) > 0
}

type ofcmRosterEntry struct {
	fishKey string
	weight  float64
}

func ofcmRosterEntries(value any) []ofcmRosterEntry {
	values, ok := value.([]any)
	if !ok {
		return nil
	}
	out := make([]ofcmRosterEntry, 0, len(values))
	for _, raw := range values {
		switch typed := raw.(type) {
		case string:
			out = append(out, ofcmRosterEntry{fishKey: typed, weight: 1})
		case map[string]any:
			fishKey := firstOfcmString(typed, nil, "fishKey", "fish_key", "systemId", "id")
			weight := firstOfcmFloat64(typed, nil, 1, "weight")
			if strings.TrimSpace(fishKey) != "" {
				out = append(out, ofcmRosterEntry{fishKey: fishKey, weight: weight})
			}
		}
	}
	return out
}

func parseOfcmJSONObject(raw string) map[string]any {
	out := map[string]any{}
	if strings.TrimSpace(raw) == "" || json.Unmarshal([]byte(raw), &out) != nil {
		return map[string]any{}
	}
	return out
}

func firstOfcmString(
	first map[string]any,
	second map[string]any,
	keys ...string,
) string {
	for _, source := range []map[string]any{first, second} {
		for _, key := range keys {
			if value, ok := source[key]; ok {
				switch typed := value.(type) {
				case string:
					if strings.TrimSpace(typed) != "" {
						return strings.TrimSpace(typed)
					}
				case json.Number:
					return typed.String()
				case float64:
					return strconv.FormatFloat(typed, 'f', -1, 64)
				}
			}
		}
	}
	return ""
}

func firstOfcmInt64(
	first map[string]any,
	second map[string]any,
	keys ...string,
) int64 {
	for _, source := range []map[string]any{first, second} {
		for _, key := range keys {
			if value, ok := source[key]; ok {
				switch typed := value.(type) {
				case float64:
					return int64(typed)
				case json.Number:
					if parsed, err := typed.Int64(); err == nil {
						return parsed
					}
				case string:
					if parsed, err := strconv.ParseInt(strings.TrimSpace(typed), 10, 64); err == nil {
						return parsed
					}
				}
			}
		}
	}
	return 0
}

func firstOfcmFloat64(
	first map[string]any,
	second map[string]any,
	fallback float64,
	keys ...string,
) float64 {
	for _, source := range []map[string]any{first, second} {
		for _, key := range keys {
			if value, ok := source[key]; ok {
				switch typed := value.(type) {
				case float64:
					if typed > 0 {
						return typed
					}
				case json.Number:
					if parsed, err := typed.Float64(); err == nil && parsed > 0 {
						return parsed
					}
				case string:
					if parsed, err := strconv.ParseFloat(strings.TrimSpace(typed), 64); err == nil && parsed > 0 {
						return parsed
					}
				}
			}
		}
	}
	return fallback
}

func splitOfcmCSV(value string) []string {
	if strings.TrimSpace(value) == "" {
		return nil
	}
	parts := strings.Split(value, ",")
	out := make([]string, 0, len(parts))
	for _, part := range parts {
		if part = strings.TrimSpace(part); part != "" {
			out = append(out, part)
		}
	}
	return out
}

func ofcmStringSlice(value any) []string {
	values, ok := value.([]any)
	if !ok {
		return nil
	}
	out := make([]string, 0, len(values))
	for _, raw := range values {
		if text, ok := raw.(string); ok && strings.TrimSpace(text) != "" {
			out = append(out, strings.TrimSpace(text))
		}
	}
	return out
}

func minOfcmInt64(a, b int64) int64 {
	if a < b {
		return a
	}
	return b
}

func maxOfcmInt64(a, b int64) int64 {
	if a > b {
		return a
	}
	return b
}
