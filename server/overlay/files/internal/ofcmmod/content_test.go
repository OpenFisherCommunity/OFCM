package ofcmmod

import "testing"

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
