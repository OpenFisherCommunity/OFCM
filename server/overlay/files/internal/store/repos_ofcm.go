package store

import (
	"context"
	"database/sql"
	"encoding/json"
	"fmt"
	"strings"
	"time"

	"rf4server/internal/ofcmcontent"
)

// OfcmContentPack 是客户端协商时提交的完整创意内容包元数据。
type OfcmContentPack struct {
	ContentHash      string
	APIVersion       string
	ClientID         string
	ModsJSON         string
	CapabilitiesJSON string
	ManifestJSON     string
}

// OfcmItemBinding 是某个玩家客户端物品目录实际分配的 numericId。
type OfcmItemBinding struct {
	SystemID  string
	NumericID int64
}

// OfcmItemDef 是服务端可创建实例的 OFCM 物品定义。NumericID 只是客户端
// 提交的 numericId 提示；真正可用的 numericId 由玩家绑定表决定。
type OfcmItemDef struct {
	ItemID       string
	NumericID    int64
	ContentHash  string
	DisplayName  string
	Category     int64
	Kind         string
	Brand        string
	ConfigType   string
	AttrsJSON    string
	ConfigJSON   string
	AssetIDsJSON string

	TemplateSystemID string `json:"-"` // Input only; resolved before the pack is written.
}

type itemOwnerContextKey struct{}

// WithItemOwner 将当前玩家写入 DB 上下文。OFCM 覆盖层只在这个玩家的
// 活跃内容绑定内解析物品，避免未安装 Mod 的玩家看到其他人的定义。
func WithItemOwner(ctx context.Context, userID int64) context.Context {
	if ctx == nil {
		ctx = context.Background()
	}
	if userID <= 0 {
		return ctx
	}
	return context.WithValue(ctx, itemOwnerContextKey{}, userID)
}

func ItemOwnerFromContext(ctx context.Context) int64 {
	if ctx == nil {
		return 0
	}
	userID, _ := ctx.Value(itemOwnerContextKey{}).(int64)
	return userID
}

// SaveOfcmContentPack 持久化一个内容哈希对应的物品定义。定义不再拥有全局
// numericId；同一件物品在不同玩家客户端上可以拿到不同数字 ID。
func (d *DB) SaveOfcmContentPack(ctx context.Context, pack OfcmContentPack, items []OfcmItemDef) error {
	return d.SaveOfcmHandshake(ctx, pack, items, nil)
}

// SaveOfcmHandshake commits the immutable item and content namespaces together.
// A failed projection must not reserve the hash for a subsequent handshake.
func (d *DB) SaveOfcmHandshake(ctx context.Context, pack OfcmContentPack, items []OfcmItemDef, definitions []OfcmContentDefinition) error {
	if d == nil || d.SQL == nil {
		return fmt.Errorf("store unavailable")
	}
	tx, err := d.SQL.BeginTx(ctx, nil)
	if err != nil {
		return err
	}
	defer tx.Rollback()
	if err := SaveOfcmContentPackTx(ctx, tx, pack, items); err != nil {
		return err
	}
	if err := saveOfcmContentDefinitionsTx(ctx, tx, strings.TrimSpace(pack.ContentHash), definitions); err != nil {
		return err
	}
	return tx.Commit()
}

// SaveOfcmContentPackTx stages items in the caller's install or handshake transaction.
func SaveOfcmContentPackTx(ctx context.Context, tx *sql.Tx, pack OfcmContentPack, items []OfcmItemDef) error {
	if strings.TrimSpace(pack.ContentHash) == "" {
		return fmt.Errorf("empty content hash")
	}
	now := float64(time.Now().Unix())
	result, err := tx.ExecContext(ctx, `
		INSERT INTO ofcm_content_pack(content_hash, api_version, client_id, mods_json, capabilities_json,
		                              manifest_json, created_at, updated_at)
		VALUES(?,?,?,?,?,?,?,?)
		ON CONFLICT(content_hash) DO NOTHING`,
		pack.ContentHash, pack.APIVersion, pack.ClientID, pack.ModsJSON, pack.CapabilitiesJSON,
		pack.ManifestJSON, now, now)
	if err != nil {
		return err
	}
	inserted, err := result.RowsAffected()
	if err != nil {
		return err
	}
	if inserted == 0 {
		// A content hash is an immutable namespace. Once definitions exist for it,
		// a later client cannot replace them by reusing the same hash string.
		return nil
	}
	items, err = resolveOfcmItemTemplates(ctx, tx, items)
	if err != nil {
		return err
	}
	for _, item := range items {
		var staticCollision int
		if err := tx.QueryRowContext(ctx, `
			SELECT COUNT(*) FROM item_def WHERE item_id=?`, item.ItemID).Scan(&staticCollision); err != nil {
			return err
		}
		if staticCollision != 0 {
			return fmt.Errorf("ofcm item conflicts with static definition: %s", item.ItemID)
		}
		numericHint := item.NumericID
		if numericHint < 0 {
			numericHint = 0
		}
		if _, err := tx.ExecContext(ctx, `
			INSERT INTO ofcm_item_definition(content_hash,item_id,numeric_hint,display_name,category,kind,brand,
			                                 config_type,attrs_json,config_json,asset_ids_json,created_at,updated_at)
			VALUES(?,?,?,?,?,?,?,?,?,?,?,?,?)
			ON CONFLICT(content_hash,item_id) DO UPDATE SET
			  numeric_hint=excluded.numeric_hint, display_name=excluded.display_name,
			  category=excluded.category, kind=excluded.kind, brand=excluded.brand,
			  config_type=excluded.config_type, attrs_json=excluded.attrs_json,
			  config_json=excluded.config_json, asset_ids_json=excluded.asset_ids_json,
			  updated_at=excluded.updated_at`,
			pack.ContentHash, item.ItemID, numericHint, item.DisplayName, item.Category, item.Kind, item.Brand,
			item.ConfigType, item.AttrsJSON, item.ConfigJSON, item.AssetIDsJSON, now, now); err != nil {
			return err
		}
	}
	return nil
}

// BindOfcmItemNumericIDs 将客户端实际分配的 numericId 绑定到当前玩家和内容包。
func (d *DB) BindOfcmItemNumericIDs(ctx context.Context, userID int64, contentHash string, bindings []OfcmItemBinding) error {
	return d.BindOfcmLoginItems(ctx, userID, contentHash, bindings, 0)
}

// BindOfcmLoginItems publishes the complete catalog and readiness in one transaction.
func (d *DB) BindOfcmLoginItems(ctx context.Context, userID int64, contentHash string, bindings []OfcmItemBinding, epoch int64) error {
	contentHash = strings.TrimSpace(contentHash)
	if userID <= 0 || contentHash == "" || len(bindings) == 0 {
		return fmt.Errorf("invalid item binding request")
	}
	tx, err := d.SQL.BeginTx(ctx, nil)
	if err != nil {
		return err
	}
	defer tx.Rollback()
	if epoch > 0 {
		result, err := tx.ExecContext(ctx, `UPDATE ofcm_login_catalog SET ready=1
    WHERE userid=? AND login_epoch=? AND content_hash=? AND item_count=?
      AND EXISTS(SELECT 1 FROM gw_ofcm_binding b WHERE b.userid=ofcm_login_catalog.userid
       AND b.content_hash=ofcm_login_catalog.content_hash AND b.accepted=1 AND b.expires_at>=?)`,
			userID, epoch, contentHash, len(bindings), time.Now().Unix())
		if err != nil {
			return err
		}
		if n, e := result.RowsAffected(); e != nil || n != 1 {
			return fmt.Errorf("ofcm_login_catalog_mismatch")
		}
	}
	if _, err := tx.ExecContext(ctx,
		`DELETE FROM ofcm_player_item_numeric WHERE userid=? AND content_hash=?`, userID, contentHash); err != nil {
		return err
	}
	seenItem := make(map[string]struct{}, len(bindings))
	seenNumeric := make(map[int64]struct{}, len(bindings))
	now := float64(time.Now().Unix())
	for _, binding := range bindings {
		binding.SystemID = strings.TrimSpace(binding.SystemID)
		if binding.SystemID == "" || binding.NumericID <= 0 {
			return fmt.Errorf("invalid item binding")
		}
		if _, exists := seenItem[binding.SystemID]; exists {
			return fmt.Errorf("duplicate ofcm item binding: %s", binding.SystemID)
		}
		if _, exists := seenNumeric[binding.NumericID]; exists {
			return fmt.Errorf("duplicate ofcm numeric binding: %d", binding.NumericID)
		}
		seenItem[binding.SystemID] = struct{}{}
		seenNumeric[binding.NumericID] = struct{}{}
		var definitionCount int
		if err := tx.QueryRowContext(ctx, `
			SELECT COUNT(*) FROM ofcm_item_definition WHERE content_hash=? AND item_id=?`,
			contentHash, binding.SystemID).Scan(&definitionCount); err != nil {
			return err
		}
		if definitionCount != 1 {
			return fmt.Errorf("ofcm item binding target not found: %s", binding.SystemID)
		}
		var staticCollision int
		if err := tx.QueryRowContext(ctx,
			`SELECT COUNT(*) FROM item_def WHERE numeric_id=?`, binding.NumericID).Scan(&staticCollision); err != nil {
			return err
		}
		if staticCollision != 0 {
			return fmt.Errorf("ofcm numeric id conflicts with static definition: %d", binding.NumericID)
		}
		if _, err := tx.ExecContext(ctx, `
			INSERT INTO ofcm_player_item_numeric(userid,content_hash,item_id,numeric_id,updated_at)
			VALUES(?,?,?,?,?)`, userID, contentHash, binding.SystemID, binding.NumericID, now); err != nil {
			return fmt.Errorf("insert ofcm numeric binding %s: %w", binding.SystemID, err)
		}
	}
	return tx.Commit()
}

func (d *DB) getOfcmItemDefByNumericID(ctx context.Context, userID, numericID int64) (*ItemDef, error) {
	if userID <= 0 {
		return nil, sql.ErrNoRows
	}
	row := d.SQL.QueryRowContext(ctx, `
		SELECT n.numeric_id, d.item_id, d.category, d.kind, d.brand, d.attrs_json, d.content_hash
		  FROM ofcm_player_item_numeric n
		  JOIN gw_ofcm_binding b ON b.userid=n.userid AND b.content_hash=n.content_hash
		  JOIN ofcm_item_definition d ON d.content_hash=n.content_hash AND d.item_id=n.item_id
		 WHERE n.userid=? AND n.numeric_id=? AND b.accepted=1 AND b.expires_at>=?
		 ORDER BY b.updated_at DESC LIMIT 1`, userID, numericID, float64(time.Now().Unix()))
	return scanOfcmItemDefRow(row)
}

func (d *DB) getOfcmItemDefByItemID(ctx context.Context, userID int64, itemID string) (*ItemDef, error) {
	if userID <= 0 || strings.TrimSpace(itemID) == "" {
		return nil, sql.ErrNoRows
	}
	row := d.SQL.QueryRowContext(ctx, `
		SELECT n.numeric_id, d.item_id, d.category, d.kind, d.brand, d.attrs_json, d.content_hash
		  FROM ofcm_player_item_numeric n
		  JOIN gw_ofcm_binding b ON b.userid=n.userid AND b.content_hash=n.content_hash
		  JOIN ofcm_item_definition d ON d.content_hash=n.content_hash AND d.item_id=n.item_id
		 WHERE n.userid=? AND n.item_id=? AND b.accepted=1 AND b.expires_at>=?
		 ORDER BY b.updated_at DESC LIMIT 1`, userID, strings.TrimSpace(itemID), float64(time.Now().Unix()))
	return scanOfcmItemDefRow(row)
}

// GetItemDefForItem 先按物品 GUID 的原始内容来源解析，再回退当前玩家绑定。
// 这样 Mod 升级或卸载后，已经存在于玩家背包里的物品仍能按创建时的定义解码。
func (d *DB) GetItemDefForItem(ctx context.Context, it *Item) (*ItemDef, error) {
	if d == nil || d.SQL == nil || it == nil {
		return nil, sql.ErrNoRows
	}
	// Static definitions always win and never depend on OFCM state.
	static := &ItemDef{}
	if err := d.SQL.QueryRowContext(ctx, `
		SELECT numeric_id, COALESCE(item_id,''), COALESCE(category,0), COALESCE(kind,''),
		       COALESCE(brand,''), COALESCE(attrs_json,'')
		  FROM item_def WHERE numeric_id=?`, it.NumericID).Scan(
		&static.NumericID, &static.ItemID, &static.Category, &static.Kind,
		&static.Brand, &static.AttrsJSON); err == nil {
		return static, nil
	} else if err != sql.ErrNoRows {
		return nil, err
	}
	// Keep the creation-time attributes. Only the client catalog number follows
	// the owner's active binding, and only for a compatible definition.
	owner := ItemOwnerFromContext(ctx)
	if owner != it.UID {
		owner = 0
	}
	row := d.SQL.QueryRowContext(ctx, `
		SELECT CASE WHEN live.category=d.category AND live.config_type=d.config_type
		            THEN n.numeric_id ELSE ? END,
		       d.item_id, d.category, d.kind, d.brand, d.attrs_json, d.content_hash
		  FROM ofcm_item_origin o
		  JOIN ofcm_item_definition d ON d.content_hash=o.content_hash AND d.item_id=o.item_id
		  LEFT JOIN gw_ofcm_binding b ON b.userid=? AND b.accepted=1 AND b.expires_at>=?
		  LEFT JOIN ofcm_player_item_numeric n
		    ON n.userid=b.userid AND n.content_hash=b.content_hash AND n.item_id=o.item_id
		  LEFT JOIN ofcm_item_definition live ON live.content_hash=n.content_hash AND live.item_id=n.item_id
		 WHERE o.guid=?`, it.NumericID, owner, float64(time.Now().Unix()), strings.TrimSpace(it.GUID))
	def, err := scanOfcmItemDefRow(row)
	if err == nil || (!isMissingOfcmTable(err) && err != sql.ErrNoRows) {
		return def, err
	}
	return d.getOfcmItemDefByItemID(ctx, ItemOwnerFromContext(ctx), it.ItemID)
}

// GetItemPartDef resolves nested factory parts that have no item row of
// their own. Their numeric IDs belong to the owner's catalog at purchase,
// even after a new revision is activated or a session ends.
func (d *DB) GetItemPartDef(ctx context.Context, parentGUID string, numericID int64, factorySlot func() string) (*ItemDef, error) {
	active, err := d.GetItemDef(ctx, numericID)
	if (active != nil && active.ContentHash == "") || parentGUID == "" || (err != nil && err != sql.ErrNoRows) {
		return active, err
	}
	owner := ItemOwnerFromContext(ctx)
	if owner <= 0 {
		return nil, sql.ErrNoRows
	}
	var hash string
	var uid int64
	e := d.SQL.QueryRowContext(ctx, `
		SELECT o.content_hash, p.uid FROM ofcm_item_origin o
		  JOIN item p ON p.guid=o.guid
		 WHERE o.guid=?`, parentGUID).Scan(&hash, &uid)
	if e == sql.ErrNoRows || isMissingOfcmTable(e) {
		// During creation the parent is not yet persisted.
		return active, err
	}
	if e != nil {
		return nil, e
	}
	if owner != uid {
		return nil, sql.ErrNoRows
	}
	// Rebinding even the same content hash replaces the per-owner numeric
	// lookup. Recover factory parts from the immutable definition of their
	// parent. Only the protocol adapter knows how to identify a factory slot.
	if key := factorySlot(); key != "" {
		return scanOfcmItemDefRow(d.SQL.QueryRowContext(ctx, `
			SELECT ?, part.item_id, part.category, part.kind, part.brand, part.attrs_json, part.content_hash
			  FROM ofcm_item_origin o
			  JOIN ofcm_item_definition host ON host.content_hash=o.content_hash AND host.item_id=o.item_id
			  JOIN ofcm_item_definition part ON part.content_hash=o.content_hash
			   AND part.item_id=json_extract(host.attrs_json,?)
			 WHERE o.guid=? AND o.content_hash=?`, numericID, "$."+key+".nhjofmmmngl", parentGUID, hash))
	}
	if active != nil && active.ContentHash == hash {
		return active, nil
	}
	return scanOfcmItemDefRow(d.SQL.QueryRowContext(ctx, `
		SELECT n.numeric_id, d.item_id, d.category, d.kind, d.brand, d.attrs_json, d.content_hash
		  FROM ofcm_player_item_numeric n
		  JOIN ofcm_item_definition d ON d.content_hash=n.content_hash AND d.item_id=n.item_id
		 WHERE n.content_hash=? AND n.userid=? AND n.numeric_id=?`, hash, uid, numericID))
}

func scanOfcmItemDefRow(row *sql.Row) (*ItemDef, error) {
	def := &ItemDef{}
	if err := row.Scan(&def.NumericID, &def.ItemID, &def.Category, &def.Kind, &def.Brand,
		&def.AttrsJSON, &def.ContentHash); err != nil {
		if isMissingOfcmTable(err) {
			return nil, sql.ErrNoRows
		}
		return nil, err
	}
	return def, nil
}

// RecordOfcmItemOriginTx 在创建 OFCM 物品的同一事务内记录定义来源。
func RecordOfcmItemOriginTx(ctx context.Context, tx *sql.Tx, guid, contentHash, itemID string) error {
	if tx == nil || strings.TrimSpace(guid) == "" || strings.TrimSpace(contentHash) == "" || strings.TrimSpace(itemID) == "" {
		return nil
	}
	_, err := tx.ExecContext(ctx, `
		INSERT INTO ofcm_item_origin(guid,content_hash,item_id,created_at) VALUES(?,?,?,?)
		ON CONFLICT(guid) DO UPDATE SET content_hash=excluded.content_hash,item_id=excluded.item_id`,
		guid, contentHash, itemID, float64(time.Now().Unix()))
	if isMissingOfcmTable(err) {
		return nil
	}
	return err
}

// ListOfcmItemDefs 返回服务端已接收的 OFCM 物品定义（管理端/诊断用）。
func (d *DB) ListOfcmItemDefs(ctx context.Context) ([]OfcmItemDef, error) {
	rows, err := d.SQL.QueryContext(ctx, `
		SELECT item_id, numeric_hint, content_hash, display_name, category, kind, brand,
		       config_type, attrs_json, config_json, asset_ids_json
		  FROM ofcm_item_definition ORDER BY category, item_id, content_hash`)
	if err != nil {
		return nil, err
	}
	defer rows.Close()
	var out []OfcmItemDef
	for rows.Next() {
		var item OfcmItemDef
		if err := rows.Scan(&item.ItemID, &item.NumericID, &item.ContentHash, &item.DisplayName,
			&item.Category, &item.Kind, &item.Brand, &item.ConfigType, &item.AttrsJSON,
			&item.ConfigJSON, &item.AssetIDsJSON); err != nil {
			return nil, err
		}
		out = append(out, item)
	}
	return out, rows.Err()
}

// OfcmItemDefJSON 便于网关把结构体写入 manifest 时保持一致。
func OfcmItemDefJSON(value any) string {
	data, _ := json.Marshal(value)
	return string(data)
}

func isMissingOfcmTable(err error) bool {
	return err != nil && strings.Contains(err.Error(), "no such table: ofcm_")
}

// OfcmContentDefinition is the pack-scoped storage form of an arbitrary
// creative definition supplied by a client or a server Mod package.
type OfcmContentDefinition struct {
	ContentHash    string
	ContentID      string
	ModID          string
	Kind           string
	DisplayName    string
	PropertiesJSON string
	DataJSON       string
}

type OfcmContentMatch struct {
	ContentHash    string
	ContentID      string
	ModID          string
	Kind           string
	DisplayName    string
	PropertiesJSON string
	DataJSON       string
}

type OfcmShopDefinition struct {
	NativeStoreID string
	WaterMapID    string
	ContentHash   string
	ShopID        string
	ModID         string
	DisplayName   string
	DataJSON      string
}

type OfcmPOIDefinition struct {
	ContentHash    string
	MapID          string
	ModID          string
	POIID          string
	Kind           string
	Interaction    string
	PropertiesJSON string
}

// SaveOfcmContentDefinitions persists the generic content carried by a client
// handshake. A content hash is immutable: definitions are written once and
// never replaced by a later client reusing the same hash.
func (d *DB) SaveOfcmContentDefinitions(ctx context.Context, contentHash string, definitions []OfcmContentDefinition) error {
	contentHash = strings.TrimSpace(contentHash)
	if d == nil || d.SQL == nil || contentHash == "" {
		return fmt.Errorf("invalid ofcm content definitions")
	}
	if len(definitions) == 0 {
		return nil
	}
	tx, err := d.SQL.BeginTx(ctx, nil)
	if err != nil {
		return err
	}
	defer tx.Rollback()
	if err := saveOfcmContentDefinitionsTx(ctx, tx, contentHash, definitions); err != nil {
		return err
	}
	return tx.Commit()
}

func saveOfcmContentDefinitionsTx(ctx context.Context, tx *sql.Tx, contentHash string, definitions []OfcmContentDefinition) error {
	if len(definitions) == 0 {
		return nil
	}
	// Reserve the WAL writer before taking a read snapshot. If the game
	// server commits during login, upgrading a stale snapshot would fail
	// with SQLITE_BUSY_SNAPSHOT instead of waiting for busy_timeout.
	if _, err := tx.ExecContext(ctx,
		`UPDATE ofcm_content_definition SET updated_at=updated_at WHERE 0`); err != nil {
		return err
	}
	var existing int
	if err := tx.QueryRowContext(ctx,
		`SELECT COUNT(*) FROM ofcm_content_definition WHERE content_hash=?`, contentHash).Scan(&existing); err != nil {
		return err
	}
	if existing > 0 {
		return nil
	}
	now := float64(time.Now().Unix())
	seen := make(map[string]struct{}, len(definitions))
	for _, definition := range definitions {
		definition.ContentID = strings.TrimSpace(definition.ContentID)
		definition.ModID = strings.TrimSpace(definition.ModID)
		definition.Kind = strings.TrimSpace(definition.Kind)
		if definition.ContentID == "" || definition.ModID == "" || definition.Kind == "" {
			return fmt.Errorf("invalid ofcm content definition")
		}
		if _, ok := seen[definition.ContentID]; ok {
			return fmt.Errorf("duplicate ofcm content id: %s", definition.ContentID)
		}
		seen[definition.ContentID] = struct{}{}
		if strings.TrimSpace(definition.PropertiesJSON) == "" {
			definition.PropertiesJSON = "{}"
		}
		if strings.TrimSpace(definition.DataJSON) == "" {
			definition.DataJSON = "{}"
		}
		if _, err := tx.ExecContext(ctx, `
			INSERT INTO ofcm_content_definition(content_hash,content_id,mod_id,kind,display_name,
			                                     properties_json,data_json,updated_at)
			VALUES(?,?,?,?,?,?,?,?)`,
			contentHash, definition.ContentID, definition.ModID, definition.Kind,
			definition.DisplayName, definition.PropertiesJSON, definition.DataJSON, now); err != nil {
			return err
		}
		switch strings.ToLower(definition.Kind) {
		case "map":
			if err := ReplaceOfcmMapPOIs(ctx, tx, contentHash, definition.ContentID, []byte(definition.DataJSON)); err != nil {
				return err
			}
		case "shop":
			if err := insertOfcmShop(ctx, tx, contentHash, definition.ModID, definition); err != nil {
				return err
			}
		}
	}
	return IndexOfcmFishContentTx(ctx, tx, contentHash, definitions)
}

// ReplaceOfcmMapPOIs validates all rows before changing the registry.
func ReplaceOfcmMapPOIs(ctx context.Context, tx *sql.Tx, contentHash, mapID string, data json.RawMessage) error {
	points, err := ofcmcontent.ParseMapPoints(mapID, data)
	if err != nil {
		return err
	}
	if _, err := tx.ExecContext(ctx,
		`DELETE FROM ofcm_map_poi WHERE content_hash=? AND map_content_id=?`, contentHash, mapID); err != nil {
		return err
	}
	for _, poi := range points {
		poi.ID = strings.TrimSpace(poi.ID)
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

func insertOfcmShop(ctx context.Context, tx *sql.Tx, contentHash, modID string, definition OfcmContentDefinition) error {
	var data map[string]any
	if definition.DataJSON != "" && json.Unmarshal([]byte(definition.DataJSON), &data) != nil {
		return fmt.Errorf("shop %s has invalid data", definition.ContentID)
	}
	raw, _ := json.Marshal(data)
	_, err := tx.ExecContext(ctx, `
		INSERT INTO ofcm_shop(content_hash,shop_id,mod_id,display_name,data_json,updated_at)
		VALUES(?,?,?,?,?,?)`,
		contentHash, definition.ContentID, modID, definition.DisplayName, string(raw), float64(time.Now().Unix()))
	return err
}

// ActiveMapContentSQL is shared by map, POI and shelf lookups. Installed
// definitions win even if a handshake still contains a removed entry.
// Legacy global installs without a hash retain their original visibility.
const ActiveMapContentSQL = `d.content_hash=COALESCE(
    NULLIF(mi.contract_hash,''),NULLIF(mi.server_hash,''),
    CASE WHEN lower(json_extract(mi.manifest_json,'$.scope'))='global'
         THEN d.content_hash ELSE b.content_hash END)`

// Bind lookups to the negotiated pack or enabled server contract. The mod
// list alone also matches retired versions. Pre-contract global installs
// are the only ones that have neither a pack binding nor an install hash.
// d = source definition, b = accepted binding, mi = install.
const ofcmVisibleDefinition = `
		   AND COALESCE(mi.enabled,1)=1
		   AND (
		     lower(COALESCE(json_extract(mi.manifest_json,'$.scope'),'player'))='global'
		     OR EXISTS (
		       SELECT 1 FROM json_each(COALESCE(b.mods_json,'[]')) j
		        WHERE lower(COALESCE(json_extract(j.value,'$.id'),''))=lower(d.mod_id)
		     )
		   )
		   AND (d.content_hash=b.content_hash
		        OR d.content_hash=COALESCE(NULLIF(mi.contract_hash,''),NULLIF(mi.server_hash,''))
		        OR (COALESCE(NULLIF(mi.contract_hash,''),NULLIF(mi.server_hash,'')) IS NULL
		            AND lower(json_extract(mi.manifest_json,'$.scope'))='global'))
`

// The server contract and the negotiated aggregate index the same mod
// under different hashes. Both maps and fish must choose the same authority.
const ofcmDefinitionOrder = `ORDER BY CASE
		            WHEN d.content_hash=COALESCE(NULLIF(mi.contract_hash,''),NULLIF(mi.server_hash,''),'#') THEN 0
		            WHEN d.content_hash=COALESCE(b.content_hash,'') THEN 1
		            ELSE 2
		          END,
		          d.updated_at DESC, d.content_hash, d.content_id`

// ResolveOfcmContent returns the definition visible to this player. Player
// scope requires the definition's owning Mod in the active binding. Global
// installed Mods are visible to every player.
func (d *DB) ResolveOfcmContent(ctx context.Context, userID int64, contentID, kind string) (OfcmContentMatch, bool, error) {
	var match OfcmContentMatch
	if d == nil || d.SQL == nil || userID <= 0 || strings.TrimSpace(contentID) == "" {
		return match, false, nil
	}
	err := d.SQL.QueryRowContext(ctx, `
		WITH current AS (
		  SELECT content_hash, mods_json FROM gw_ofcm_binding
		   WHERE userid=? AND accepted=1 AND expires_at>=?
		)
		SELECT d.content_hash,d.content_id,d.mod_id,d.kind,d.display_name,d.properties_json,d.data_json
		  FROM ofcm_content_definition d
		  LEFT JOIN current b ON 1=1
		  LEFT JOIN ofcm_mod_install mi ON mi.mod_id=d.mod_id
		 WHERE d.content_id=? AND lower(d.kind)=lower(?)
           AND (lower(d.kind) NOT IN ('map','shop') OR `+ActiveMapContentSQL+`)
		   AND (
		     COALESCE(mi.enabled,1)=1
		     AND lower(COALESCE(json_extract(mi.manifest_json,'$.scope'),'player'))='global'
		     OR (COALESCE(mi.enabled,1)=1 AND EXISTS (
		       SELECT 1 FROM json_each(COALESCE(b.mods_json,'[]')) j
		        WHERE lower(COALESCE(json_extract(j.value,'$.id'),''))=lower(d.mod_id)
		     ))
		   )
		 ORDER BY CASE
		            WHEN d.content_hash=COALESCE(NULLIF(mi.contract_hash,''),NULLIF(mi.server_hash,''),'#') THEN 0
		            WHEN d.content_hash=COALESCE(b.content_hash,'') THEN 1
		            ELSE 2
		          END,
		          d.updated_at DESC
		 LIMIT 1`, userID, float64(time.Now().Unix()), strings.TrimSpace(contentID), strings.TrimSpace(kind)).
		Scan(&match.ContentHash, &match.ContentID, &match.ModID, &match.Kind, &match.DisplayName,
			&match.PropertiesJSON, &match.DataJSON)
	if err == sql.ErrNoRows {
		return match, false, nil
	}
	if err != nil {
		if isMissingOfcmTable(err) {
			return match, false, nil
		}
		return match, false, err
	}
	return match, true, nil
}

func (d *DB) ResolveOfcmShop(ctx context.Context, userID int64, shopID string) (OfcmShopDefinition, bool, error) {
	var shop OfcmShopDefinition
	if d == nil || d.SQL == nil || userID <= 0 || strings.TrimSpace(shopID) == "" {
		return shop, false, nil
	}
	err := d.SQL.QueryRowContext(ctx, `
		WITH current AS (
		  SELECT content_hash, mods_json FROM gw_ofcm_binding
		   WHERE userid=? AND accepted=1 AND expires_at>=?
		)
		SELECT s.content_hash,s.shop_id,s.mod_id,s.display_name,s.data_json,
		       COALESCE(json_extract(d.properties_json,'$.waterMapId'),''),
               COALESCE(json_extract(d.properties_json,'$.nativeStoreId'),'')
		  FROM ofcm_shop s
		  JOIN ofcm_content_definition d
		    ON d.content_hash=s.content_hash AND d.content_id=s.shop_id AND lower(d.kind)='shop'
		  LEFT JOIN current b ON 1=1
		  LEFT JOIN ofcm_mod_install mi ON mi.mod_id=d.mod_id
		 WHERE (s.shop_id=? OR json_extract(d.properties_json,'$.nativeStoreId')=?)
           AND `+ActiveMapContentSQL+`
		   AND (
		     COALESCE(mi.enabled,1)=1
		     AND lower(COALESCE(json_extract(mi.manifest_json,'$.scope'),'player'))='global'
		     OR (COALESCE(mi.enabled,1)=1 AND EXISTS (
		       SELECT 1 FROM json_each(COALESCE(b.mods_json,'[]')) j
		        WHERE lower(COALESCE(json_extract(j.value,'$.id'),''))=lower(d.mod_id)
		     ))
		   )
		 ORDER BY CASE WHEN s.shop_id=? THEN 0 ELSE 1 END,
		          CASE
		            WHEN s.content_hash=COALESCE(NULLIF(mi.contract_hash,''),NULLIF(mi.server_hash,''),'#') THEN 0
		            WHEN s.content_hash=COALESCE(b.content_hash,'') THEN 1
		            ELSE 2
		          END,
		          s.updated_at DESC
		 LIMIT 1`, userID, float64(time.Now().Unix()), strings.TrimSpace(shopID), strings.TrimSpace(shopID), strings.TrimSpace(shopID)).
		Scan(&shop.ContentHash, &shop.ShopID, &shop.ModID, &shop.DisplayName, &shop.DataJSON, &shop.WaterMapID, &shop.NativeStoreID)
	if err == sql.ErrNoRows {
		return shop, false, nil
	}
	if err != nil {
		if isMissingOfcmTable(err) {
			return shop, false, nil
		}
		return shop, false, err
	}
	return shop, true, nil
}

func (d *DB) ResolveOfcmPOI(ctx context.Context, userID int64, mapID, poiID string) (OfcmPOIDefinition, bool, error) {
	var poi OfcmPOIDefinition
	if d == nil || d.SQL == nil || userID <= 0 || strings.TrimSpace(mapID) == "" || strings.TrimSpace(poiID) == "" {
		return poi, false, nil
	}
	err := d.SQL.QueryRowContext(ctx, `
		WITH current AS (
		  SELECT content_hash, mods_json FROM gw_ofcm_binding
		   WHERE userid=? AND accepted=1 AND expires_at>=?
		)
		SELECT p.content_hash,p.map_content_id,d.mod_id,p.poi_id,p.kind,p.interaction,p.properties_json
		  FROM ofcm_map_poi p
		  JOIN ofcm_content_definition d
		    ON d.content_hash=p.content_hash AND d.content_id=p.map_content_id AND lower(d.kind)='map'
		  LEFT JOIN current b ON 1=1
		  LEFT JOIN ofcm_mod_install mi ON mi.mod_id=d.mod_id
		 WHERE p.map_content_id=? AND p.poi_id=?
           AND `+ActiveMapContentSQL+`
		   AND (
		     COALESCE(mi.enabled,1)=1
		     AND lower(COALESCE(json_extract(mi.manifest_json,'$.scope'),'player'))='global'
		     OR (COALESCE(mi.enabled,1)=1 AND EXISTS (
		       SELECT 1 FROM json_each(COALESCE(b.mods_json,'[]')) j
		        WHERE lower(COALESCE(json_extract(j.value,'$.id'),''))=lower(d.mod_id)
		     ))
		   )
		 ORDER BY CASE
		            WHEN p.content_hash=COALESCE(NULLIF(mi.contract_hash,''),NULLIF(mi.server_hash,''),'#') THEN 0
		            WHEN p.content_hash=COALESCE(b.content_hash,'') THEN 1
		            ELSE 2
		          END,
		          d.updated_at DESC
		 LIMIT 1`, userID, float64(time.Now().Unix()), strings.TrimSpace(mapID), strings.TrimSpace(poiID)).
		Scan(&poi.ContentHash, &poi.MapID, &poi.ModID, &poi.POIID, &poi.Kind, &poi.Interaction, &poi.PropertiesJSON)
	if err == sql.ErrNoRows {
		return poi, false, nil
	}
	if err != nil {
		if isMissingOfcmTable(err) {
			return poi, false, nil
		}
		return poi, false, err
	}
	// Existing installations may still contain the untrimmed kind.
	poi.Kind = ofcmcontent.NormalizeMapServiceKind(poi.Kind)
	return poi, true, nil
}

func (d *DB) OfcmUserBoundToMod(ctx context.Context, userID int64, modID string) (bool, error) {
	if d == nil || d.SQL == nil || userID <= 0 || strings.TrimSpace(modID) == "" {
		return false, nil
	}
	var modsJSON string
	err := d.SQL.QueryRowContext(ctx, `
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
		if strings.EqualFold(strings.TrimSpace(mod.ID), strings.TrimSpace(modID)) {
			return true, nil
		}
	}
	return false, nil
}

func (d *DB) OfcmModScope(ctx context.Context, modID string) (string, error) {
	var raw string
	err := d.SQL.QueryRowContext(ctx,
		`SELECT manifest_json FROM ofcm_mod_install WHERE mod_id=?`, strings.TrimSpace(modID)).Scan(&raw)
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
		return "", err
	}
	if strings.TrimSpace(manifest.Scope) == "" {
		return "player", nil
	}
	return strings.ToLower(strings.TrimSpace(manifest.Scope)), nil
}

// OfcmUserHasTeleportCapability 判断玩家当前有效绑定的任一已安装 Mod 是否声明
// 了 player.teleport 服务端能力。OFCM 免旅费通行以此为准。
func (d *DB) OfcmUserHasTeleportCapability(ctx context.Context, userID int64) (bool, error) {
	if d == nil || d.SQL == nil || userID <= 0 {
		return false, nil
	}
	var modsJSON string
	err := d.SQL.QueryRowContext(ctx, `
		SELECT mods_json FROM gw_ofcm_binding
		 WHERE userid=? AND accepted=1 AND expires_at>=?`,
		userID, float64(time.Now().Unix())).Scan(&modsJSON)
	if err == sql.ErrNoRows {
		return false, nil
	}
	if err != nil {
		if isMissingOfcmTable(err) {
			return false, nil
		}
		return false, err
	}
	var mods []struct {
		ID string `json:"id"`
	}
	if err := json.Unmarshal([]byte(modsJSON), &mods); err != nil {
		return false, err
	}
	for _, mod := range mods {
		modID := strings.TrimSpace(mod.ID)
		if modID == "" {
			continue
		}
		var capabilitiesJSON string
		err := d.SQL.QueryRowContext(ctx, `
			SELECT COALESCE(capabilities_json,'[]') FROM ofcm_mod_install
			 WHERE lower(mod_id)=lower(?) AND enabled=1`, modID).Scan(&capabilitiesJSON)
		if err == sql.ErrNoRows {
			continue
		}
		if err != nil {
			if isMissingOfcmTable(err) {
				return false, nil
			}
			return false, err
		}
		var capabilities []string
		if err := json.Unmarshal([]byte(capabilitiesJSON), &capabilities); err != nil {
			continue
		}
		for _, capability := range capabilities {
			if strings.EqualFold(strings.TrimSpace(capability), "player.teleport") {
				return true, nil
			}
		}
	}
	return false, nil
}
