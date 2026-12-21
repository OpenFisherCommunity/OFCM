package gameserver

import (
	"context"
	"database/sql"
	"errors"
	"time"

	"rf4server/internal/proto"
	"rf4server/internal/store"
)

var errNoWaterTicket = errors.New("no_ticket")

func validWaterTicket(item store.OfcmCounterItem, level string) bool {
	return level != "" && item.Category == 39 && item.Location == level && item.ConfigLocation == level &&
		item.TicketMinutes >= 1 && item.TicketMinutes <= 7*24*60
}

// Both the native shop and the RPC call this inside the wallet transaction.
// Simply obtaining an item through a grant, trade or another water is not a sale.
func (p *waterServices) recordWaterTicket(ctx context.Context, tx *sql.Tx, uid int64, shop string, item *store.Item) error {
	if p == nil || len(p.TicketItemIDs) == 0 {
		return nil
	}
	kind := p.ticketKind(item.ItemID)
	if kind == "" {
		return nil
	}
	if shop != p.ticketShop() || item.UID != uid || item.TypeID != boatTicketTypeID || item.Qty != 1 || item.Container != "backpack" {
		return errors.New("invalid_water_ticket_purchase")
	}
	def, err := store.CounterItemByOrigin(ctx, tx, item.GUID, item.ItemID)
	if err != nil || !validWaterTicket(def, p.level) {
		return errors.New("invalid_water_ticket_binding")
	}
	// The selling counter can move between versions. Keep the map's stable
	// office ID on the receipt so old and new rentals use the same ledger.
	receipt, err := tx.ExecContext(ctx, "INSERT INTO ofcm_water_ticket(guid,userid,office,kind,item_id) VALUES(?,?,?,?,?)", item.GUID, uid, p.office, kind, item.ItemID)
	if err != nil {
		return err
	}
	if n, err := receipt.RowsAffected(); err != nil || n != 1 {
		return errors.New("water_ticket_receipt_missing")
	}
	return nil
}

// useWaterTicket activates the oldest unused ticket only on boarding. A
// heartbeat always reuses an existing paid rental, never the next ticket.
// Native fields are saved in the same transaction as the one-way expiry
// transition. Park, reconnect, a different pier and a restart keep that expiry.
func (s *Session) useWaterTicket(v ofcmVisit, kind string, canActivate bool) (time.Time, error) {
	ctx := s.pushCtx()
	db := s.Srv.DB
	p := v.services()
	key := p.TicketItemIDs[kind]
	if key == "" || db == nil {
		return time.Time{}, errNoWaterTicket
	}
	tx, err := beginEconomyTx(ctx, db)
	if err != nil {
		return time.Time{}, err
	}
	defer tx.Rollback()
	now := time.Now()
	var guid string
	var expires int64
	err = tx.QueryRowContext(ctx, `SELECT t.guid,t.expires_at
 FROM ofcm_water_ticket t JOIN item i ON i.guid=t.guid AND i.uid=t.userid AND i.item_id=t.item_id
 WHERE t.userid=? AND t.office=? AND t.kind=? AND t.item_id=? AND i.container='backpack' AND i.qty=1 AND i.type_id=?
 AND (t.expires_at>? OR (t.expires_at=0 AND ?))
 ORDER BY (t.expires_at>0) DESC, t.expires_at, i.rowid LIMIT 1`,
		s.Userid, p.office, kind, key, boatTicketTypeID, now.Unix(), canActivate).Scan(&guid, &expires)
	if errors.Is(err, sql.ErrNoRows) {
		return time.Time{}, errNoWaterTicket
	}
	if err != nil {
		return time.Time{}, err
	}
	ticket, err := store.CounterItemByOrigin(ctx, tx, guid, key)
	if err != nil || !validWaterTicket(ticket, v.Key) {
		return time.Time{}, errNoWaterTicket
	}
	if expires > 0 {
		return time.Unix(expires, 0), nil
	}

	row, err := db.GetItemByGUIDTx(ctx, tx, guid)
	if err != nil {
		return time.Time{}, err
	}
	def, err := store.LookupItemDefForItem(ctx, tx, row)
	if err != nil || def == nil || def.OfcmHash() == "" || def.Category != 39 || def.ItemID != key || ticketLevelOf(def) != v.Key {
		return time.Time{}, errNoWaterTicket
	}
	fields, ok := prepareTicketRent(row, def)
	if !ok {
		return time.Time{}, errors.New("water_ticket_activation_failed")
	}
	// Use the same absolute minute boundary as expireRentalTickets.
	expires = (now.Unix()/60 + (ticket.TicketMinutes+23)/24) * 60
	receipt, err := tx.ExecContext(ctx, "UPDATE ofcm_water_ticket SET expires_at=? WHERE guid=? AND userid=? AND expires_at=0", expires, guid, s.Userid)
	if err != nil {
		return time.Time{}, err
	}
	if count, err := receipt.RowsAffected(); err != nil || count != 1 {
		return time.Time{}, errNoWaterTicket
	}
	if err = db.UpdateItemFieldsTx(ctx, tx, guid, fields, row.Qty, row.Durability, row.Workmanship, row.RigGUID); err != nil {
		return time.Time{}, err
	}
	if err = tx.Commit(); err != nil {
		return time.Time{}, err
	}
	row.FieldsJSON = fields
	if tree, err := s.Srv.ItemToTree(ctx, row); err == nil {
		s.Push(4, 21, proto.Args524(proto.GuidArr([]string{guid})))
		s.Push(4, 22, proto.Args(proto.S("61"), tree))
	}
	return time.Unix(expires, 0), nil
}
