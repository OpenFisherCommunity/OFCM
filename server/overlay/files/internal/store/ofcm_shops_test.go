package store

import (
	"context"
	"testing"

	"rf4server/internal/ofcmschema"
)

func TestOfcmNativeShopItemsProjectContentShelf(t *testing.T) {
	db := openIntegrityTestDB(t)
	ctx := context.Background()
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	const (
		userID      int64 = 9001
		contentHash       = "example-shops"
		storeID           = "tool_store_demo"
	)
	if err := db.SaveOfcmContentPack(ctx, OfcmContentPack{
		ContentHash: contentHash, APIVersion: "ofcm.v1", ClientID: "test",
		ModsJSON: `[{"id":"community.example","version":"0.1.0"}]`, CapabilitiesJSON: `["content.shops"]`, ManifestJSON: `{}`,
	}, nil); err != nil {
		t.Fatal(err)
	}
	if err := db.SaveOfcmContentDefinitions(ctx, contentHash, []OfcmContentDefinition{{
		ContentID: "community.example.shop.tool_store_demo", ModID: "community.example", Kind: "shop",
		DisplayName: "Example Industrial Goods", PropertiesJSON: `{"nativeStoreId":"tool_store_demo"}`,
		DataJSON: `{"items":[{"itemId":"rod_a","silver":1000,"gold":10,"stock":5},{"id":"bait_b","price":75,"currency":"silver"}]}`,
	}}); err != nil {
		t.Fatal(err)
	}
	activateTestOfcmBindingWithMods(t, db.SQL, userID, contentHash, []string{"community.example"})

	items, err := db.ShopItems(WithItemOwner(ctx, userID), storeID)
	if err != nil {
		t.Fatal(err)
	}
	if len(items) != 2 {
		t.Fatalf("items=%+v", items)
	}
	if items[0].ItemID != "rod_a" || items[0].Silver != 1000 || items[0].Gold != 10 || items[0].Stock != 5 {
		t.Fatalf("rod=%+v", items[0])
	}
	if items[1].ItemID != "bait_b" || items[1].Silver != 75 || items[1].Stock != 9999 {
		t.Fatalf("bait=%+v", items[1])
	}
	price, err := db.ShopItemGet(WithItemOwner(ctx, userID), storeID, "rod_a")
	if err != nil || price.Silver != 1000 || price.Gold != 10 {
		t.Fatalf("price=%+v err=%v", price, err)
	}
}
