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
