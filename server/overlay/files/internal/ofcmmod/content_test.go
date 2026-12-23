package ofcmmod

import (
	"encoding/json"
	"testing"
)

func TestFrameworkContentIDs(t *testing.T) {
	dir := t.TempDir()
	writePackageFile(t, dir, "mod.json", `{"id":"example.alpha","version":"1.0.0","server":{"contentFiles":["pack.json"]}}`)
	writePackageFile(t, dir, "pack.json", `{"content":[
		{"kind":"map","localId":"lake","sceneName":"north","data":{"map_key":" @lake ","fishRoster":["@silver"]}},
		{"kind":"fish","localId":"silver","mapKeys":["@lake"]},
		{"kind":"gear","gearKind":"rod","item":{"localId":"rod","categoryId":3,"numericId":99,"serverAttributes":{"large":9007199254740993}}},
		{"kind":"item","systemId":"@float","categoryId":28,"numericId":99},
		{"kind":"marker","localId":"lake"},
		{"kind":"marker","id":"example.alpha.legacy"}
	]}`)
	manifest, err := Load(dir)
	if err != nil {
		t.Fatal(err)
	}
	pkg, err := LoadContent(manifest)
	if err != nil {
		t.Fatal(err)
	}
	want := []string{"auto.fish.silver", "auto.gear.rod", "auto.item.float", "auto.item.rod", "auto.map.lake", "auto.marker.lake", "legacy"}
	if len(pkg.Definitions) != len(want) || len(pkg.Items) != 2 {
		t.Fatalf("unexpected package: %+v", pkg)
	}
	for i, d := range pkg.Definitions {
		if d.ID != "example.alpha."+want[i] {
			t.Errorf("wrong ID: %s", d.ID)
		}
	}
	const prefix = "ofcm_63321a3533541def_"
	if pkg.Definitions[4].Properties["mapKey"] != prefix+"lake" {
		t.Fatal("map key not scoped")
	}
	var fish struct {
		FishKey string
		MapKeys []string
	}
	var lake struct{ FishRoster []string }
	if json.Unmarshal(pkg.Definitions[0].Data, &fish) != nil || json.Unmarshal(pkg.Definitions[4].Data, &lake) != nil ||
		fish.FishKey != prefix+"silver" || len(fish.MapKeys) != 1 || fish.MapKeys[0] != prefix+"lake" ||
		len(lake.FishRoster) != 1 || lake.FishRoster[0] != fish.FishKey {
		t.Fatalf("fish=%+v lake=%+v", fish, lake)
	}
	for _, item := range pkg.Items {
		if item.NumericID != 0 {
			t.Fatal("mod assigned numeric ID")
		}
		if item.ID == "example.alpha.auto.item.rod" && (item.SystemID != prefix+"rod" || string(item.ServerAttributes) != `{"large":9007199254740993}`) {
			t.Fatalf("bad gear item: %+v", item)
		}
	}
	for _, invalid := range []string{
		`{"kind":"marker"}`, `{"kind":"marker","id":"","localId":"test"}`,
		`{"kind":"marker","localId":"../other"}`,
		`{"kind":"item","localId":"rod"}`,
		`{"kind":"fish","localId":"silver","fishKey":null,"mapKeys":["a"]}`,
		`{"kind":"marker","localId":"a"},{"kind":"marker","id":"example.alpha.auto.marker.a"}`,
		`{"kind":"item","localId":"a","categoryId":3},{"kind":"item","systemId":"@a","categoryId":3}`,
	} {
		writePackageFile(t, dir, "pack.json", `{"content":[`+invalid+`]}`)
		if _, err := LoadContent(manifest); err == nil {
			t.Errorf("accepted %s", invalid)
		}
	}
}

func TestLocalItemSystemID(t *testing.T) {
	item, err := parseItem("example.alpha", rawContentEntry{ID: "example.alpha.item.float",
		SystemID: "@float", TemplateSystemID: "@base", CategoryID: 28, NumericID: 123})
	if err != nil || item.NumericID != 0 || item.SystemID != "ofcm_63321a3533541def_float" || item.TemplateSystemID != "ofcm_63321a3533541def_base" {
		t.Fatalf("item=%+v err=%v", item, err)
	}
	for _, invalid := range []string{"@", "@Float", "@a/b"} {
		if _, err := resolveSystemID("example.alpha", invalid); err == nil {
			t.Fatalf("accepted %q", invalid)
		}
	}
}

func TestLoadServerContentParsesItemsMapsAndShops(t *testing.T) {
	dir := t.TempDir()
	writePackageFile(t, dir, "mod.json", `{
	  "id": "community.example.content",
	  "version": "1.0.0",
	  "server": {
	    "contentFiles": ["server/content.json"]
	  }
	}`)
	writePackageFile(t, dir, "server/content.json", `{
	  "content": [
	    {
	      "id": "community.example.content.float",
	      "kind": "item",
	      "displayName": "OFCM Float",
	      "systemId": "ofcm_content_float",
	      "categoryId": 28,
	      "configType": "njfihkpgdkn",
	      "configFields": {"ggjgkaebbid": "120"},
	      "serverAttributes": {"hgaijieklek": 20992}
	    },
	    {
	      "id": "community.example.content.lake",
	      "kind": "map",
	      "displayName": "Lake",
	      "data": {"pointsOfInterest": [{"id": "dock", "kind": "spawn"}]}
	    },
	    {
	      "id": "community.example.content.shop",
	      "kind": "shop",
	      "displayName": "Bait Shop",
	      "data": {"items": []}
	    }
	  ]
	}`)
	manifest, err := Load(dir)
	if err != nil {
		t.Fatal(err)
	}
	parsed, err := LoadContent(manifest)
	if err != nil {
		t.Fatal(err)
	}
	if len(parsed.Items) != 1 || parsed.Items[0].SystemID != "ofcm_content_float" {
		t.Fatalf("items=%+v", parsed.Items)
	}
	if len(parsed.Definitions) != 3 {
		t.Fatalf("definitions=%+v", parsed.Definitions)
	}
	if !containsContentKind(parsed, "map") || !containsContentKind(parsed, "shop") {
		t.Fatalf("definitions=%+v", parsed.Definitions)
	}
}

func containsContentKind(content PackageContent, kind string) bool {
	for _, definition := range content.Definitions {
		if definition.Kind == kind {
			return true
		}
	}
	return false
}

func TestShopLocalReferencePrecedence(t *testing.T) {
	raw := json.RawMessage(`{"title":"@float","items":[
        {"id":"@float","price":20,"label":"keep"},
        {"id":"@float","itemId":"builtin","systemId":"@float"},
        {"itemId":"@other"},
        {"itemId":17,"id":"@float"},
        {"id":42,"systemId":"@float"},
        {"displayName":"@float"}
    ]}`)
	data, err := resolveShopItems(raw, map[string]string{"@float": "canonical_float"})
	if err != nil {
		t.Fatal(err)
	}
	var shelf struct {
		Title string
		Items []map[string]any
	}
	if err := json.Unmarshal(data, &shelf); err != nil {
		t.Fatal(err)
	}
	rows := shelf.Items
	if shelf.Title != "@float" || len(rows) != 6 ||
		rows[0]["id"] != "@float" || rows[0]["itemId"] != "canonical_float" || rows[0]["label"] != "keep" || rows[0]["price"] != float64(20) ||
		rows[1]["itemId"] != "builtin" || rows[1]["systemId"] != "@float" || rows[2]["itemId"] != "@other" ||
		rows[3]["itemId"] != float64(17) || rows[4]["id"] != float64(42) || len(rows[5]) != 1 {
		t.Fatalf("unexpected shelf: %s", data)
	}
}

func TestStandaloneFishAndScopedRoster(t *testing.T) {
	dir := t.TempDir()
	writePackageFile(t, dir, "mod.json", `{"id":"example.alpha","version":"1.0.0","server":{"contentFiles":["entries.json"]}}`)
	writePackageFile(t, dir, "entries.json", `{"content":[
        {"id":"example.alpha.fish","kind":"fish","fishKey":"@silver","mapKeys":["lake"],"minWeightG":125,"modelAssetIds":["example.alpha.family"],"data":{"weight":4}},
        {"id":"example.alpha.map","kind":"map","mapKey":"lake","sceneName":"north","sceneAssetPath":"Assets/North.unity",
         "serverLocationKey":"level_north","data":{"fishRoster":["@silver",{"fishKey":"@silver","weight":2},"legacy"]}}
    ]}`)
	manifest, err := Load(dir)
	if err != nil {
		t.Fatal(err)
	}
	pkg, err := LoadContent(manifest)
	if err != nil {
		t.Fatal(err)
	}
	if len(pkg.Definitions) != 2 {
		t.Fatalf("missing definitions")
	}
	const key = "ofcm_63321a3533541def_silver"
	for _, d := range pkg.Definitions {
		var data map[string]any
		if err := json.Unmarshal(d.Data, &data); err != nil {
			t.Fatal(err)
		}
		if d.Kind == "fish" {
			if data["fishKey"] != key || data["minWeightG"] != float64(125) || data["weight"] != float64(4) || data["modelAssetIds"].([]any)[0] != "example.alpha.family" || data["mapKeys"].([]any)[0] != "lake" {
				t.Fatalf("bad fish: %v", data)
			}
		} else {
			if d.Properties["mapKey"] != "lake" || d.Properties["sceneName"] != "north" ||
				d.Properties["sceneAssetPath"] != "Assets/North.unity" || d.Properties["serverLocationKey"] != "level_north" {
				t.Fatalf("missing typed map fields: %v", d.Properties)
			}
			roster := data["fishRoster"].([]any)
			if roster[0] != key || roster[1].(map[string]any)["fishKey"] != key || roster[2] != "legacy" {
				t.Fatalf("bad roster: %v", roster)
			}
		}
	}
}

func TestMapFishProviderNormalization(t *testing.T) {
	dir := t.TempDir()
	writePackageFile(t, dir, "mod.json", `{"id":"example.map","version":"1.0.0","dependencies":["example.alpha"],"server":{"contentFiles":["entries.json"]}}`)
	m, err := Load(dir)
	if err != nil {
		t.Fatal(err)
	}
	for _, tc := range []struct {
		row   string
		valid bool
	}{
		{`{"fishKey":"@silver","providerModId":"example.alpha","weight":0.25}`, true},
		{`{"fishKey":"@silver","providerModId":"other"}`, false},
		{`{"fishKey":"@silver","providerModId":"example.alpha","weight":0}`, false},
		{`{"fishKey":"@silver","providerModId":"example.alpha"},{"fishKey":"ofcm_63321a3533541def_silver"}`, false},
	} {
		writePackageFile(t, dir, "entries.json", `{"content":[{"id":"example.map.lake","kind":"map","data":{"fishRoster":[`+tc.row+`]}}]}`)
		pkg, err := LoadContent(m)
		if (err == nil) != tc.valid {
			t.Fatalf("%s: %v", tc.row, err)
		}
		if tc.valid && string(pkg.Definitions[0].Data) != `{"fishRoster":[{"fishKey":"ofcm_63321a3533541def_silver","providerModId":"example.alpha","weight":0.25}]}` {
			t.Fatalf("provider was not preserved: %s", pkg.Definitions[0].Data)
		}
	}
}
