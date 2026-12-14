// Package ofcmstore owns the OFCM overlay's persistence. Core store remains
// usable without these tables; the OFCM entrypoints call ofcmschema.Apply
// before constructing this repository.
package ofcmstore

import (
	"context"
	"database/sql"
	"encoding/json"
	"fmt"
	"strings"
	"time"

	"rf4server/internal/ofcmcontent"
	"rf4server/internal/ofcmmod"
	"rf4server/internal/store"
)

type Repository struct {
	db *store.DB
}

type MapPOI struct {
	ContentHash  string
	MapContentID string
	POIID        string
	Kind         string
	Position     [3]float64
	Rotation     [4]float64
	Interaction  string
	Properties   map[string]any
}

type Shop struct {
	ContentHash string
	ShopID      string
	ModID       string
	DisplayName string
	Data        map[string]any
}

func New(db *store.DB) *Repository {
	return &Repository{db: db}
}

// InstallPackage persists one dual-sided package and replaces its previous
// OFCM-owned definitions. Player item rows are not deleted here.
func (r *Repository) InstallPackage(ctx context.Context, pkg ofcmmod.Package) error {
	if r == nil || r.db == nil || r.db.SQL == nil {
		return fmt.Errorf("OFCM store unavailable")
	}
	if pkg.Manifest == nil || pkg.Manifest.Server == nil || !pkg.Manifest.Server.Enabled {
		return fmt.Errorf("package has no enabled server part: %s", packageID(pkg))
	}
	manifestJSON, err := json.Marshal(pkg.Manifest)
	if err != nil {
		return err
	}
	content, err := ofcmmod.LoadContent(pkg.Manifest)
	if err != nil {
		return err
	}
	contentHash := pkg.ContractHash
	if contentHash == "" {
		contentHash = pkg.ServerHash
	}
	if contentHash == "" {
		return fmt.Errorf("package %s has no server/contract hash", pkg.Manifest.ID)
	}
	shops := make(map[string]ofcmcontent.ContentDefinition)
	for _, d := range content.Definitions {
		if strings.EqualFold(d.Kind, "shop") {
			shops[d.ID] = d
		}
	}
	travel := make(map[string]*ofcmcontent.MapTravel)
	for _, definition := range content.Definitions {
		if strings.EqualFold(definition.Kind, "map") {
			if err := r.validateFishImports(ctx, definition); err != nil {
				return err
			}
			dest, err := validateMapTravel(definition)
			if err != nil {
				return err
			}
			if err := validateMapServices(definition, dest != nil, shops); err != nil {
				return err
			}
			if dest != nil {
				travel[definition.ID] = dest
			}
		}
	}
	if err := r.saveItems(ctx, pkg, content.Items, contentHash); err != nil {
		return err
	}
	tx, err := r.db.SQL.BeginTx(ctx, nil)
	if err != nil {
		return err
	}
	defer tx.Rollback()
	now := float64(time.Now().Unix())
	if _, err := tx.ExecContext(ctx, `
		INSERT INTO ofcm_mod_install(mod_id,version,protocol,contract_hash,server_hash,expected_client_hash,
		                              capabilities_json,manifest_json,enabled,installed_at,updated_at)
		VALUES(?,?,?,?,?,?,?,?,?,?,?)
		ON CONFLICT(mod_id) DO UPDATE SET
		  version=excluded.version, protocol=excluded.protocol, contract_hash=excluded.contract_hash,
		  server_hash=excluded.server_hash, expected_client_hash=excluded.expected_client_hash,
		  capabilities_json=excluded.capabilities_json, manifest_json=excluded.manifest_json,
		  enabled=excluded.enabled, updated_at=excluded.updated_at`,
		pkg.Manifest.ID, pkg.Manifest.Version, pkg.Manifest.Server.Protocol, pkg.ContractHash, pkg.ServerHash,
		pkg.Manifest.Server.ExpectedClientContentHash, marshalStringSlice(pkg.Manifest.Server.Capabilities),
		string(manifestJSON), boolInt(pkg.Manifest.Server.Enabled), now, now); err != nil {
		return err
	}
	if _, err := tx.ExecContext(ctx, `
		DELETE FROM ofcm_map_poi
		 WHERE (content_hash,map_content_id) IN (
		   SELECT content_hash,content_id FROM ofcm_content_definition WHERE mod_id=?
		 )`, pkg.Manifest.ID); err != nil {
		return err
	}
	if _, err := tx.ExecContext(ctx, `DELETE FROM ofcm_shop WHERE mod_id=?`, pkg.Manifest.ID); err != nil {
		return err
	}
	if _, err := tx.ExecContext(ctx, `
		DELETE FROM ofcm_map_fish_roster WHERE source_mod_id=?`, pkg.Manifest.ID); err != nil {
		return err
	}
	if _, err := tx.ExecContext(ctx,
		`DELETE FROM ofcm_fish_definition WHERE mod_id=?`, pkg.Manifest.ID); err != nil {
		return err
	}
	if _, err := tx.ExecContext(ctx, `DELETE FROM ofcm_content_definition WHERE mod_id=?`, pkg.Manifest.ID); err != nil {
		return err
	}
	if _, err := tx.ExecContext(ctx, "DELETE FROM ofcm_map_travel WHERE mod_id=?", pkg.Manifest.ID); err != nil {
		return err
	}
	for _, definition := range content.Definitions {
		properties, err := json.Marshal(definition.Properties)
		if err != nil {
			return err
		}
		data := definition.Data
		if len(data) == 0 {
			data = json.RawMessage("{}")
		}
		if _, err := tx.ExecContext(ctx, `
			INSERT INTO ofcm_content_definition(content_hash,content_id,mod_id,kind,display_name,
			                                     properties_json,data_json,updated_at)
			VALUES(?,?,?,?,?,?,?,?)
			ON CONFLICT(content_hash,content_id) DO UPDATE SET
			  mod_id=excluded.mod_id, kind=excluded.kind, display_name=excluded.display_name,
			  properties_json=excluded.properties_json, data_json=excluded.data_json,
			  updated_at=excluded.updated_at`,
			contentHash, definition.ID, pkg.Manifest.ID, definition.Kind, definition.DisplayName,
			string(properties), string(data), now); err != nil {
			return err
		}
		switch strings.ToLower(definition.Kind) {
		case "map":
			if dest := travel[definition.ID]; dest != nil {
				if err := installMapTravel(ctx, tx, definition, dest); err != nil {
					return err
				}
			}
			if err := r.replaceMapPOIs(ctx, tx, contentHash, definition.ID, definition.Data); err != nil {
				return err
			}
		case "shop":
			if err := r.replaceShop(ctx, tx, contentHash, pkg.Manifest.ID, definition, now); err != nil {
				return err
			}
		}
	}
	if err := tx.Commit(); err != nil {
		return err
	}
	definitions := make([]store.OfcmContentDefinition, 0, len(content.Definitions))
	for _, definition := range content.Definitions {
		properties, err := json.Marshal(definition.Properties)
		if err != nil {
			return err
		}
		data := definition.Data
		if len(data) == 0 {
			data = json.RawMessage("{}")
		}
		definitions = append(definitions, store.OfcmContentDefinition{
			ContentHash: contentHash, ContentID: definition.ID, ModID: pkg.Manifest.ID,
			Kind: definition.Kind, DisplayName: definition.DisplayName,
			PropertiesJSON: string(properties), DataJSON: string(data),
		})
	}
	return r.db.IndexOfcmFishContent(ctx, contentHash, definitions)
}

func (r *Repository) saveItems(ctx context.Context, pkg ofcmmod.Package, items []ofcmcontent.ItemDefinition, contentHash string) error {
	if len(items) == 0 {
		return nil
	}
	serverItems := make([]store.OfcmItemDef, 0, len(items))
	for _, item := range items {
		attrs := item.ServerAttributes
		if len(attrs) == 0 || string(attrs) == "null" {
			attrs = json.RawMessage("{}")
		}
		config, _ := json.Marshal(item.ConfigFields)
		assets, _ := json.Marshal(item.AssetIDs)
		serverItems = append(serverItems, store.OfcmItemDef{
			ItemID: item.SystemID, NumericID: item.NumericID, ContentHash: contentHash,
			DisplayName: item.DisplayName, Category: item.CategoryID, Kind: item.Kind, Brand: "",
			ConfigType: item.ConfigType, AttrsJSON: string(attrs), ConfigJSON: string(config),
			AssetIDsJSON: string(assets),
		})
	}
	return r.db.SaveOfcmContentPack(ctx, store.OfcmContentPack{
		ContentHash: contentHash, APIVersion: ofcmcontent.APIVersion, ClientID: "server-pack",
		ModsJSON: marshalMods(pkg), CapabilitiesJSON: marshalStringSlice(pkg.Manifest.Server.Capabilities),
		ManifestJSON: marshalManifest(pkg),
	}, serverItems)
}

func (r *Repository) replaceMapPOIs(ctx context.Context, tx *sql.Tx, contentHash, mapID string, data json.RawMessage) error {
	if _, err := tx.ExecContext(ctx, `DELETE FROM ofcm_map_poi WHERE content_hash=? AND map_content_id=?`, contentHash, mapID); err != nil {
		return err
	}
	var parsed struct {
		PointsOfInterest []struct {
			ID          string         `json:"id"`
			Kind        string         `json:"kind"`
			Position    []float64      `json:"position"`
			Rotation    []float64      `json:"rotation"`
			Interaction string         `json:"interaction"`
			Properties  map[string]any `json:"properties"`
		} `json:"pointsOfInterest"`
	}
	if len(data) == 0 || json.Unmarshal(data, &parsed) != nil {
		return nil
	}
	for _, poi := range parsed.PointsOfInterest {
		poi.ID = strings.TrimSpace(poi.ID)
		if poi.ID == "" {
			return fmt.Errorf("map %s contains POI without id", mapID)
		}
		position := [3]float64{}
		for i := 0; i < len(poi.Position) && i < len(position); i++ {
			position[i] = poi.Position[i]
		}
		rotation := [4]float64{0, 0, 0, 1}
		for i := 0; i < len(poi.Rotation) && i < len(rotation); i++ {
			rotation[i] = poi.Rotation[i]
		}
		properties, _ := json.Marshal(poi.Properties)
		if _, err := tx.ExecContext(ctx, `
			INSERT INTO ofcm_map_poi(content_hash,map_content_id,poi_id,kind,position_x,position_y,position_z,
			  rotation_x,rotation_y,rotation_z,rotation_w,interaction,properties_json)
			VALUES(?,?,?,?,?,?,?,?,?,?,?,?,?)`,
			contentHash, mapID, poi.ID, poi.Kind, position[0], position[1], position[2],
			rotation[0], rotation[1], rotation[2], rotation[3], poi.Interaction, string(properties)); err != nil {
			return err
		}
	}
	return nil
}

func (r *Repository) replaceShop(ctx context.Context, tx *sql.Tx, contentHash, modID string, definition ofcmcontent.ContentDefinition, now float64) error {
	var data map[string]any
	if len(definition.Data) > 0 && json.Unmarshal(definition.Data, &data) != nil {
		return fmt.Errorf("shop %s has invalid data", definition.ID)
	}
	raw, _ := json.Marshal(data)
	_, err := tx.ExecContext(ctx, `
		INSERT INTO ofcm_shop(content_hash,shop_id,mod_id,display_name,data_json,updated_at) VALUES(?,?,?,?,?,?)
		ON CONFLICT(content_hash,shop_id) DO UPDATE SET mod_id=excluded.mod_id, display_name=excluded.display_name,
		  data_json=excluded.data_json, updated_at=excluded.updated_at`,
		contentHash, definition.ID, modID, definition.DisplayName, string(raw), now)
	return err
}

func (r *Repository) ListMapPOIs(ctx context.Context, userID int64, mapID string) ([]MapPOI, error) {
	content, found, err := r.db.ResolveOfcmContent(ctx, userID, mapID, "map")
	if err != nil || !found {
		return nil, err
	}
	rows, err := r.db.SQL.QueryContext(ctx, `
		SELECT content_hash,map_content_id,poi_id,kind,position_x,position_y,position_z,
		       rotation_x,rotation_y,rotation_z,rotation_w,interaction,properties_json
		  FROM ofcm_map_poi WHERE content_hash=? AND map_content_id=? ORDER BY poi_id`,
		content.ContentHash, mapID)
	if err != nil {
		return nil, err
	}
	defer rows.Close()
	var out []MapPOI
	for rows.Next() {
		var poi MapPOI
		var propertiesJSON string
		if err := rows.Scan(&poi.ContentHash, &poi.MapContentID, &poi.POIID, &poi.Kind,
			&poi.Position[0], &poi.Position[1], &poi.Position[2], &poi.Rotation[0],
			&poi.Rotation[1], &poi.Rotation[2], &poi.Rotation[3], &poi.Interaction, &propertiesJSON); err != nil {
			return nil, err
		}
		if err := json.Unmarshal([]byte(propertiesJSON), &poi.Properties); err != nil {
			return nil, err
		}
		out = append(out, poi)
	}
	return out, rows.Err()
}

func (r *Repository) ListShops(ctx context.Context, userID int64, modID string) ([]Shop, error) {
	rows, err := r.db.SQL.QueryContext(ctx, `
		WITH current AS (
		  SELECT content_hash,mods_json FROM gw_ofcm_binding
		   WHERE userid=? AND accepted=1 AND expires_at>=?
		)
		SELECT s.content_hash,s.shop_id,s.mod_id,s.display_name,s.data_json
		  FROM ofcm_shop s
		  JOIN ofcm_content_definition d
		    ON d.content_hash=s.content_hash AND d.content_id=s.shop_id AND lower(d.kind)='shop'
		  LEFT JOIN current b ON 1=1
		  LEFT JOIN ofcm_mod_install mi ON mi.mod_id=d.mod_id
		 WHERE s.mod_id=? AND `+store.ActiveMapContentSQL+`
		   AND (
		     COALESCE(mi.enabled,1)=1
		     AND lower(COALESCE(json_extract(mi.manifest_json,'$.scope'),'player'))='global'
		     OR (COALESCE(mi.enabled,1)=1 AND EXISTS (
		       SELECT 1 FROM json_each(COALESCE(b.mods_json,'[]')) j
		        WHERE lower(COALESCE(json_extract(j.value,'$.id'),''))=lower(d.mod_id)
		     ))
		   )
		 ORDER BY s.shop_id`, userID, float64(time.Now().Unix()), modID)
	if err != nil {
		return nil, err
	}
	defer rows.Close()
	var out []Shop
	for rows.Next() {
		var shop Shop
		var dataJSON string
		if err := rows.Scan(&shop.ContentHash, &shop.ShopID, &shop.ModID, &shop.DisplayName, &dataJSON); err != nil {
			return nil, err
		}
		if err := json.Unmarshal([]byte(dataJSON), &shop.Data); err != nil {
			return nil, err
		}
		out = append(out, shop)
	}
	return out, rows.Err()
}

func packageID(pkg ofcmmod.Package) string {
	if pkg.Manifest == nil {
		return ""
	}
	return pkg.Manifest.ID
}

func marshalStringSlice(values []string) string {
	data, _ := json.Marshal(values)
	return string(data)
}

func marshalManifest(pkg ofcmmod.Package) string {
	data, _ := json.Marshal(pkg.Manifest)
	return string(data)
}

func marshalMods(pkg ofcmmod.Package) string {
	if pkg.Manifest == nil {
		return "[]"
	}
	data, _ := json.Marshal([]map[string]string{{"id": pkg.Manifest.ID, "version": pkg.Manifest.Version}})
	return string(data)
}

func boolInt(value bool) int {
	if value {
		return 1
	}
	return 0
}

func (r *Repository) validateFishImports(ctx context.Context, d ofcmcontent.ContentDefinition) error {
	var data struct {
		Roster []json.RawMessage `json:"fishRoster"`
	}
	if json.Unmarshal(d.Data, &data) != nil {
		return nil
	} // Legacy CSV roster.
	for _, raw := range data.Roster {
		var ref struct {
			Provider string `json:"providerModId"`
			Key      string `json:"fishKey"`
		}
		if json.Unmarshal(raw, &ref) != nil || ref.Provider == "" {
			continue
		}
		var found bool
		err := r.db.SQL.QueryRowContext(ctx, `SELECT EXISTS (
            SELECT 1 FROM ofcm_fish_definition f JOIN ofcm_mod_install mi ON mi.mod_id=f.mod_id
            WHERE mi.enabled=1 AND f.content_hash=COALESCE(NULLIF(mi.contract_hash,''),mi.server_hash)
            AND f.mod_id=? AND f.fish_key=? AND json_extract(f.properties_json,'$.exportFish')='true'
        )`, ref.Provider, ref.Key).Scan(&found)
		if err != nil {
			return err
		}
		if !found {
			return fmt.Errorf("map %s: fish %s not exported by enabled provider %s", d.ID, ref.Key, ref.Provider)
		}
	}
	return nil
}
