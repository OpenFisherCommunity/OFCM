package store

import (
	"context"
	"encoding/json"
	"strings"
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
	if err != nil || !found {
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
	return items, true, nil
}
