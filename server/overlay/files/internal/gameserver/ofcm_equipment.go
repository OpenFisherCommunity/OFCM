package gameserver

import (
	"context"
	"encoding/json"
	"slices"
	"strings"

	"rf4server/internal/proto"
	"rf4server/internal/store"
	"rf4server/internal/wiregen"
)

// A few wire readers (e.g. the line guide) inherit the complete item
// layout but have no named descriptor. Never guess a field offset for an
// unknown class or for a derived item with additional fields.
func ofcmItemMeta(class string) wiregen.ClassInfo {
	meta := wiregen.ClassMeta[class]
	const base = "oafalmjejhh" // onobdmohahp
	if len(meta.Fields) == 0 && slices.Equal(wiregen.ClassOps[class], wiregen.ClassOps[base]) {
		for _, registered := range categoryWireClass {
			if class == registered.Class {
				return wiregen.ClassMeta[base]
			}
		}
	}
	return meta
}

var ofcmOutboardSlots = []string{"nihdfpilhnb", "jfhklihifip", "lncddibfjli", "glhibdhgonk", "fmlffmlmlep", "lkjljgdpaoi"}

// Static equipment is resolved in one lookup. An extension ID alone is
// ambiguous across pack updates; prefer the definition recorded on creation.
func (s *Server) ofcmGearDef(ctx context.Context, itemID, guid string) *store.ItemDef {
	itemID = strings.TrimSpace(itemID)
	if itemID == "" {
		return nil
	}
	def, _ := s.DB.GetItemDefByItemID(ctx, itemID)
	if guid == "" || (def != nil && def.ContentHash == "") {
		return def
	}
	row, err := s.DB.GetItemByGUID(ctx, guid)
	if err != nil || row == nil || row.ItemID != itemID {
		return nil
	}
	if owner := store.ItemOwnerFromContext(ctx); owner > 0 && owner != row.UID {
		return nil
	}
	original, err := s.DB.GetItemDefForItem(store.WithItemOwner(ctx, row.UID), row)
	if err != nil || original == nil || original.ItemID != itemID {
		return nil
	}
	return original
}

// Mirrors both client predicates (4.0.25034). The reel is a rod reference,
// not a normal rig slot. Empty size lists impose no extra restriction.
func ofcmReelFits(rod, reel *store.ItemDef) bool {
	if rod == nil || reel == nil || rod.Category != gearCatRod || reel.Category != gearCatReel {
		return false
	}
	var r struct {
		Kind  int   `json:"fopbhlmkcpe"`
		Power int   `json:"ndpfblpkagj"`
		Sizes []int `json:"omilihjoenk"`
	}
	var w struct {
		Kind int  `json:"fopbhlmkcpe"`
		Size *int `json:"gkfbafmbpam"`
	}
	if json.Unmarshal([]byte(rod.AttrsJSON), &r) != nil || json.Unmarshal([]byte(reel.AttrsJSON), &w) != nil || w.Size == nil {
		return false
	}
	if len(r.Sizes) > 0 {
		found := false
		for _, size := range r.Sizes {
			if size == *w.Size {
				found = true
				break
			}
		}
		if !found {
			return false
		}
	}
	switch r.Kind {
	case 1, 4, 5, 9, 10, 11, 13, 14:
		return w.Kind == 1
	case 2, 12:
		return w.Kind == 2 || w.Kind == 3 || (w.Kind == 4 && (r.Power < 1 || r.Power > 3))
	case 7, 8:
		return w.Kind == 5
	case 15, 16:
		return w.Kind == 1 || w.Kind == 3 || w.Kind == 4
	default:
		return false
	}
}

// Only return a known, owned rod. 17/1 and 17/2 always expect a typed 800,
// even for an empty response. Rejection must not send an inventory change.
func ofcmRodReply(ctx *Ctx, rodGUID string) ([]byte, bool) {
	s := ctx.Sess.Srv
	snap := buildRigSnapshot800(nil, nil, nil)
	if validRigGUID(rodGUID) {
		c := ctx.Sess.pushCtx()
		if row, e := s.DB.GetItemByGUID(c, rodGUID); e == nil && row != nil && row.UID == ctx.Sess.Userid && row.WireClass == "cnolibojkao" {
			snap = s.buildRigSnapshotForParent(c, rodGUID, "", "")
		}
	}
	body, err := proto.EncodeValue(snap, ctx.Sess.Table())
	return body, err == nil
}

// EnableOfcmEquipmentRules activates the client-version-specific checks for
// stock/stock pairs too. Called during OFCM startup, before sessions exist.
func (s *Server) EnableOfcmEquipmentRules() {
	s.ofcmEquipmentRules = true
}

// Resolve from the actual instances, including the original content hash
// for items that survived a content update.
func (s *Server) ofcmRodCanMount(c context.Context, uid int64, rodID, partID string) bool {
	if !validRigGUID(rodID) || !validRigGUID(partID) || rodID == partID {
		return false
	}
	rod, err := s.DB.GetItemByGUID(c, rodID)
	if err != nil || rod == nil || rod.UID != uid || rod.WireClass != "cnolibojkao" {
		return false
	}
	part, err := s.DB.GetItemByGUID(c, partID)
	if err != nil || part == nil || part.UID != uid {
		return false
	}
	if part.WireClass != "dgjinoebdop" {
		return true
	}
	rodDef, err := s.DB.GetItemDefForItem(c, rod)
	if err != nil {
		return false
	}
	partDef, err := s.DB.GetItemDefForItem(c, part)
	if err != nil || partDef == nil || rodDef == nil {
		return false
	}
	// A non-OFCM host keeps its upstream stock assembly behavior. Extension
	// items always require validation, including when loading an older save.
	if !s.ofcmEquipmentRules && partDef.ContentHash == "" && rodDef.ContentHash == "" {
		return true
	}
	return ofcmReelFits(rodDef, partDef)
}
