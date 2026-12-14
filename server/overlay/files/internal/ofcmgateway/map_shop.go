package ofcmgateway

import (
	"context"
	"encoding/json"
	"fmt"

	"rf4server/internal/ofcmcontent"
)

// Only the POI definition selects the shop. Keep large shelves out of the event history.
func (s *RPCService) openMapShop(ctx context.Context, rpc RPCContext, poi POIDefinition, id string, page int) (json.RawMessage, error) {
	if !bindingHasCapability(rpc.Binding, "content.items") {
		return nil, fmt.Errorf("capability_required:content.items")
	}
	shop, ok := s.db.GetShop(ctx, rpc.UserID, id)
	if !ok || shop.ShopID != id {
		return nil, fmt.Errorf("shop_not_found")
	}
	if shop.ModID != poi.ModID {
		return nil, fmt.Errorf("content_mod_mismatch")
	}
	var data map[string]json.RawMessage
	var items []json.RawMessage
	if json.Unmarshal([]byte(shop.DataJSON), &data) != nil || data == nil || json.Unmarshal(data["items"], &items) != nil {
		return nil, fmt.Errorf("shop_data_invalid")
	}
	const size = 4
	pages := max(1, (len(items)+size-1)/size)
	if page < 0 || page >= pages {
		return nil, fmt.Errorf("shop_page_invalid")
	}
	first := page * size
	data["items"], _ = json.Marshal(items[first:min(first+size, len(items))])
	event, err := json.Marshal(map[string]any{
		"mapId": poi.MapID, "poiId": poi.POIID, "shopId": shop.ShopID, "displayName": shop.DisplayName,
		"page": page, "pages": pages, "data": data,
	})
	if err != nil {
		return nil, err
	}
	rpc.Publish(ofcmcontent.RPCEvent{ModID: shop.ModID, Event: "ofcm.shop.open", Payload: event})
	return json.RawMessage(`{"queued":true}`), nil
}
