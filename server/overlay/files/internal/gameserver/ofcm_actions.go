package gameserver

import (
	"context"
	"fmt"
	"strings"

	"rf4server/internal/proto"
)

// GrantModItem is the narrow server-side bridge used by a trusted overlay.
// It keeps inventory mutation and client item-tree pushes inside core.
func (s *Server) GrantModItem(ctx context.Context, userID int64, itemID, container string, count int64) error {
	if userID <= 0 || strings.TrimSpace(itemID) == "" || count <= 0 || count > 10000 {
		return fmt.Errorf("invalid grantItem request")
	}
	if container == "" {
		container = "backpack"
	}
	switch container {
	case "backpack", "rig", "house":
	default:
		return fmt.Errorf("grantItem container not allowed: %s", container)
	}
	items, err := s.grantItemUnits(ctx, userID, strings.TrimSpace(itemID), container, count)
	if err != nil {
		return err
	}
	for _, sess := range s.sessionsForUID(userID) {
		for _, item := range items {
			if tree, treeErr := s.ItemToTree(ctx, item); treeErr == nil {
				sess.Push(4, 22, proto.Args(proto.S("61"), tree))
			}
		}
	}
	return nil
}

// ConsumeModItem is the narrow server-side bridge used by a trusted overlay.
func (s *Server) ConsumeModItem(ctx context.Context, userID int64, guid string, count int64) error {
	if userID <= 0 || strings.TrimSpace(guid) == "" || count <= 0 || count > 10000 {
		return fmt.Errorf("invalid consumeItem request")
	}
	row, err := s.DB.GetItemByGUID(ctx, strings.TrimSpace(guid))
	if err != nil || row == nil || row.UID != userID {
		return fmt.Errorf("consumeItem target not owned by user")
	}
	took, err := s.consumeItemQtyErr(ctx, row, count)
	if err != nil {
		return fmt.Errorf("consumeItem failed: %w", err)
	}
	if took <= 0 {
		return fmt.Errorf("consumeItem failed: no items consumed")
	}
	for _, sess := range s.sessionsForUID(userID) {
		sess.Push4_21([]string{row.GUID})
		if row.Qty > 0 {
			if tree, treeErr := s.ItemToTree(ctx, row); treeErr == nil {
				sess.Push(4, 22, proto.Args(proto.S("61"), tree))
			}
		}
	}
	return nil
}

// SendModChat is the narrow server-side bridge used by a trusted overlay.
func (s *Server) SendModChat(userID int64, message string) error {
	message = strings.TrimSpace(message)
	if userID <= 0 || message == "" || len(message) > 1024 {
		return fmt.Errorf("invalid chat request")
	}
	for _, sess := range s.sessionsForUID(userID) {
		sess.pushSystemChat(message)
	}
	return nil
}
