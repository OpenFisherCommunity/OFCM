package ofcmcontent

import (
	"encoding/json"
	"strings"
	"testing"
)

func TestMapPOIStorageShape(t *testing.T) {
	for _, field := range []string{`"position":[0,"bad",2]`, `"rotation":false`, `"interaction":{}`, `"properties":[]`} {
		d := ContentDefinition{ID: "example.map", OwnerModID: "example", Kind: "map",
			Data: json.RawMessage(`{"pointsOfInterest":[{"id":"pier","kind":"spawn"},{"id":"stall","kind":"custom",` + field + `}]}`)}
		if _, err := NormalizeContent([]ContentDefinition{d}); err == nil || !strings.Contains(err.Error(), "example.map") || !strings.Contains(err.Error(), "pointsOfInterest[1]") {
			t.Errorf("complete package %s: %v", field, err)
		}
		if _, err := NormalizeRequest(HandshakeRequest{APIVersion: APIVersion, ClientID: "client", ContentHash: testHash, Mods: []Mod{{ID: "example"}}, Content: []ContentDefinition{d}}); err == nil || !strings.Contains(err.Error(), "pointsOfInterest[1]") {
			t.Errorf("partial handshake %s: %v", field, err)
		}
	}
}

func TestMapServiceKindWhitespace(t *testing.T) {
	d := ContentDefinition{ID: "a.map", OwnerModID: "a", Kind: "map",
		Properties: map[string]string{"mapKey": "north", "sceneName": "scene_north"},
		Data: json.RawMessage(`{"travel":{"templateLevelKey":"lake"},"pointsOfInterest":[
            {"id":"dock","kind":" shop ","properties":{"shopId":"a.store"}},
            {"id":"guide","kind":"\tnpc ","properties":{"onMap":true}},
            {"id":"sign","kind":" custom "},{"id":"other","kind":"SHOP"}]}`)}
	points, err := ParseMapPoints(d.ID, d.Data)
	if err != nil || len(points) != 4 {
		t.Fatalf("points: %+v %v", points, err)
	}
	for i, want := range []string{"shop", "npc", " custom ", "SHOP"} {
		if points[i].Kind != want {
			t.Errorf("point %d: got %q, want %q", i, points[i].Kind, want)
		}
	}
	if _, err := NormalizeContent([]ContentDefinition{d}); err == nil || !strings.Contains(err.Error(), "requires same-Mod shop") {
		t.Errorf("missing shelf: %v", err)
	}
	if _, err := NormalizeRequest(HandshakeRequest{APIVersion: APIVersion, ClientID: "client", ContentHash: testHash, Mods: []Mod{{ID: "a"}}, Content: []ContentDefinition{d}}); err != nil {
		t.Errorf("partial handshake: %v", err)
	}
	d.Data = json.RawMessage(`{"pointsOfInterest":[{"id":"guide","kind":" npc ","properties":{"onMap":true}}]}`)
	if _, err := NormalizeContent([]ContentDefinition{d}); err == nil || !strings.Contains(err.Error(), "requires data.travel") {
		t.Errorf("off-map guide: %v", err)
	}
}
