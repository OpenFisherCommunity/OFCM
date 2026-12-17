package ofcmmod

import (
	"encoding/json"
	"slices"
	"testing"

	"rf4server/internal/ofcmcontent"
)

func TestPackageRuntimeOwnContent(t *testing.T) {
	var m Manifest
	if err := json.Unmarshal([]byte(`{"id":"world.test","apiVersion":"0.9.0","server":{"enabled":true}}`), &m); err != nil {
		t.Fatal(err)
	}
	defs := []ofcmcontent.ContentDefinition{
		{Kind: "map", Data: json.RawMessage(`{"travel":{"mode":"independent"},"waterRuntime":{"services":{},"transport":{}}}`)},
		{Kind: "item", Properties: map[string]string{"exportItem": "true"}},
		{Kind: "fish", Properties: map[string]string{"exportFish": "true"}},
	}
	r, err := packageRuntime(&m, defs)
	if err != nil {
		t.Fatal(err)
	}
	if !slices.Equal(r.Client, []string{"map.primary@1", "placement.fish@1", "placement.item@1", "vehicle.seat@1", "water.services@1"}) || !slices.Contains(r.Server, "water.habitat@1") {
		t.Fatal(r)
	}
	m.APIVersion = "0.8.0"
	if _, err := packageRuntime(&m, defs); err == nil {
		t.Fatal("new runtime cannot target an old API")
	}
	if r, err := packageRuntime(&m, defs[2:]); err != nil || r != nil {
		t.Fatal("legacy fish contract changed", err, r)
	}
	m.APIVersion = "0.9.0"
	m.Server = nil
	if _, err := packageRuntime(&m, defs); err == nil {
		t.Fatal("missing server part")
	}
}
