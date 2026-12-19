package store

import (
	"context"
	"encoding/json"
	"fmt"
	"strings"

	"rf4server/internal/ofcmcontent"
)

// OFCMAdminWater is the current server-installed definition. Client handshake
// snapshots may share its ModID, but must never become admin destinations.
type OFCMAdminWater struct {
	Loc, Level, Name, ModID string
	Roster                  []*FishRosterRow
	Names                   map[string]string
	Data                    json.RawMessage
}

func (d *DB) OFCMAdminWaters(ctx context.Context, loc string) ([]*OFCMAdminWater, error) {
	var present bool
	if err := d.SQL.QueryRowContext(ctx, `SELECT EXISTS(SELECT 1 FROM sqlite_master WHERE type='table' AND name='ofcm_mod_install')`).Scan(&present); err != nil || !present {
		return nil, err
	}
	rows, err := d.SQL.QueryContext(ctx, `
 SELECT d.mod_id,d.display_name,json_extract(d.properties_json,'$.mapKey'),
 json_extract(d.properties_json,'$.serverLocationKey'), d.data_json
 FROM ofcm_mod_install mi JOIN ofcm_content_definition d ON d.mod_id=mi.mod_id
 AND d.content_hash=COALESCE(NULLIF(mi.contract_hash,''),mi.server_hash)
 WHERE mi.enabled=1 AND d.kind='map' AND json_extract(d.properties_json,'$.travelMode')='independent'
 AND (?='' OR json_extract(d.properties_json,'$.serverLocationKey')=?)
 AND NOT EXISTS(SELECT 1 FROM loc_fish f WHERE f.loc=json_extract(d.properties_json,'$.serverLocationKey'))
 ORDER BY d.mod_id,d.content_id`, loc, loc)
	if err != nil {
		return nil, err
	}
	defer rows.Close()
	var result []*OFCMAdminWater
	seen := map[string]bool{}
	for rows.Next() {
		var w OFCMAdminWater
		var raw string
		if err = rows.Scan(&w.ModID, &w.Name, &w.Level, &w.Loc, &raw); err != nil {
			return nil, err
		}
		if w.Loc == "" || len(raw) > ofcmcontent.MaxMapContentDataBytes {
			continue
		}
		var data struct {
			FishRoster []struct {
				FishKey, ProviderModID string
				Weight                 float64
			}
			WaterRuntime struct{ Version int }
		}
		if json.Unmarshal([]byte(raw), &data) != nil || data.WaterRuntime.Version != 1 || len(data.FishRoster) == 0 {
			continue
		}
		if seen[w.Loc] {
			return nil, fmt.Errorf("OFCM 重复的后台水域标识 %q", w.Loc)
		}
		seen[w.Loc] = true
		w.Data = json.RawMessage(raw)
		w.Names = make(map[string]string)
		for _, f := range data.FishRoster {
			if f.FishKey == "" || f.Weight <= 0 {
				continue
			}
			w.Roster = append(w.Roster, &FishRosterRow{FishKey: f.FishKey, Catches: f.Weight})
			w.Names[f.FishKey] = f.ProviderModID
		}
		if strings.TrimSpace(w.Name) == "" {
			w.Name = w.Loc
		}
		result = append(result, &w)
	}
	if err = rows.Err(); err != nil {
		return nil, err
	}
	for _, w := range result {
		extras, err := d.OFCMNativeOverrides(ctx, w.Loc, false)
		if err != nil {
			return nil, err
		}
		for _, key := range extras {
			if _, exists := w.Names[key]; exists {
				continue
			}
			w.Names[key] = ""
			w.Roster = append(w.Roster, &FishRosterRow{FishKey: key})
		}
	}
	return result, nil
}

func (d *DB) ofcmAdminRoster(ctx context.Context, loc string) (*OFCMAdminWater, error) {
	if loc == "" {
		return nil, nil
	}
	ws, err := d.OFCMAdminWaters(ctx, loc)
	if err != nil || len(ws) == 0 {
		return nil, err
	}
	return ws[0], nil
}

func (d *DB) ofcmRosterNames(ctx context.Context, w *OFCMAdminWater) map[string]string {
	out := map[string]string{}
	for key, owner := range w.Names {
		if owner == "" {
			owner = w.ModID
		}
		var name string
		err := d.SQL.QueryRowContext(ctx, `SELECT f.display_name FROM ofcm_fish_definition f
  JOIN ofcm_mod_install mi ON mi.mod_id=f.mod_id AND mi.enabled=1
   AND f.content_hash=COALESCE(NULLIF(mi.contract_hash,''),mi.server_hash)
  WHERE f.mod_id=? AND f.fish_key=? LIMIT 1`, owner, key).Scan(&name)
		if err != nil || name == "" {
			_ = d.SQL.QueryRowContext(ctx, `SELECT name_zh FROM loc_fish WHERE fish_key=? AND name_zh<>'' ORDER BY catches DESC LIMIT 1`, key).Scan(&name)
		}
		if name == "" {
			_ = d.SQL.QueryRowContext(ctx, `SELECT fish_zh FROM loc_wiki_fish WHERE fish_key=? AND fish_zh<>'' LIMIT 1`, key).Scan(&name)
		}
		if name != "" {
			out[key] = NormalizeBaitFishName(name)
		}
	}
	return out
}

// OFCMNativeOverrides reads only the server's own verified species catalog.
// A sorted snapshot can be compared on each cast without mutating the visit
// currently used by another rod. Disabled additions remain editable in admin.
func (d *DB) OFCMNativeOverrides(ctx context.Context, loc string, activeOnly bool) ([]string, error) {
	if loc == "" {
		return nil, nil
	}
	rows, err := d.SQL.QueryContext(ctx, `SELECT o.fish_key FROM fish_weight_override o
  JOIN species_weight s ON s.fish_key=o.fish_key
  WHERE o.loc=? AND (?=0 OR (o.enabled=1 AND o.weight>0)) AND `+nativeWeightSQL+`
  ORDER BY o.fish_key`, loc, activeOnly)
	if err != nil {
		return nil, err
	}
	defer rows.Close()
	var keys []string
	for rows.Next() {
		var k string
		if err := rows.Scan(&k); err != nil {
			return nil, err
		}
		keys = append(keys, k)
	}
	return keys, rows.Err()
}
