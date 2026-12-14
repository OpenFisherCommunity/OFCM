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
