package ofcmgateway

import (
	"encoding/json"
	"testing"

	"rf4server/internal/ofcmcontent"
	"rf4server/internal/store"
)

func TestFactoryPartResolution(t *testing.T) {
	stock := map[string]*store.ItemDef{
		"electric": {ItemID: "electric", Category: 6, Brand: "stock", AttrsJSON: `{"slot":{"nhjofmmmngl":"motor","mgkfaekpnoj":81,"charge":1},"drag":42}`},
		"motor":    {ItemID: "motor", NumericID: 77, Category: 81, AttrsJSON: `{"charge":5,"strength":1123000001}`},
	}
	lookup := func(key string) (*store.ItemDef, error) { return stock[key], nil }
	entries := []ofcmcontent.ItemDefinition{
		{SystemID: "new.body", CategoryID: 6, TemplateSystemID: "electric", ServerAttributes: []byte(`{"slot":{"nhjofmmmngl":"new.motor","mgkfaekpnoj":81}}`)},
		{SystemID: "new.motor", CategoryID: 81, TemplateSystemID: "motor", ServerAttributes: []byte(`{"charge":3}`)},
	}
	out, err := expandFactoryItems(entries, nil, lookup)
	if err != nil {
		t.Fatal(err)
	}
	var data map[string]any
	if json.Unmarshal([]byte(out[0].AttrsJSON), &data) != nil || out[0].Brand != "stock" || data["drag"] != float64(42) {
		t.Fatal(out[0])
	}
	part := data["slot"].(map[string]any)
	if part["charge"] != float64(3) || part["strength"] != float64(1123000001) || part["iofbjlaadfg"] != nil || part["nhjofmmmngl"] != "new.motor" {
		t.Fatal(part)
	}
	for _, bad := range []string{`{"slot":{"nhjofmmmngl":"new.body"}}`, `{"slot":{"nhjofmmmngl":"electric"}}`, `{"slot":{"nhjofmmmngl":"missing"}}`, `{"slot":{"nhjofmmmngl":"motor","mgkfaekpnoj":8}}`} {
		entries[0].ServerAttributes = []byte(bad)
		if _, err := expandFactoryItems(entries, nil, lookup); err == nil {
			t.Fatal("invalid part", bad)
		}
	}
	entries[0].ID, entries[1].ID = "lake.reel", "lake.component"
	entries[0].ServerAttributes = []byte(`{"slot":{"nhjofmmmngl":"@motor","mgkfaekpnoj":81}}`)
	entries[1].SystemID = ofcmcontent.LocalSystemPrefix("lake") + "motor"
	defs := []ofcmcontent.ContentDefinition{
		{ID: "lake.reel", Kind: "item", OwnerModID: "lake"},
		{ID: "lake.component", Kind: "item", OwnerModID: "lake"},
	}
	out, err = expandFactoryItems(entries, defs, lookup)
	if err != nil {
		t.Fatal(err)
	}
	var local struct {
		Slot struct {
			ID string `json:"nhjofmmmngl"`
		} `json:"slot"`
	}
	if json.Unmarshal([]byte(out[0].AttrsJSON), &local) != nil || local.Slot.ID != entries[1].SystemID {
		t.Fatal("wrong installed part", out[0])
	}
	defs[1].OwnerModID = "lake.other"
	if _, err := expandFactoryItems(entries, defs, lookup); err == nil {
		t.Fatal("resolved a local reference across owners")
	}
	defs[1].OwnerModID = "lake"
	derived := ofcmcontent.ItemDefinition{ID: "lake.child", SystemID: "new.child", CategoryID: 6,
		TemplateSystemID: "new.body", ServerAttributes: []byte(`{"drag":87}`)}
	chain := append([]ofcmcontent.ItemDefinition{derived}, entries...)
	out, err = expandFactoryItems(chain, defs, lookup)
	if err != nil {
		t.Fatal(err)
	}
	if err = json.Unmarshal([]byte(out[0].AttrsJSON), &data); err != nil || data["drag"] != float64(87) ||
		data["slot"].(map[string]any)["nhjofmmmngl"] != entries[1].SystemID || out[0].Brand != "stock" {
		t.Fatal("derived item did not inherit installed part", out[0])
	}
	if json.Unmarshal([]byte(out[1].AttrsJSON), &data) != nil || data["drag"] != float64(42) {
		t.Fatal("derived item changed its parent")
	}
	chain[1].TemplateSystemID = derived.SystemID
	if _, err := expandFactoryItems(chain, defs, lookup); err == nil {
		t.Fatal("accepted circular template chain")
	}
}
