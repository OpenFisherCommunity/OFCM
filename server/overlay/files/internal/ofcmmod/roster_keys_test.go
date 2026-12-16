package ofcmmod

import (
	"encoding/json"
	"strings"
	"testing"
)

func TestMapRosterEntryKeys(t *testing.T) {
	dir := t.TempDir()
	writePackageFile(t, dir, "mod.json", `{"id":"example.bay","version":"1.0.0","server":{"contentFiles":["map.json"]}}`)
	m, err := Load(dir)
	if err != nil {
		t.Fatal(err)
	}
	load := func(row string) (PackageContent, error) {
		t.Helper()
		writePackageFile(t, dir, "map.json", `{"content":[{"id":"example.bay.map","kind":"map","mapKey":"lake","data":{"fishRoster":["perch",`+row+`]}}]}`)
		return LoadContent(m)
	}
	for _, row := range []string{`null`, `23`, `false`, `" "`, `{}`, `{"fishKey":42}`, `{"fishKey":42,"id":"fallback"}`, `{"weight":5}`, `{"fishKey":"@Bad"}`} {
		if _, err := load(row); err == nil || !strings.Contains(err.Error(), "example.bay.map") || !strings.Contains(err.Error(), "fishRoster[1]") {
			t.Errorf("row %s: %v", row, err)
		}
	}
	key, err := resolveSystemID(m.ID, "@silver")
	if err != nil {
		t.Fatal(err)
	}
	for _, field := range []string{"fishKey", "fish_key", "systemId", "id"} {
		p, err := load(`{"` + field + `":"@silver","weight":4}`)
		if err != nil {
			t.Fatal(err)
		}
		var data struct{ FishRoster []json.RawMessage }
		if err = json.Unmarshal(p.Definitions[0].Data, &data); err != nil || len(data.FishRoster) != 2 {
			t.Fatal("missing roster", err)
		}
		var fish struct {
			FishKey string
			Weight  int
		}
		if err = json.Unmarshal(data.FishRoster[1], &fish); err != nil || fish.FishKey != key || fish.Weight != 4 {
			t.Errorf("%s: %s", field, data.FishRoster[1])
		}
	}
}
