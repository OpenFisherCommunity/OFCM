package store

import (
	"context"
	"database/sql"
	"encoding/json"
	"fmt"
	"math"
	"strings"
	"time"

	"rf4server/internal/ofcmcontent"
)

type ofcmNativeShopItem struct {
	ID       string `json:"id"`
	ItemID   string `json:"itemId"`
	SystemID string `json:"systemId"`
	Currency string `json:"currency"`
	Price    int64  `json:"price"`
	Silver   int64  `json:"silver"`
	Gold     int64  `json:"gold"`
	Stock    *int64 `json:"stock"`
}

// ofcmNativeShopItems projects a player-bound OFCM kind=shop definition into
// the native store shelf used by the 22/1 list and 22/2/3 purchase paths.
// Returning found=true means the OFCM shop owns the native shelf even when it
// is intentionally empty; unknown/unbound shops continue to use core data.
func (d *DB) ofcmNativeShopItems(ctx context.Context, storeID string) ([]*ShopPrice, bool, error) {
	owner := ItemOwnerFromContext(ctx)
	if d == nil || d.SQL == nil || owner <= 0 || strings.TrimSpace(storeID) == "" {
		return nil, false, nil
	}
	shop, found, err := d.ResolveOfcmShop(ctx, owner, storeID)
	if err == nil && !found {
		items, exists, err := d.appendCommunityGoods(ctx, owner, storeID)
		if err != nil {
			return nil, false, err
		}
		stock, ok := StockCounter(storeID)
		if !ok {
			return items, exists, nil
		}
		placed, err := PlacedOffers(ctx, d.SQL, owner, stock)
		if err != nil || len(placed) == 0 {
			return items, exists, err
		}
		if !exists {
			shelf, err := d.effectiveShopShelf(ctx, storeID)
			if err != nil {
				return nil, false, err
			}
			items = append([]*ShopPrice(nil), shelf.Effective...)
		}
		return addPlacements(items, placed), true, nil
	}
	if err != nil {
		return nil, found, err
	}
	var payload struct {
		Items []ofcmNativeShopItem `json:"items"`
	}
	if err := json.Unmarshal([]byte(shop.DataJSON), &payload); err != nil {
		return nil, true, err
	}
	items := make([]*ShopPrice, 0, len(payload.Items))
	for _, item := range payload.Items {
		itemID := strings.TrimSpace(item.ItemID)
		if itemID == "" {
			itemID = strings.TrimSpace(item.SystemID)
		}
		if itemID == "" {
			itemID = strings.TrimSpace(item.ID)
		}
		if itemID == "" {
			continue
		}
		if strings.HasPrefix(itemID, "@") {
			expanded, err := ofcmcontent.ResolveSystemID(shop.ModID, itemID)
			if err != nil {
				continue
			}
			itemID = expanded
		}
		price := &ShopPrice{ItemID: itemID, Silver: item.Silver, Gold: item.Gold}
		currency := strings.ToLower(strings.TrimSpace(item.Currency))
		switch currency {
		case "", "mixed":
			if price.Silver == 0 && price.Gold == 0 {
				price.Silver = item.Price
			}
		case "silver":
			price.Gold = 0
			if price.Silver == 0 {
				price.Silver = item.Price
			}
		case "gold":
			price.Silver = 0
			if price.Gold == 0 {
				price.Gold = item.Price
			}
		default:
			continue
		}
		if price.Silver < 0 || price.Gold < 0 || price.Silver == 0 && price.Gold == 0 {
			continue
		}
		if item.Stock == nil {
			price.Stock = 9999
		} else if *item.Stock > 0 {
			price.Stock = *item.Stock
		}
		items = append(items, price)
	}
	links, err := PlacedOffers(ctx, d.SQL, owner, shop)
	if err != nil {
		return nil, true, err
	}
	return addPlacements(items, links), true, nil
}

func addPlacements(items []*ShopPrice, links []Placement) []*ShopPrice {
	if len(links) == 0 {
		return items
	}
	seen := make(map[string]bool, len(items))
	for _, v := range items {
		seen[v.ItemID] = true
	}
	for _, p := range links {
		if !seen[p.Key] {
			items = append(items, &ShopPrice{ItemID: p.Key, Silver: p.Amount, Stock: 9999, OfcmPlacement: &p})
			seen[p.Key] = true
		}
	}
	return items
}

// Read only explicitly opted-in shops from the current player's active pack.
// Exact nativeStoreId (including an intentionally empty shelf) wins in the caller.
func (d *DB) appendCommunityGoods(ctx context.Context, owner int64, storeID string) ([]*ShopPrice, bool, error) {
	cat, err := embeddedShopKindCatalog()
	if err != nil {
		return nil, false, err
	}
	def, known := cat.Stores[storeID]
	if !known || (def.Kind != 0 && def.Kind != 1 && def.Kind != 6) {
		return nil, false, nil
	}
	rows, err := d.SQL.QueryContext(ctx, `
        SELECT b.content_hash, s.mod_id, c.properties_json, s.data_json
          FROM gw_ofcm_binding b
          JOIN ofcm_shop s ON s.content_hash=b.content_hash
          JOIN ofcm_content_definition c ON c.content_hash=s.content_hash
               AND c.content_id=s.shop_id AND c.mod_id=s.mod_id AND lower(c.kind)='shop'
          LEFT JOIN ofcm_mod_install m ON m.mod_id=s.mod_id
         WHERE b.userid=? AND b.accepted=1 AND b.expires_at>=? AND COALESCE(m.enabled,1)=1
           AND json_extract(c.properties_json,'$.nativeAppend') = 'selected'
           AND COALESCE(json_extract(c.properties_json,'$.waterMapId'),'')=''
           AND COALESCE(json_extract(c.properties_json,'$.nativeStoreId'),'')=''
           AND EXISTS (SELECT 1 FROM json_each(b.mods_json) mo WHERE mo.type='object'
               AND json_extract(mo.value,'$.id')=s.mod_id)
         ORDER BY s.mod_id,s.shop_id`, owner, float64(time.Now().Unix()))
	if err != nil {
		if isMissingOfcmTable(err) || strings.Contains(err.Error(), "no such table: gw_ofcm_binding") {
			return nil, false, nil
		}
		return nil, false, err
	}
	defer rows.Close()
	var hash string
	var offers []communityOffer
	for rows.Next() {
		var modID, props, raw string
		if err := rows.Scan(&hash, &modID, &props, &raw); err != nil {
			return nil, false, err
		}
		if !matchesCommunityStore(props, storeID, def) {
			continue
		}
		offers = appendShopOffers(offers, modID, raw)
	}
	if err := rows.Err(); err != nil || len(offers) == 0 {
		return nil, false, err
	}

	// One lookup for all eligible items. Never substitute stock definitions.
	bound, err := d.SQL.QueryContext(ctx, `
        SELECT n.item_id,i.category,MIN(c.mod_id)
          FROM ofcm_player_item_numeric n
          JOIN ofcm_item_definition i ON i.content_hash=n.content_hash AND i.item_id=n.item_id
          JOIN ofcm_content_definition c ON c.content_hash=n.content_hash AND c.kind='item'
               AND json_extract(c.properties_json,'$.systemId')=n.item_id
          JOIN gw_ofcm_binding b ON b.userid=n.userid AND b.content_hash=n.content_hash
         WHERE n.userid=? AND n.content_hash=? AND b.accepted=1 AND b.expires_at>=?
           AND NOT EXISTS (SELECT 1 FROM item_def stock WHERE stock.item_id=n.item_id)
         GROUP BY n.item_id,i.category HAVING COUNT(*)=1`, owner, hash, float64(time.Now().Unix()))
	if err != nil {
		return nil, false, err
	}
	defer bound.Close()
	available := make(map[string]string)
	for bound.Next() {
		var id, seller string
		var category int64
		if err := bound.Scan(&id, &category, &seller); err != nil {
			return nil, false, err
		}
		if acceptsCommunityCategory(def.Kind, category) {
			available[id] = seller
		}
	}
	if err := bound.Err(); err != nil || len(available) == 0 {
		return nil, false, err
	}
	shelf, err := d.effectiveShopShelf(ctx, storeID)
	if err != nil {
		return nil, false, err
	}
	out := append([]*ShopPrice(nil), shelf.Effective...)
	for _, p := range out {
		delete(available, p.ItemID)
	}
	for _, p := range offers {
		if seller, ok := available[p.ItemID]; ok && seller == p.seller {
			out = append(out, p.ShopPrice)
			delete(available, p.ItemID)
		}
	}
	return out, true, nil
}

type communityOffer struct {
	*ShopPrice
	seller string
}

func appendShopOffers(offers []communityOffer, modID, raw string) []communityOffer {
	var data struct {
		Items []json.RawMessage `json:"items"`
	}
	if json.Unmarshal([]byte(raw), &data) != nil {
		return offers
	}
	prefix := ofcmcontent.LocalSystemPrefix(modID)
	for _, entry := range data.Items {
		var sku ofcmNativeShopItem
		if json.Unmarshal(entry, &sku) != nil || sku.ID != sku.ItemID || sku.Currency != "silver" ||
			sku.Silver <= 0 || sku.Gold != 0 || (sku.Price != 0 && sku.Price != sku.Silver) {
			continue
		}
		id, err := ofcmcontent.ResolveSystemID(modID, sku.ItemID)
		if err != nil || (!strings.HasPrefix(id, modID+".") && !strings.HasPrefix(id, prefix)) {
			continue
		}
		stock := int64(9999)
		if sku.Stock != nil {
			if *sku.Stock <= 0 || *sku.Stock > math.MaxUint32 {
				continue
			}
			stock = *sku.Stock
		}
		offers = append(offers, communityOffer{&ShopPrice{ItemID: id, Silver: sku.Silver, Stock: stock}, modID})
	}
	return offers
}

// Non-tackle counters are opt-in and only accept their own simple goods.
// Bundles, rentals and entitlements have different delivery transactions.
func acceptsCommunityCategory(kind int, category int64) bool {
	switch kind {
	case 0:
		// Rods, reels, line, hooks, leaders, lures, bait, floats and leadcore.
		switch category {
		case 3, 6, 11, 12, 13, 15, 17, 27, 28, 57:
			return true
		}
		return false
	case 1:
		return category == 26
	case 6:
		return category == 41 || category == 42
	}
	return false
}

// Match exact shop and map identifiers. Adding a second shop on a map must
// not silently enroll a branded counter, holiday stall or crafting station.
func matchesCommunityStore(props, id string, def shopStoreDefinition) bool {
	var p map[string]string
	if json.Unmarshal([]byte(props), &p) != nil || p["nativeStoreId"] != "" {
		return false
	}
	matches := func(key, value string) bool {
		csv, specified := p[key]
		if !specified {
			return true
		}
		for _, part := range strings.Split(csv, ",") {
			if value != "" && strings.TrimSpace(part) == value {
				return true
			}
		}
		return false
	}
	if !matches("nativeStoreIds", id) || !matches("nativeMapKeys", def.MapKey) {
		return false
	}
	switch p["nativeAppend"] {
	case "selected":
		return (def.Kind == 0 || def.Kind == 1 || def.Kind == 6) && p["nativeStoreIds"] != ""
	default:
		return false
	}
}

// OfcmShelfQuery only identifies candidates. Prices always come from the
// same effective shelf as the native 22/1 list, including player bindings.
type OfcmShelfQuery struct {
	IncludePlacements bool     `json:"includePlacements,omitempty"`
	OwnedItemID       string   `json:"-"` // Set only by the server after checking this visit.
	StoreID           string   `json:"storeId"`
	ItemIDs           []string `json:"itemIds"`
}

func ParseOfcmShelf(value json.RawMessage) (OfcmShelfQuery, error) {
	var q OfcmShelfQuery
	if json.Unmarshal(value, &q) != nil || strings.TrimSpace(q.StoreID) == "" || strings.TrimSpace(q.StoreID) != q.StoreID || len(q.StoreID) > 256 || (len(q.ItemIDs) == 0 && !q.IncludePlacements) || len(q.ItemIDs) > 512 {
		return q, fmt.Errorf("invalid_shelf_request")
	}
	for _, id := range q.ItemIDs {
		if id == "" || len(id) > 512 {
			return q, fmt.Errorf("invalid_shelf_item")
		}
	}
	return q, nil
}

func (d *DB) OfcmShelfPrices(ctx context.Context, uid int64, q OfcmShelfQuery) (json.RawMessage, error) {
	rows, err := d.ShopItems(WithItemOwner(ctx, uid), q.StoreID)
	if err != nil {
		return nil, fmt.Errorf("shelf_lookup_failed")
	}
	wanted := make(map[string]bool, len(q.ItemIDs))
	for _, id := range q.ItemIDs {
		wanted[id] = true
	}
	prices := make(map[string]int64)
	type listing struct {
		Owner    string `json:"owner"`
		ID       string `json:"id"`
		SystemID string `json:"systemId"`
		Silver   int64  `json:"silver"`
	}
	var placed []listing
	for _, row := range rows {
		if grant := row.OfcmPlacement; q.IncludePlacements && grant != nil && row.Stock > 0 && row.Silver > 0 && row.Gold == 0 {
			placed = append(placed, listing{grant.Provider, grant.SourceID, row.ItemID, row.Silver})
		}
		if wanted[row.ItemID] && row.Stock > 0 && row.Silver > 0 && row.Gold == 0 {
			prices[row.ItemID] = row.Silver
		}
	}
	if _, ok := prices[q.OwnedItemID]; !ok {
		q.OwnedItemID = ""
	}
	return json.Marshal(struct {
		OwnedItemID string           `json:"ownedItemId,omitempty"`
		StoreID     string           `json:"storeId"`
		Prices      map[string]int64 `json:"prices"`
		Placements  []listing        `json:"placements,omitempty"`
	}{q.OwnedItemID, q.StoreID, prices, placed})
}

// Use the negotiated catalog, not the install hash: an install describes a
// single package, a player binding may describe several. Match the owner as
// well as the system ID, and rule out both stock and ambiguous definitions.
type OfcmCounterItem struct {
	Category       int
	Location       string
	ConfigLocation string
	TicketMinutes  int64
}

// Use the same projection for the negotiated catalog and the actual item's
// creation-time definition. Strings, fractions and booleans are not minutes.
const counterColumns = `i.category,
          COALESCE(json_extract(i.attrs_json,'$.dhaenhabecc'),''),
          COALESCE(json_extract(i.config_json,'$.fields.dhaenhabecc'),''),
          CASE WHEN json_type(i.attrs_json,'$.gloegohmand')='integer'
               THEN json_extract(i.attrs_json,'$.gloegohmand') ELSE 0 END`

func CounterItemByOrigin(ctx context.Context, tx *sql.Tx, guid, id string) (OfcmCounterItem, error) {
	var item OfcmCounterItem
	err := tx.QueryRowContext(ctx, "SELECT "+counterColumns+`
        FROM ofcm_item_origin o JOIN ofcm_item_definition i
          ON i.content_hash=o.content_hash AND i.item_id=o.item_id
        WHERE o.guid=? AND o.item_id=?`, guid, id).Scan(&item.Category, &item.Location, &item.ConfigLocation, &item.TicketMinutes)
	return item, err
}

func (d *DB) OfcmCounterItems(ctx context.Context, uid int64, owner string) (map[string]OfcmCounterItem, error) {
	rows, err := d.SQL.QueryContext(ctx, `
        SELECT n.item_id,`+counterColumns+`
          FROM ofcm_player_item_numeric n
          JOIN gw_ofcm_binding b ON b.userid=n.userid AND b.content_hash=n.content_hash
          JOIN ofcm_item_definition i ON i.content_hash=n.content_hash AND i.item_id=n.item_id
          JOIN ofcm_content_definition c ON c.content_hash=n.content_hash AND c.kind='item'
               AND json_extract(c.properties_json,'$.systemId')=n.item_id
         WHERE n.userid=? AND b.accepted=1 AND b.expires_at>=?
           AND NOT EXISTS (SELECT 1 FROM item_def stock WHERE stock.item_id=n.item_id)
         GROUP BY n.item_id HAVING COUNT(*)=1 AND MIN(c.mod_id)=?`, uid, float64(time.Now().Unix()), owner)
	if err != nil {
		return nil, err
	}
	defer rows.Close()
	bound := map[string]OfcmCounterItem{}
	for rows.Next() {
		var key string
		var item OfcmCounterItem
		if err := rows.Scan(&key, &item.Category, &item.Location, &item.ConfigLocation, &item.TicketMinutes); err != nil {
			return nil, err
		}
		bound[key] = item
	}
	return bound, rows.Err()
}
