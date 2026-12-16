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
