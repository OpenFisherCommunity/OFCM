package ofcmstore

import (
	"encoding/json"
	"testing"

	"rf4server/internal/ofcmcontent"
)

func TestTravelRejectsUnknownTemplateAndBuiltinKeys(t *testing.T) {
	for _, tc := range []struct{ key, scene, template string }{
		{"private_lake", "private_scene", "missing_level"},
		{"LEVEL_001_LAKE", "private_scene", "level_002_kirzah_river"},
		{"private_lake", "loc1_01", "level_001_lake"},
	} {
		d := ofcmcontent.ContentDefinition{ID: "world.example.lake", Properties: map[string]string{"mapKey": tc.key, "sceneName": tc.scene},
			Data: json.RawMessage(`{"travel":{"templateLevelKey":"` + tc.template + `"}}`)}
		if _, err := validateMapTravel(d); err == nil {
			t.Fatalf("accepted invalid map: %+v", tc)
		}
	}
}

func TestMapServiceReferences(t *testing.T) {
	m := ofcmcontent.ContentDefinition{ID: "a.map", OwnerModID: "a", Data: json.RawMessage(`{"pointsOfInterest":[{"id":"dock","kind":"shop","properties":{"shopId":"a.store"}}]}`)}
	shop := ofcmcontent.ContentDefinition{ID: "a.store", OwnerModID: "a", Data: json.RawMessage(`{"items":[]}`)}
	shops := map[string]ofcmcontent.ContentDefinition{shop.ID: shop}
	if err := validateMapServices(m, true, shops); err != nil {
		t.Fatal(err)
	}
	if validateMapServices(m, false, shops) == nil || validateMapServices(m, true, nil) == nil {
		t.Fatal("missing travel or shop accepted")
	}
	shop.OwnerModID = "b"
	shops[shop.ID] = shop
	if validateMapServices(m, true, shops) == nil {
		t.Fatal("foreign shop accepted")
	}
	shop.OwnerModID = "a"
	shop.Data = json.RawMessage(`{}`)
	shops[shop.ID] = shop
	if validateMapServices(m, true, shops) == nil {
		t.Fatal("missing shop items accepted")
	}
	m.Data = json.RawMessage(`{"pointsOfInterest":[{"id":"dock","kind":"shop","interaction":"open"}]}`)
	if err := validateMapServices(m, false, nil); err != nil {
		t.Fatal(err)
	}
}
