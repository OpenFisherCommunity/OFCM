package gameserver

import (
	"errors"
	"testing"
	"time"

	"rf4server/internal/ofcmschema"
	"rf4server/internal/store"
)

// Use the stock ticket wire layout with a synthetic, content-addressed water
// definition. No external map, saved world or client handshake is required.
func TestWaterTicketLedger(t *testing.T) {
	const uid int64 = 1000001
	const key = "example.harbor.pass"
	ctx := t.Context()
	check := func(err error) {
		t.Helper()
		if err != nil {
			t.Fatal(err)
		}
	}
	db := openStaticTestDB(t)
	check(ofcmschema.Apply(ctx, db.SQL))
	srv := newLocationTestServer(t, db)
	srv.ItemCatalog = store.OfcmItemCatalog{}
	sess := locationTestSession(srv, uid)
	srv.sessions[sess.ID] = sess
	exec := func(q string, args ...any) {
		t.Helper()
		_, err := db.SQL.ExecContext(ctx, q, args...)
		check(err)
	}
	exec(`INSERT INTO ofcm_content_pack(content_hash,api_version,created_at,updated_at) VALUES('harbor','ofcm.v1',0,0)`)
	exec(`INSERT INTO ofcm_item_definition(content_hash,item_id,category,attrs_json,config_json,created_at,updated_at)
        VALUES('harbor',?,39,'{"dhaenhabecc":"level_harbor","gloegohmand":1440}','{"fields":{"dhaenhabecc":"level_harbor"}}',0,0)`, key)
	create := func() *store.Item {
		t.Helper()
		ticket, err := srv.CreateItem(ctx, uid, "ticket_boat_komar_24", "backpack", 1)
		check(err)
		exec("UPDATE item SET numeric_id=987654321,item_id=? WHERE guid=?", key, ticket.GUID)
		exec("INSERT INTO ofcm_item_origin(guid,content_hash,item_id,created_at) VALUES(?,'harbor',?,0)", ticket.GUID, key)
		ticket.ItemID = key
		return ticket
	}
	plan := &waterServices{level: "level_harbor", office: "example.harbor.office", TicketItemIDs: map[string]string{"skiff": key}}
	v := ofcmVisit{Key: "level_harbor", Water: &islandWater{Services: plan}}
	sell := func(item *store.Item, commit bool) {
		t.Helper()
		tx, err := db.SQL.BeginTx(ctx, nil)
		check(err)
		defer tx.Rollback()
		check(plan.recordWaterTicket(ctx, tx, uid, plan.ticketShop(), item))
		if commit {
			check(tx.Commit())
		}
	}
	expiry := func(ticket *store.Item) int64 {
		t.Helper()
		var end int64
		check(db.SQL.QueryRowContext(ctx, "SELECT expires_at FROM ofcm_water_ticket WHERE guid=?", ticket.GUID).Scan(&end))
		return end
	}
	reject := func(kind string, activate bool) {
		t.Helper()
		if _, err := sess.useWaterTicket(v, kind, activate); !errors.Is(err, errNoWaterTicket) {
			t.Fatalf("%s activate=%v: %v", kind, activate, err)
		}
	}
	first := create()
	reject("skiff", true)
	sell(first, false)
	reject("skiff", true)
	invalidSale := func() {
		t.Helper()
		tx, err := db.SQL.BeginTx(ctx, nil)
		check(err)
		defer tx.Rollback()
		if plan.recordWaterTicket(ctx, tx, uid, plan.ticketShop(), first) == nil {
			t.Fatal("invalid ticket sold")
		}
	}
	for _, value := range []string{"null", "0", "10081", "1.5", `"60"`} {
		exec(`UPDATE ofcm_item_definition SET attrs_json=json_set(attrs_json,'$.gloegohmand',json(?)) WHERE item_id=?`, value, key)
		invalidSale()
	}
	exec(`UPDATE ofcm_item_definition SET attrs_json=json_set(attrs_json,'$.gloegohmand',1440),category=26 WHERE item_id=?`, key)
	invalidSale()
	exec(`UPDATE ofcm_item_definition SET category=39,config_json='{}' WHERE item_id=?`, key)
	invalidSale()
	exec(`UPDATE ofcm_item_definition SET config_json='{"fields":{"dhaenhabecc":"level_harbor"}}' WHERE item_id=?`, key)
	plan.level = "level_other"
	invalidSale()
	plan.level = v.Key
	sell(first, true)
	v.Key = "level_other"
	reject("skiff", true)
	v.Key = plan.level
	plan.office = "another.office"
	reject("skiff", true)
	plan.office = "example.harbor.office"
	exec(`UPDATE ofcm_item_definition SET attrs_json=json_set(attrs_json,'$.dhaenhabecc','level_other') WHERE item_id=?`, key)
	reject("skiff", true)
	invalidSale()
	exec(`UPDATE ofcm_item_definition SET attrs_json=json_set(attrs_json,'$.dhaenhabecc','level_harbor') WHERE item_id=?`, key)
	// Moving the counter preserves an existing office's paid receipt.
	plan.station = "example.harbor.piers"
	second := create()
	sell(second, true)
	reject("atv", true)
	reject("skiff", false)
	if expiry(first) != 0 || expiry(second) != 0 {
		t.Fatal("sale started a rental")
	}
	exec(`CREATE TRIGGER block_activation BEFORE UPDATE OF fields_json ON item BEGIN SELECT RAISE(ABORT,'test failure'); END`)
	if _, err := sess.useWaterTicket(v, "skiff", true); err == nil {
		t.Fatal("missing native ticket write")
	}
	exec("DROP TRIGGER block_activation")
	if expiry(first) != 0 {
		t.Fatal("failed boarding committed a receipt")
	}
	end, err := sess.useWaterTicket(v, "skiff", true)
	check(err)
	if remaining := time.Until(end); remaining < 58*time.Minute || remaining > time.Hour || expiry(first) != end.Unix() || expiry(second) != 0 {
		t.Fatal("incorrect first boarding", remaining)
	}
	v.Key = "level_other"
	reject("skiff", false)
	v.Key = plan.level
	sess = locationTestSession(srv, uid)
	for _, activate := range []bool{false, true} {
		again, err := sess.useWaterTicket(v, "skiff", activate)
		check(err)
		if !again.Equal(end) || expiry(second) != 0 {
			t.Fatal("reconnect or renewal charged a second ticket")
		}
	}
	// Both initial admission and heartbeat must be clipped to the paid
	// expiry. An expired heartbeat cannot start the reserve ticket.
	v.Water.Transport = &waterTransport{Version: 1, Vehicles: []waterVehicle{{Node: "boat", Kind: "skiff"}}}
	limit := time.Now().Unix() + 10
	exec("UPDATE ofcm_water_ticket SET expires_at=? WHERE guid=?", limit, first.GUID)
	for _, action := range []string{"drive", "renew"} {
		_, err := sess.changeDrive(v, VisitResult{Active: true}, action, "boat")
		check(err)
		v = sess.ofcmVisit()
		if v.drive.until.Unix() != limit {
			t.Fatal(action, "outlived paid ticket")
		}
	}
	exec("UPDATE ofcm_water_ticket SET expires_at=1 WHERE guid=?", first.GUID)
	if _, err := sess.changeDrive(v, VisitResult{Active: true}, "renew", "boat"); !errors.Is(err, errNoWaterTicket) {
		t.Fatal("renewal accepted expired ticket", err)
	}
	reject("skiff", false)
	if expiry(second) != 0 {
		t.Fatal("heartbeat consumed reserve ticket")
	}
	_, err = sess.useWaterTicket(v, "skiff", true)
	check(err)
	if expiry(second) == 0 {
		t.Fatal("new boarding did not use the reserve ticket")
	}
	exec("DELETE FROM item WHERE guid=?", first.GUID)
	exec("UPDATE item SET uid=uid+1 WHERE guid=?", second.GUID)
	var left int
	check(db.SQL.QueryRowContext(ctx, "SELECT COUNT(*) FROM ofcm_water_ticket WHERE userid=?", uid).Scan(&left))
	if left != 0 {
		t.Fatal("orphaned receipts", left)
	}
}
