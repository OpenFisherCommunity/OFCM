package ofcmcontent

import (
	"encoding/json"
	"strings"
	"testing"
)

func TestTravelDeclaration(t *testing.T) {
	props := map[string]string{"mapKey": "local", "sceneName": "north", "serverLocationKey": "server_north"}
	if dest, err := ParseMapTravel(props, json.RawMessage(`{}`)); err != nil || dest != nil {
		t.Fatal("implicit route")
	}
	dest, err := ParseMapTravel(props, json.RawMessage(`{"travel":{"templateLevelKey":"level_001_lake","defaultSpot":5}}`))
	if err != nil || dest == nil || dest.LevelKey != "server_north" || dest.SceneName != "north" || dest.DefaultSpot != 5 {
		t.Fatalf("destination: %+v %v", dest, err)
	}
	for _, raw := range []string{`null`, `{}`, `{"templateLevelKey":"../lake"}`, `{"templateLevelKey":"server_north"}`, `{"templateLevelKey":"lake","defaultSpot":-1}`, `{"templateLevelKey":"lake","defaultSpoot":1}`} {
		if _, err := ParseMapTravel(props, json.RawMessage(`{"travel":`+raw+`}`)); err == nil {
			t.Fatalf("accepted invalid travel %s", raw)
		}
	}
}

func TestTravelSpotBindings(t *testing.T) {
	props := map[string]string{"mapKey": "lake", "sceneName": "scene"}
	for _, tc := range []struct {
		rows  string
		valid bool
	}{
		{`[{"spot":0,"poiId":"start"}]`, true},
		{`[{"spot":1,"poiId":"start"}]`, false},
		{`[{"spot":0,"poiId":"absent"}]`, false},
		{`[{"spot":0,"poiId":"start"},{"spot":0,"poiId":"start"}]`, false},
		{`[{"poiId":"start"}]`, false},
	} {
		_, err := ParseMapTravel(props, json.RawMessage(`{"travel":{"templateLevelKey":"base"},"pointsOfInterest":[{"id":"start","kind":"spawn"}],"spotSpawns":`+tc.rows+`}`))
		if (err == nil) != tc.valid {
			t.Fatalf("%s: %v", tc.rows, err)
		}
	}
}

func TestMapServiceReferencesRequireCompletePackage(t *testing.T) {
	// A handshake may omit the server-side shop referenced by the client's map.
	defs := []ContentDefinition{{
		ID: "a.map", Kind: "map", OwnerModID: "a",
		Properties: map[string]string{"mapKey": "north", "sceneName": "scene_north"},
		Data: json.RawMessage(`{"travel":{"templateLevelKey":"level_001_lake"},
			"pointsOfInterest":[{"id":"dock","kind":"shop","properties":{"shopId":"a.store"}}]}`),
	}}
	if _, err := NormalizeRequest(HandshakeRequest{
		APIVersion: APIVersion, ClientID: "client", ContentHash: testHash,
		Mods: []Mod{{ID: "a"}}, Content: defs,
	}); err != nil {
		t.Fatalf("partial handshake: %v", err)
	}
	if _, err := NormalizeContent(defs); err == nil || !strings.Contains(err.Error(), "requires same-Mod shop") {
		t.Fatalf("complete package with a missing shop: %v", err)
	}
}

func TestMapServiceReferences(t *testing.T) {
	m := ContentDefinition{ID: "a.map", OwnerModID: "a", Data: json.RawMessage(`{"pointsOfInterest":[{"id":"dock","kind":"shop","properties":{"shopId":"a.store"}}]}`)}
	shop := ContentDefinition{ID: "a.store", OwnerModID: "a", Data: json.RawMessage(`{"items":[]}`)}
	shops := map[string]ContentDefinition{shop.ID: shop}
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

func TestTravelExactFieldNames(t *testing.T) {
	props := map[string]string{"mapKey": "lake", "sceneName": "scene"}
	const good = `{"travel":{"templateLevelKey":"base","defaultSpot":7},"pointsOfInterest":[{"id":"pier","kind":"spawn"}],"spotSpawns":[{"spot":7,"poiId":"pier"}]}`
	for _, tc := range []struct{ from, to string }{
		{`"spot"`, `"Spot"`},
		{`"spot"`, `"SPOT":1,"spot"`},
		{`"poiId"`, `"poiID"`},
		{`"defaultSpot"`, `"DefaultSpot"`},
		{`"templateLevelKey"`, `"TemplateLevelKey"`},
	} {
		data := strings.Replace(good, tc.from, tc.to, 1)
		if _, err := ParseMapTravel(props, json.RawMessage(data)); err == nil {
			t.Errorf("accepted invalid field: %s", data)
		}
	}
	if _, err := ParseMapTravel(props, json.RawMessage(`{"travel":{"templateLevelKey":"base","defaultSpot":null}}`)); err == nil {
		t.Error("explicit null treated as defaultSpot 0")
	}
}

func TestTravelSpawnTargetIdentity(t *testing.T) {
	props := map[string]string{"mapKey": "lake", "sceneName": "scene"}
	for _, tc := range []struct {
		points, ref string
		valid       bool
	}{
		{`{"id":" dock ","kind":"\tspawn ","position":[0,0,0],"displayName":"Camp"}`, "DoCK", true},
		{`{"ID":"dock","kind":"spawn"}`, "dock", false},
		{`{"id":"dock","Kind":"spawn"}`, "dock", false},
		{`{"id":" dock ","kind":"spawn"}`, " dock ", false},
		{`{"id":"dock","kind":"spawn"},{"id":" DOCK ","kind":"npc"}`, "dock", false},
		{`{"id":"dock","kind":"spawn"},{"id":"trail","kind":"custom","position":[1,2]}`, "dock", true},
	} {
		raw := json.RawMessage(`{"travel":{"templateLevelKey":"base"},"pointsOfInterest":[` + tc.points + `],"spotSpawns":[{"spot":0,"poiId":"` + tc.ref + `"}]}`)
		_, err := ParseMapTravel(props, raw)
		if (err == nil) != tc.valid {
			t.Errorf("%s -> %q: want valid=%t, got %v", tc.points, tc.ref, tc.valid, err)
		}
	}
}
