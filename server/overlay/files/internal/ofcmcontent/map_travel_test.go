package ofcmcontent

import (
	"encoding/json"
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
