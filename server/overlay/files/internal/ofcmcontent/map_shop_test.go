package ofcmcontent

import (
	"encoding/json"
	"strings"
	"testing"
)

func TestLinkedShopUsesPurchaseRowShape(t *testing.T) {
	m := ContentDefinition{ID: "example.map", OwnerModID: "example", Kind: "map", Properties: map[string]string{"mapKey": "lake", "sceneName": "lake_scene"}, Data: json.RawMessage(`{"travel":{"templateLevelKey":"level_001_lake"},"pointsOfInterest":[{"id":"pier","kind":"shop","properties":{"shopId":"example.store"}}]}`)}
	s := ContentDefinition{ID: "example.store", OwnerModID: "example", Kind: "shop"}
	for _, tc := range []struct{ data, want string }{
		{`{"items":[]}`, ""},
		{`{"items":[{"id":"first","itemId":"line","price":12,"label":{"extra":"text"}},{"systemId":"line","currency":"gold","gold":3}]}`, ""},
		{`{"items":[{"id":"day","itemId":"line"},{"id":"night","itemId":"line"},{"id":"line"}]}`, ""},
		{`{"items":[{"id":"same"},{},{},{},{"id":" SAME "}]}`, "items[4] repeats purchase key from data.items[0]"},
		{`{"items":[{"id":"net"},{"id":" ","itemId":"NET","systemId":"bait"}]}`, "items[1] repeats purchase key from data.items[0]"},
		{`{"items":[{"itemId":"Σ"},{"systemId":"ς"}]}`, "items[1] repeats purchase key from data.items[0]"},
		{`{"items":[{"id":"i"},{"id":"ı"},{},{}]}`, ""},
		{`{"Items":[]}`, "data.items"},
		{`{"items":[],"Items":[{}]}`, "data.items"},
		{`{"items":null}`, "data.items"},
		{`{"items":[{"id":"first","price":100},{},{},{},{"price":"free"}]}`, "items[4]"},
		{`{"items":[{"silver":0.5}]}`, "items[0]"},
		{`{"items":[{"id":1}]}`, "items[0]"},
		{`{"items":[null]}`, "items[0]"},
		{`{"items":[{"id":"x","price":120,"Silver":250}]}`, "items[0].silver instead of Silver"},
		{`{"items":[{},{},{},{},{"currency":"gold","GOLD":3}]}`, "items[4].gold instead of GOLD"},
		{`{"items":[{"itemId":"net","ItemID":"line"}]}`, "items[0].itemId instead of ItemID"},
		{`{"items":[{"SystemId":"net"}]}`, "items[0].systemId instead of SystemId"},
		{`{"items":[{"ID":"first"}]}`, "items[0].id instead of ID"},
		{`{"items":[{"Currency":"gold","price":3}]}`, "items[0].currency instead of Currency"},
		{`{"items":[{"Price":3}]}`, "items[0].price instead of Price"},
		{`{"items":[{"id":"x","price":120,"silver":250,"label":{"Silver":"银"},"SHOW":true}]}`, ""},
	} {
		s.Data = json.RawMessage(tc.data)
		if _, err := NormalizeContent([]ContentDefinition{s}); err != nil {
			t.Fatalf("standalone shop: %v", err)
		}
		_, err := NormalizeContent([]ContentDefinition{m, s})
		if tc.want == "" {
			if err != nil {
				t.Errorf("%s: %v", tc.data, err)
			}
		} else if err == nil || !strings.Contains(err.Error(), tc.want) || !strings.Contains(err.Error(), "example.store") || !strings.Contains(err.Error(), "pier") {
			t.Errorf("%s: expected %q with shop and POI, got %v", tc.data, tc.want, err)
		}
	}
}
