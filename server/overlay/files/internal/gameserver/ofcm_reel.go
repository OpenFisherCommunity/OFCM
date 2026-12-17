package gameserver

import (
	"context"
	"strconv"

	"rf4server/internal/store"
)

// A custom reel has its own ID, but repair variants belong to its static
// template. Resolve the *created* item's definition, not another player's
// current catalog. No verified donor means same-part service only.
func (s *Server) ofcmWorkshopKey(ctx context.Context, row *store.Item) string {
	def, err := s.DB.GetItemDefForItem(ctx, row)
	if err != nil || def == nil {
		return ""
	}
	if def.ContentHash == "" || def.Category != gearCatReel {
		return row.ItemID
	}
	model := s.ofcmReelModel(ctx, def)
	if model == "" {
		return ""
	}
	if _, found := s.compatFor(model, ""); !found {
		return ""
	}
	return model
}

// Workshop compatibility and mechanical strength are separate catalogs.
// Neither may borrow an entry from another content revision.
func (s *Server) ofcmReelModel(ctx context.Context, def *store.ItemDef) string {
	if def == nil || def.Category != gearCatReel {
		return ""
	}
	if def.ContentHash == "" {
		return def.ItemID
	}
	var model string
	err := s.DB.SQL.QueryRowContext(ctx, `SELECT base.item_id
        FROM ofcm_item_definition d
        JOIN item_def base ON base.item_id=json_extract(d.config_json,'$.templateSystemId')
        WHERE d.content_hash=? AND d.item_id=? AND base.category=d.category`,
		def.ContentHash, def.ItemID).Scan(&model)
	if err != nil {
		return ""
	}
	return model
}

func (s *Server) ofcmRootSpec(ctx context.Context, row *store.Item) (float64, bool) {
	if spec, ok := reelRootSpec(row.ItemID); ok {
		return spec, true
	}
	if s.DB == nil {
		return 0, false
	}
	def, err := s.DB.GetItemDefForItem(ctx, row)
	if err != nil || def == nil || def.ContentHash == "" {
		return 0, false
	}
	return reelRootSpec(s.ofcmReelModel(ctx, def))
}

// Replacement is separate from same-model repair. Only the stock parts
// offered for this exact reel may replace a nested factory component.
func (s *Server) ofcmReplacementAllowed(ctx context.Context, row *store.Item, slot int64, next *store.ItemDef) bool {
	if next == nil || next.Category != slot || next.ContentHash != "" || slot == 5 || slot == 36 {
		return false
	}
	key := s.ofcmWorkshopKey(ctx, row)
	if key == "" {
		return false
	}
	if slot == 10 { // All static reel oils are available at the workshop.
		return true
	}
	ids, found := s.compatFor(key, strconv.FormatInt(slot, 10))
	if found {
		for _, id := range ids {
			if next.ItemID == id {
				return true
			}
		}
	}
	return false
}
