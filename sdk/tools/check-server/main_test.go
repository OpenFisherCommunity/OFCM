package main

import (
	"crypto/sha1"
	"encoding/json"
	"fmt"
	"os"
	"path/filepath"
	"strings"
	"testing"
)

func TestInspectServerPackage(t *testing.T) {
	dir := t.TempDir()
	write := func(name string, data []byte) {
		t.Helper()
		if err := os.WriteFile(filepath.Join(dir, name), data, 0600); err != nil {
			t.Fatal(err)
		}
	}
	reject := func(reason string) {
		t.Helper()
		if _, err := inspect(dir); err == nil || !strings.Contains(err.Error(), reason) {
			t.Fatalf("wanted %q, got %v", reason, err)
		}
	}
	write("mod.json", []byte(`{
        "id":"example.demo","version":"1.0.0","dependencies":["example.other"],
        "server":{"enabled":true,"contentFiles":["items.json"],"configWireDirectory":"wire"},
        "shared":{"contractFile":"contract.json"}
    }`))
	write("contract.json", []byte("{}"))
	write("items.json", []byte(`{"content":[{"id":"other.mod.item","kind":"item"}]}`))
	reject("outside mod")
	write("items.json", []byte(`{"content":[]}`))
	if err := os.Mkdir(filepath.Join(dir, "wire"), 0700); err != nil {
		t.Fatal(err)
	}
	versions := []string{}
	types := map[string]any{}
	for i := 1; i <= 9; i++ {
		data := []byte{byte(i)}
		hash := fmt.Sprintf("%x", sha1.Sum(data))
		versions = append(versions, hash)
		types[fmt.Sprint(i)] = map[string]any{"sha1": hash, "bytes": len(data)}
		write(fmt.Sprintf("wire/type_%d.bin", i), data)
	}
	saveIndex := func() {
		raw, err := json.Marshal(map[string]any{"versions": versions, "types": types})
		if err != nil {
			t.Fatal(err)
		}
		write("wire/index.json", raw)
	}
	saveIndex()
	first, err := inspect(dir)
	if err != nil {
		t.Fatal(err)
	}
	for _, key := range []string{"contractHash", "serverHash", "configWireFingerprint"} {
		if len(first[key]) != 64 {
			t.Fatal(key, first)
		}
	}
	write("contract.json", []byte(`{"version":2}`))
	second, err := inspect(dir)
	if err != nil || first["contractHash"] == second["contractHash"] || first["serverHash"] != second["serverHash"] {
		t.Fatalf("shared and server digests must be independent: %v %v %v", first, second, err)
	}
	write("wire/type_9.bin", []byte{0})
	reject("SHA1 mismatch")
	write("wire/type_9.bin", []byte{9, 9})
	reject("size mismatch")
	write("wire/type_9.bin", []byte{9})
	versions[8] = versions[0]
	saveIndex()
	reject("version[8]")
}

func TestInspectMapServicesAcrossContentFiles(t *testing.T) {
	dir := t.TempDir()
	write := func(name, data string) {
		t.Helper()
		if err := os.WriteFile(filepath.Join(dir, name), []byte(data), 0600); err != nil {
			t.Fatal(err)
		}
	}
	write("mod.json", `{"id":"example.bay","version":"1.0.0","server":{"enabled":true,"runtime":"none","contentFiles":["map.json","shops.json"]}}`)
	const travel = `"travel":{"templateLevelKey":"level_001_lake"},`
	const dock = `{"id":"dock","kind":"shop","properties":{"shopId":"example.bay.shop"}}`
	for _, tc := range []struct{ name, route, points, shelf, want string }{
		{"later shop", travel, dock, `{"items":[]}`, ""},
		{"legacy prompt", "", `{"id":"dock","kind":"shop","interaction":"open"}`, "{}", ""},
		{"scene only", "", "", "{}", ""},
		{"no route", "", dock, `{"items":[]}`, "requires data.travel"},
		{"missing shop", travel, strings.Replace(dock, "example.bay.shop", "example.bay.other", 1), `{"items":[]}`, "requires same-Mod shop"},
		{"missing shelf", travel, dock, "{}", "requires data.items"},
		{"duplicate", travel, dock + `,{"id":"Dock","kind":"npc"}`, `{"items":[]}`, "duplicate POI"},
		{"npc without route", "", `{"id":"dock","kind":"npc","properties":{"onMap":true}}`, "{}", "requires data.travel"},
	} {
		t.Run(tc.name, func(t *testing.T) {
			write("map.json", fmt.Sprintf(`{"content":[{"id":"example.bay.map","kind":"map","mapKey":"level_bay","sceneName":"scene_bay","data":{%s"pointsOfInterest":[%s]}}]}`, tc.route, tc.points))
			write("shops.json", fmt.Sprintf(`{"content":[{"id":"example.bay.shop","kind":"shop","data":%s}]}`, tc.shelf))
			_, err := inspect(dir)
			if tc.want == "" {
				if err != nil {
					t.Fatal(err)
				}
				return
			}
			if err == nil || !strings.Contains(err.Error(), tc.want) || !strings.Contains(err.Error(), "example.bay.map") {
				t.Fatalf("want map ID and %q, got %v", tc.want, err)
			}
		})
	}
}
