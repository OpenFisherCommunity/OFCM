package gameserver

import (
	"context"
	"database/sql"
	"encoding/json"
	"fmt"
	"strings"

	"rf4server/internal/proto"
	"rf4server/internal/store"
	"rf4server/internal/wiregen"
)

// The vanilla class fallback can serialize a placeholder for a category with
// no inventory adapter. That is not a usable purchase. Exercise the actual
// inventory projection before taking money or persisting any extension item.
func (s *Server) preflightOfcmItem(ctx context.Context, def *store.ItemDef, row *store.Item) error {
	if def.Origin == nil {
		return nil
	}
	cls, ok := resolveWireClass(def)
	if !ok || row.WireClass != cls.Class || row.TypeID != cls.TypeID {
		return fmt.Errorf("ofcm_unsupported_inventory_category: %s (%d)", def.ItemID, def.Category)
	}
	if def.Category == 41 || def.Category == 42 {
		if _, err := ofcmUseTemplate(ctx, s.DB.SQL, row.UID, row, def, craftPartRule); err != nil {
			return err
		}
	}
	if def.Category == 26 {
		if _, err := ofcmConsumableRuleID(ctx, s.DB.SQL, row.UID, row, def); err != nil {
			return err
		}
	}
	tree, err := s.ItemToTree(ctx, row)
	if err == nil && tree != nil {
		_, err = proto.EncodeValue(tree, wiregen.Table())
		if err == nil {
			return nil
		}
	}
	return fmt.Errorf("ofcm_item_projection_failed: %s: %v", def.ItemID, err)
}

// Only the rule lookup is delegated. Ownership, quantity, cooldowns, caps,
// request receipts and the consumed GUID remain native and refer to the new
// item. An existing stack cannot change effects via an updated template.
func ofcmConsumableRuleID(ctx context.Context, q store.ItemQuery, uid int64, row *store.Item, def *store.ItemDef) (string, error) {
	if def.Origin == nil || def.Category != 26 {
		return def.ItemID, nil
	}
	// A stored definition identifies the item. Only a matching, active
	// template may confer an effect on the current player.
	active, err := store.LookupItemDefByItemID(ctx, q, row.ItemID)
	if err != nil {
		return "", err
	}
	if active.Origin == nil || active.Category != def.Category {
		return "", fmt.Errorf("ofcm_inactive_consumable: %s", row.ItemID)
	}
	base, err := ofcmUseTemplate(ctx, q, uid, row, active, "consumable.v1")
	if err != nil {
		return "", err
	}
	if base == "" {
		return def.ItemID, nil
	}
	kind, ok := consumableRestoreForItem(base)
	if !ok || !(kind == "food" || kind == "coffee" || kind == "tea" || kind == "cocoa") {
		return "", fmt.Errorf("ofcm_unsupported_use_template: %s", base)
	}
	return base, nil
}

// Resolve only a rule, never an inventory identity. Both the installed
// definition and, for an existing instance, its original definition must
// declare the same operation and the same stock item of the same category.
func ofcmUseTemplate(ctx context.Context, q store.ItemQuery, uid int64, row *store.Item, def *store.ItemDef, use string) (string, error) {
	var meta struct {
		Use string `json:"ofcmUse"`
	}
	if err := json.Unmarshal([]byte(def.AttrsJSON), &meta); err != nil {
		return "", err
	}
	if meta.Use == "" {
		return "", nil
	}
	if meta.Use != use || row.UID != uid || row.ItemID != def.ItemID {
		return "", fmt.Errorf("ofcm_invalid_use_binding: %s", def.ItemID)
	}
	var base string
	err := q.QueryRowContext(ctx, `
        SELECT b.item_id
          FROM ofcm_item_definition d
          JOIN item_def b ON b.item_id=json_extract(d.config_json,'$.templateSystemId') AND b.category=d.category
          LEFT JOIN ofcm_item_origin o ON o.guid=?
          LEFT JOIN ofcm_item_definition first ON first.content_hash=o.content_hash AND first.item_id=o.item_id
         WHERE d.content_hash=? AND d.item_id=? AND d.category=?
           AND json_extract(d.attrs_json,'$.ofcmUse')=?
           AND ((o.guid IS NULL AND ?=?) OR (o.item_id=d.item_id AND first.category=d.category AND
               json_extract(first.config_json,'$.templateSystemId')=b.item_id AND
               json_extract(first.attrs_json,'$.ofcmUse')=?))`, row.GUID, def.OfcmHash(), def.ItemID, def.Category, use, row.NumericID, def.NumericID, use).Scan(&base)
	if err != nil {
		return "", fmt.Errorf("ofcm_missing_use_template: %s: %w", def.ItemID, err)
	}
	return base, nil
}

const craftPartRule = "craft.part.v1"

func ofcmCraftDemandMatches(demand craftDemand, id, alias string) bool {
	for _, name := range demandAccepts(demand) {
		if name == alias || name == id {
			return true
		}
	}
	if demand.ItemID == "" && len(demand.Alternatives) == 0 {
		for _, category := range demand.Categories {
			if category == 42 {
				return true
			}
		}
	}
	return false
}

// A recipe may call for a named ingredient rather than merely a category.
// Look up each candidate at most once, in the same transaction as the debit.
func ofcmCraftNames(ctx context.Context, tx *sql.Tx, uid int64) func(*store.Item) string {
	names := make(map[string]string)
	return func(row *store.Item) string {
		if row == nil || row.UID != uid || !(strings.Contains(row.ItemID, ".") || strings.HasPrefix(row.ItemID, "ofcm_")) {
			return ""
		}
		if name, ok := names[row.GUID]; ok {
			return name
		}
		names[row.GUID] = ""
		def, err := itemDefByItemIDTx(store.WithItemOwner(ctx, uid), tx, row.ItemID)
		if err == nil && def != nil && def.Origin != nil && def.Category == 42 {
			if name, err := ofcmUseTemplate(ctx, tx, uid, row, def, craftPartRule); err == nil {
				names[row.GUID] = name
			}
		}
		return names[row.GUID]
	}
}

// Factory parts do not have separate rows. An old catalog number can now
// identify a completely unrelated item. Only translate confirmed factory
// slots on the outgoing tree; workshop replacements keep their identity.
func (s *Server) projectOfcmFactoryParts(ctx context.Context, it *store.Item, def *store.ItemDef, obj *proto.Value) {
	if def == nil || def.Origin == nil {
		return
	}
	var keys []string
	switch obj.Class {
	case "dgjinoebdop":
		keys = reelPartKeys
	case "oldfpclaabo":
		keys = leaderPartKeys
	case "dbjjakbbbfc":
		keys = ofcmOutboardSlots
	default:
		return
	}
	attrs := defAttrs(def)
	for _, key := range keys {
		i := fieldIdxByCS(obj.Class, key)
		if i < 0 || i >= obj.FieldCount() {
			continue
		}
		child := obj.Fields[i].Val
		if child == nil || child.Kind != proto.KindObj {
			continue
		}
		id, parent, num := fieldIdxByCS(child.Class, csGUID), fieldIdxByCS(child.Class, csParent), fieldIdxByCS(child.Class, csNumericID)
		if id < 0 || parent < 0 || num < 0 || max(id, parent, num) >= child.FieldCount() || child.Fields[parent].Hex != it.GUID || child.Fields[id].Hex != uuidLike(it.GUID, key) {
			continue
		}
		cfg, _ := attrs[key].(map[string]any)
		name, _ := cfg["nhjofmmmngl"].(string)
		if name == "" {
			continue
		}
		d, err := s.DB.GetItemDefByItemID(ctx, name)
		if err != nil || d.Origin == nil || d.NumericID <= 0 || categoryWireClass[d.Category].Class != child.Class {
			continue
		}
		child.Fields[num].Num = ptrU64(uint64(d.NumericID))
	}
}

// Deferred until after resolving static items: no GUID work for native gear.
func ofcmFactorySlot(child *proto.Value, parent string) string {
	i := fieldIdxByCS(child.Class, csGUID)
	if i < 0 || i >= child.FieldCount() || child.Fields[i].Hex == "" {
		return ""
	}
	for _, slots := range [][]string{reelPartKeys, leaderPartKeys, ofcmOutboardSlots} {
		for _, key := range slots {
			if child.Fields[i].Hex == uuidLike(parent, key) {
				return key
			}
		}
	}
	return ""
}
