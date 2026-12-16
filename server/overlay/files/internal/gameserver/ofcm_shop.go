package gameserver

import (
	"context"
	"database/sql"
	"encoding/json"
	"fmt"
	"math"
	"strings"
	"time"

	"rf4server/internal/ofcmcontent"
	"rf4server/internal/proto"
	"rf4server/internal/store"
)

type OfcmShopPurchaseItem = ofcmcontent.ShopPurchaseItem

type OfcmShopPurchaseResult struct {
	ShopID        string `json:"shopId"`
	ItemID        string `json:"itemId"`
	Quantity      int64  `json:"quantity"`
	ChargedSilver int64  `json:"chargedSilver"`
	ChargedGold   int64  `json:"chargedGold"`
	ItemGUID      string `json:"itemGuid"`
	Merged        bool   `json:"merged"`
}

// Match the purchase key shown by the client before trying legacy item aliases.
// A later row can disambiguate earlier alias matches, even on a different page.
func resolveOfcmShopRow(items []OfcmShopPurchaseItem, key string) (*OfcmShopPurchaseItem, error) {
	var row, alias *OfcmShopPurchaseItem
	var ambiguous bool
	for i := range items {
		item := &items[i]
		itemID := strings.TrimSpace(item.ItemID)
		systemID := strings.TrimSpace(item.SystemID)
		if strings.EqualFold(item.PurchaseKey(), key) {
			if row != nil {
				return nil, fmt.Errorf("shop_item_ambiguous")
			}
			row = item
		} else if strings.EqualFold(itemID, key) || strings.EqualFold(systemID, key) {
			ambiguous = alias != nil
			alias = item
		}
	}
	if row != nil {
		return row, nil
	}
	if ambiguous {
		return nil, fmt.Errorf("shop_item_ambiguous")
	}
	if alias == nil {
		return nil, fmt.Errorf("shop_item_not_found")
	}
	return alias, nil
}

// PurchaseOfcmShopItem performs a server-authoritative OFCM shop purchase.
// Wallet mutation and item creation happen in one SQLite transaction.
func (s *Server) PurchaseOfcmShopItem(ctx context.Context, userID int64, requestedModID, shopID, requestedItemID string, quantity int64) (OfcmShopPurchaseResult, error) {
	return s.PurchaseOfcmShopItemOnce(ctx, userID, "", requestedModID, shopID, requestedItemID, quantity)
}

// PurchaseOfcmShopItemOnce replays a successful purchase for the same player
// and request ID for 24 hours. Calls without an ID remain independent.
func (s *Server) PurchaseOfcmShopItemOnce(ctx context.Context, userID int64, requestID, requestedModID, shopID, requestedItemID string, quantity int64) (OfcmShopPurchaseResult, error) {
	var result OfcmShopPurchaseResult
	if s == nil || s.DB == nil || s.DB.SQL == nil {
		return result, fmt.Errorf("store unavailable")
	}
	ctx = store.WithItemOwner(ctx, userID)
	shopID = strings.TrimSpace(shopID)
	requestedItemID = strings.TrimSpace(requestedItemID)
	if userID <= 0 || len(requestID) > 128 || shopID == "" || requestedItemID == "" || quantity <= 0 || quantity > 99 {
		return result, fmt.Errorf("invalid shop purchase")
	}

	shop, found, err := s.DB.ResolveOfcmShop(ctx, userID, shopID)
	if err != nil {
		return result, err
	}
	if !found {
		return result, fmt.Errorf("shop_not_found")
	}
	modID, dataJSON := shop.ModID, shop.DataJSON
	requestedModID = strings.TrimSpace(requestedModID)
	if requestedModID != "" && !strings.EqualFold(requestedModID, modID) {
		return result, fmt.Errorf("shop_mod_mismatch")
	}
	var document struct {
		Items []OfcmShopPurchaseItem `json:"items"`
	}
	if err := json.Unmarshal([]byte(dataJSON), &document); err != nil {
		return result, fmt.Errorf("shop_data_invalid")
	}
	item, err := resolveOfcmShopRow(document.Items, requestedItemID)
	if err != nil {
		return result, err
	}
	itemID := strings.TrimSpace(item.ItemID)
	if itemID == "" {
		itemID = strings.TrimSpace(item.SystemID)
	}
	if itemID == "" {
		itemID = strings.TrimSpace(item.ID)
	}
	if itemID == "" {
		return result, fmt.Errorf("shop_item_invalid")
	}

	currency := strings.ToLower(strings.TrimSpace(item.Currency))
	silver, gold := int64(0), int64(0)
	switch currency {
	case "", "silver":
		silver = item.Price
		if item.Silver > 0 {
			silver = item.Silver
		}
	case "gold":
		gold = item.Price
		if item.Gold > 0 {
			gold = item.Gold
		}
	default:
		return result, fmt.Errorf("shop_currency_unsupported")
	}
	if silver < 0 || gold < 0 || silver == 0 && gold == 0 {
		return result, fmt.Errorf("shop_price_invalid")
	}
	if silver > math.MaxInt64/quantity || gold > math.MaxInt64/quantity {
		return result, fmt.Errorf("shop_price_overflow")
	}
	silver *= quantity
	gold *= quantity

	def, err := s.DB.GetItemDefByItemID(ctx, itemID)
	if err != nil || def == nil {
		return result, fmt.Errorf("item_not_found: %s", itemID)
	}
	if !countableCategories[def.Category] && quantity != 1 {
		return result, fmt.Errorf("quantity_not_supported")
	}
	prepared, err := s.prepareNewItem(ctx, userID, itemID, "backpack", quantity, "")
	if err != nil {
		return result, err
	}

	tx, err := s.DB.SQL.BeginTx(ctx, nil)
	if err != nil {
		return result, err
	}
	defer tx.Rollback()
	if requestID != "" {
		// Acquire the SQLite writer before reading. A concurrent retry then
		// observes the first purchase's committed receipt.
		cutoff := time.Now().Add(-24 * time.Hour).Unix()
		if _, err := tx.ExecContext(ctx, "DELETE FROM ofcm_shop_receipt WHERE created_at < ?", cutoff); err != nil {
			return result, err
		}
		var owner, shopKey, rowKey, encoded string
		err := tx.QueryRowContext(ctx, `
			SELECT mod_id,shop_id,row_key,result_json FROM ofcm_shop_receipt
			 WHERE userid=? AND request_id=?`, userID, requestID).Scan(&owner, &shopKey, &rowKey, &encoded)
		switch err {
		case nil:
			var prior OfcmShopPurchaseResult
			if err := json.Unmarshal([]byte(encoded), &prior); err != nil {
				return result, err
			}
			if owner != modID || shopKey != shop.ShopID || rowKey != requestedItemID ||
				prior.ShopID != shopID || prior.ItemID != itemID || prior.Quantity != quantity {
				return result, fmt.Errorf("shop_request_conflict")
			}
			return prior, nil
		case sql.ErrNoRows:
			// First submission. Record the result in this same transaction.
		default:
			return result, err
		}
	}
	if err := applyWalletTx(ctx, tx, userID, -silver, -gold, "ofcm_shop_buy", itemID, "",
		fmt.Sprintf("shop=%s quantity=%d", shopID, quantity)); err != nil {
		return result, err
	}
	granted, merged, err := grantPreparedItemTx(ctx, tx, prepared, true)
	if err != nil {
		return result, err
	}
	result = OfcmShopPurchaseResult{
		ShopID: shopID, ItemID: itemID, Quantity: quantity,
		ChargedSilver: silver, ChargedGold: gold,
		ItemGUID: granted.GUID, Merged: merged,
	}
	if requestID != "" {
		encoded, err := json.Marshal(result)
		if err != nil {
			return OfcmShopPurchaseResult{}, err
		}
		if _, err := tx.ExecContext(ctx, `
			INSERT INTO ofcm_shop_receipt(userid,request_id,mod_id,shop_id,row_key,result_json,created_at)
			VALUES(?,?,?,?,?,?,?)`, userID, requestID, modID, shop.ShopID, requestedItemID, string(encoded), time.Now().Unix()); err != nil {
			return OfcmShopPurchaseResult{}, err
		}
	}
	if err := tx.Commit(); err != nil {
		return OfcmShopPurchaseResult{}, err
	}

	for _, sess := range s.sessionsForUID(userID) {
		if tree, treeErr := s.ItemToTree(ctx, granted); treeErr == nil {
			sess.Push(4, 22, proto.Args(proto.S("61"), tree))
		}
	}
	return result, nil
}
