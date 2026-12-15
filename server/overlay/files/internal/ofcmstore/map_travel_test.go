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
