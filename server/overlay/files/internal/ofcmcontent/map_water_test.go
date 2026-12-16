package ofcmcontent

import (
	"encoding/json"
	"strings"
	"testing"
)

func TestMapWaterPreflight(t *testing.T) {
	const valid = `{"x":0,"z":-1,"sx":2,"sz":4}`
	d := ContentDefinition{ID: "a.lake", Kind: "map", OwnerModID: "a", Properties: map[string]string{"mapKey": "lake", "sceneName": "scene"}}
	for _, tc := range []struct{ data, problem string }{
		{`{}`, ""},
		{`{"waterRects":[]}`, ""},
		{`{"waterRects":[` + valid + `]}`, ""},
		{`{"server_location_key":"north","waterBounds":{"NORTH":[` + valid + `]}}`, ""},
		{`{"waterRects":[` + valid + `,{"x":10,"sx":6,"sz":4}]}`, "waterRects[1]"},
		{`{"waterRects":[{"x":"10","z":2,"sx":6,"sz":4}]}`, "waterRects[0]"},
		{`{"waterBounds":[{"x":0,"z":0,"sx":0,"sz":4}]}`, "waterBounds[0]"},
		{`{"waterRects":[{"x":0,"z":-2,"sx":2,"sz":-1}]}`, "waterRects[0]"},
		{`{"waterRects":[` + valid + `],"waterBounds":null}`, "waterBounds"},
		{`{"waterRects":{"lake":[],"LAKE":[]}}`, "waterRects"},
		{`{"serverLocationKey":"north","waterBounds":{"lake":[]}}`, "waterBounds"},
	} {
		d.Data = json.RawMessage(tc.data)
		_, err := NormalizeContent([]ContentDefinition{d})
		if tc.problem == "" {
			if err != nil {
				t.Errorf("%s: %v", tc.data, err)
			}
			continue
		}
		if err == nil || !strings.Contains(err.Error(), tc.problem) || !strings.Contains(err.Error(), d.ID) {
			t.Errorf("%s: wanted %q, got %v", tc.data, tc.problem, err)
		}
	}
}

func TestMapWaterUsesAvailableLocation(t *testing.T) {
	d := ContentDefinition{ID: "a.map", Kind: "map", OwnerModID: "a", Data: json.RawMessage(`{"scene_name":"coast","waterRects":{"COAST":[]}}`)}
	if _, err := NormalizeContent([]ContentDefinition{d}); err != nil {
		t.Fatal(err)
	}
	d.Properties = map[string]string{"server_location_key": "port"}
	if _, err := NormalizeContent([]ContentDefinition{d}); err == nil {
		t.Fatal("group matched scene instead of server location")
	}
	// A client handshake may omit the server's selected group.
	if _, err := NormalizeRequest(HandshakeRequest{APIVersion: APIVersion, ClientID: "client", ContentHash: testHash, Mods: []Mod{{ID: "a"}}, Content: []ContentDefinition{d}}); err != nil {
		t.Fatalf("partial handshake: %v", err)
	}
}
