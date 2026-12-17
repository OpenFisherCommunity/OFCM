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
	if def.ContentHash == "" {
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

type ofcmQuery interface {
	QueryRowContext(context.Context, string, ...any) *sql.Row
}

// Only the rule lookup is delegated. Ownership, quantity, cooldowns, caps,
// request receipts and the consumed GUID remain native and refer to the new
// item. An existing stack cannot change effects via an updated template.
func ofcmConsumableRuleID(ctx context.Context, q ofcmQuery, uid int64, row *store.Item, def *store.ItemDef) (string, error) {
	if def.ContentHash == "" || def.Category != 26 {
		return def.ItemID, nil
	}
	base, err := ofcmUseTemplate(ctx, q, uid, row, def, "consumable.v1")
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
func ofcmUseTemplate(ctx context.Context, q ofcmQuery, uid int64, row *store.Item, def *store.ItemDef, use string) (string, error) {
	var meta struct {
		Use string `json:"ofcmUse"`
	}
	if err := json.Unmarshal([]byte(def.AttrsJSON), &meta); err != nil {
		return "", err
	}
	if meta.Use == "" {
		return "", nil
	}
	if meta.Use != use || row.UID != uid || row.ItemID != def.ItemID || row.NumericID != def.NumericID {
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
           AND (o.guid IS NULL OR (o.item_id=d.item_id AND first.category=d.category AND
               json_extract(first.config_json,'$.templateSystemId')=b.item_id AND
               json_extract(first.attrs_json,'$.ofcmUse')=?))`, row.GUID, def.ContentHash, def.ItemID, def.Category, use, use).Scan(&base)
	if err != nil {
		return "", fmt.Errorf("ofcm_missing_use_template: %s: %w", def.ItemID, err)
	}
	return base, nil
}

const craftPartRule = "craft.part.v1"

// A recipe may call for a named ingredient rather than merely a category.
// Look up each candidate at most once, in the same transaction as the debit.
func ofcmCraftNames(ctx context.Context, tx *sql.Tx, uid int64) func(*store.Item) string {
	names := make(map[string]string)
	return func(row *store.Item) string {
		if row == nil || row.UID != uid || !strings.Contains(row.ItemID, ".") {
			return ""
		}
		if name, ok := names[row.GUID]; ok {
			return name
		}
		names[row.GUID] = ""
		def, err := itemDefByNumericIDTx(store.WithItemOwner(ctx, uid), tx, row.NumericID)
		if err == nil && def != nil && def.ContentHash != "" && def.Category == 42 {
			if name, err := ofcmUseTemplate(ctx, tx, uid, row, def, craftPartRule); err == nil {
				names[row.GUID] = name
			}
		}
		return names[row.GUID]
	}
}
