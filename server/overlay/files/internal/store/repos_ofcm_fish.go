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
	if err := IndexOfcmFishContentTx(ctx, tx, contentHash, definitions); err != nil {
		return err
	}
	return tx.Commit()
}

// IndexOfcmFishContentTx updates both projections before definitions become visible.
func IndexOfcmFishContentTx(ctx context.Context, tx *sql.Tx, contentHash string, definitions []OfcmContentDefinition) error {
	contentHash = strings.TrimSpace(contentHash)
	if contentHash == "" {
		return fmt.Errorf("invalid OFCM fish content")
	}
	if _, err := tx.ExecContext(ctx,
		`DELETE FROM ofcm_fish_definition WHERE content_hash=?`, contentHash); err != nil {
		return err
	}
	if _, err := tx.ExecContext(ctx,
		`DELETE FROM ofcm_map_fish_roster WHERE content_hash=?`, contentHash); err != nil {
		return err
	}

	now := float64(time.Now().Unix())
	locations := fishMapLocations(definitions)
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
				if level := locations[fishMapAlias(profile.ModID, mapKey)]; level != "" {
					mapKey = level
				}
				if _, err := tx.ExecContext(ctx, `
					INSERT INTO ofcm_map_fish_roster(content_hash,map_key,fish_key,weight,updated_at,source_mod_id)
					VALUES(?,?,?,?,?,?)
					ON CONFLICT(content_hash,map_key,fish_key) DO NOTHING`,
					contentHash, mapKey, profile.FishKey, weight, now, profile.ModID); err != nil {
					return err
				}
			}
		case "map":
			if err := indexOfcmMapFishRoster(ctx, tx, contentHash, definition, now); err != nil {
				return err
			}
		}
	}
	return nil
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

type fishMapRef struct{ owner, alias string }

func fishMapAlias(owner, alias string) fishMapRef {
	return fishMapRef{owner, strings.ToLower(strings.ReplaceAll(strings.TrimSpace(alias), "\\", "/"))}
}

// Collect before indexing fish: a map can sort after its species. A handshake
// can carry several Mods; an unrelated map must not redirect a literal level.
func fishMapLocations(definitions []OfcmContentDefinition) map[fishMapRef]string {
	locations := make(map[fishMapRef]string)
	for _, d := range definitions {
		if !strings.EqualFold(strings.TrimSpace(d.Kind), "map") {
			continue
		}
		data, props := parseOfcmJSONObject(d.DataJSON), parseOfcmJSONObject(d.PropertiesJSON)
		level := mapLocationKey(data, props)
		if level == "" {
			continue
		}
		for _, alias := range []string{
			d.ContentID, level,
			firstOfcmString(data, props, "mapKey", "map_key"),
			firstOfcmString(data, props, "sceneName", "scene_name"),
		} {
			if alias != "" {
				locations[fishMapAlias(d.ModID, alias)] = level
			}
		}
	}
	return locations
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
			INSERT INTO ofcm_map_fish_roster(content_hash,map_key,fish_key,weight,updated_at,source_mod_id,provider_mod_id,explicit_map)
			VALUES(?,?,?,?,?,?,?,1)
			ON CONFLICT(content_hash,map_key,fish_key) DO UPDATE SET
			  weight=excluded.weight, updated_at=excluded.updated_at, source_mod_id=excluded.source_mod_id,
              provider_mod_id=excluded.provider_mod_id, explicit_map=1`,
			contentHash, mapKey, entry.fishKey, weight, now, definition.ModID, entry.provider); err != nil {
			return err
		}
	}
	return nil
}

// Installed packages own their current server hash. Handshake-only content
// is visible only to its active player, at the exact negotiated hash.
const activeContentMods = `WITH bound AS (
    SELECT json_extract(j.value,'$.id') AS mod_id, b.content_hash
      FROM gw_ofcm_binding b, json_each(b.mods_json) j
     WHERE b.userid=? AND b.accepted=1 AND b.expires_at>=?
), active_mods AS (
    SELECT mi.mod_id, COALESCE(NULLIF(mi.contract_hash,''),NULLIF(mi.server_hash,''),b.content_hash) AS content_hash
      FROM ofcm_mod_install mi LEFT JOIN bound b ON b.mod_id=mi.mod_id
     WHERE mi.enabled=1 AND (lower(json_extract(mi.manifest_json,'$.scope'))='global' OR b.mod_id IS NOT NULL)
    UNION
    SELECT b.mod_id,b.content_hash FROM bound b
     WHERE NOT EXISTS (SELECT 1 FROM ofcm_mod_install mi WHERE mi.mod_id=b.mod_id)
) `

func (d *DB) OfcmFishProfile(
	ctx context.Context,
	userID int64,
	fishKey string,
) (OfcmFishProfile, bool, error) {
	var profile OfcmFishProfile
	if d == nil || d.SQL == nil || userID <= 0 || strings.TrimSpace(fishKey) == "" {
		return profile, false, nil
	}
	err := d.SQL.QueryRowContext(ctx, activeContentMods+`
		SELECT f.content_hash,f.content_id,f.mod_id,f.fish_key,f.display_name,
		       f.min_weight_g,f.max_weight_g,f.trophy_weight_g,f.trophy_line_g,f.super_trophy_line_g,
		       f.rarity,f.length_k,f.length_p,f.model_asset_ids_json,f.properties_json,f.data_json
		  FROM ofcm_fish_definition f
          JOIN active_mods a ON a.content_hash=f.content_hash AND a.mod_id=f.mod_id
         WHERE f.fish_key=?
         ORDER BY f.mod_id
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
	return mapRoster(ctx, d.SQL, userID, mapKey)
}

func mapRoster(ctx context.Context, db travelQuery, userID int64, mapKey string) ([]*FishRosterRow, error) {
	rows, err := dbRoster(ctx, db, userID, mapKey)
	if err != nil {
		if isMissingOfcmTable(err) {
			return nil, nil
		}
		return nil, err
	}
	defer rows.Close()
	var result []*FishRosterRow
	for rows.Next() {
		item := new(FishRosterRow)
		var missing string
		if err := rows.Scan(&item.FishKey, &item.Catches, &missing); err != nil {
			return nil, err
		}
		if missing != "" {
			return nil, fmt.Errorf("map_fish_provider_unavailable:%s:%s", missing, item.FishKey)
		}
		result = append(result, item)
	}
	return result, rows.Err()
}

func dbRoster(ctx context.Context, db travelQuery, uid int64, key string) (*sql.Rows, error) {
	return db.QueryContext(ctx, activeContentMods+`, candidates AS (
        SELECT r.*, ROW_NUMBER() OVER (
            PARTITION BY r.fish_key ORDER BY r.explicit_map DESC, r.source_mod_id
        ) AS priority
        FROM ofcm_map_fish_roster r
        JOIN active_mods a ON a.mod_id=r.source_mod_id AND a.content_hash=r.content_hash
        WHERE r.map_key=?
    )
    SELECT r.fish_key,r.weight,
        CASE WHEN r.provider_mod_id<>'' AND NOT EXISTS (
            SELECT 1 FROM ofcm_fish_definition f
            JOIN active_mods p ON p.mod_id=f.mod_id AND p.content_hash=f.content_hash
            WHERE f.mod_id=r.provider_mod_id AND f.fish_key=r.fish_key
              AND json_extract(f.properties_json,'$.exportFish')='true'
        ) THEN r.provider_mod_id ELSE '' END
    FROM candidates r WHERE r.priority=1 ORDER BY r.fish_key`, uid, float64(time.Now().Unix()), key)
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
	provider string
	fishKey  string
	weight   float64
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
				out = append(out, ofcmRosterEntry{fishKey: fishKey, weight: weight, provider: firstOfcmString(typed, nil, "providerModId")})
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
