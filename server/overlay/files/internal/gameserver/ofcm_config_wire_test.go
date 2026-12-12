package gameserver

import (
	"crypto/sha1"
	"encoding/hex"
	"encoding/json"
	"os"
	"path/filepath"
	"strings"
	"testing"
)

func TestConfigureConfigWireFromManifest(t *testing.T) {
	t.Cleanup(func() { setConfigWireCatalog(nil) })
	mods := t.TempDir()
	modDir := filepath.Join(mods, "community.example.wire")
	wireDir := filepath.Join(modDir, "server", "config_wire")
	writeConfigWireModManifest(t, modDir, "community.example.wire", "server/config_wire")
	writeConfigWireFixture(t, wireDir, 0x11)

	t.Setenv(configWireDirectoryEnv, "")
	status, err := ConfigureConfigWire(mods)
	if err != nil {
		t.Fatal(err)
	}
	if status.Source != "mod" || status.ModID != "community.example.wire" || status.Fingerprint == "" {
		t.Fatalf("status=%+v", status)
	}
	blob, configured, err := configuredConfigBlob(1)
	if err != nil || !configured || len(blob) != 2 || blob[0] != 0x11 || blob[1] != 1 {
		t.Fatalf("blob=%x configured=%v err=%v", blob, configured, err)
	}
	versions, configured := configuredConfigVersions()
	if !configured || len(versions) != 9 || string(versions[0]) != sha1Hex([]byte{0x11, 1}) {
		t.Fatalf("versions=%q configured=%v", versions, configured)
	}
}

func TestConfigureConfigWireAllowsIdenticalDeclarations(t *testing.T) {
	t.Cleanup(func() { setConfigWireCatalog(nil) })
	mods := t.TempDir()
	for _, id := range []string{"community.wire.one", "community.wire.two"} {
		modDir := filepath.Join(mods, id)
		writeConfigWireModManifest(t, modDir, id, "server/config_wire")
		writeConfigWireFixture(t, filepath.Join(modDir, "server", "config_wire"), 0x22)
	}

	t.Setenv(configWireDirectoryEnv, "")
	status, err := ConfigureConfigWire(mods)
	if err != nil {
		t.Fatal(err)
	}
	if status.Source != "mod" || status.ModID != "community.wire.one" {
		t.Fatalf("status=%+v", status)
	}
}

func TestConfigureConfigWireRejectsConflictingDeclarations(t *testing.T) {
	t.Cleanup(func() { setConfigWireCatalog(nil) })
	mods := t.TempDir()
	first := filepath.Join(mods, "community.wire.one")
	second := filepath.Join(mods, "community.wire.two")
	writeConfigWireModManifest(t, first, "community.wire.one", "server/config_wire")
	writeConfigWireModManifest(t, second, "community.wire.two", "server/config_wire")
	writeConfigWireFixture(t, filepath.Join(first, "server", "config_wire"), 0x31)
	writeConfigWireFixture(t, filepath.Join(second, "server", "config_wire"), 0x32)

	t.Setenv(configWireDirectoryEnv, "")
	_, err := ConfigureConfigWire(mods)
	if err == nil || !strings.Contains(err.Error(), "config_wire conflict") {
		t.Fatalf("err=%v", err)
	}
}

func TestConfigureConfigWireInvalidOverrideFallsBackToEmbedded(t *testing.T) {
	t.Cleanup(func() { setConfigWireCatalog(nil) })
	t.Setenv(configWireDirectoryEnv, filepath.Join(t.TempDir(), "missing"))
	status, err := ConfigureConfigWire("")
	if err != nil {
		t.Fatal(err)
	}
	if status.Source != "embedded" || !strings.Contains(status.Warning, "using embedded config_wire") {
		t.Fatalf("status=%+v", status)
	}
	blob, err := configBlob(7)
	if err != nil || len(blob) == 0 {
		t.Fatalf("embedded blob len=%d err=%v", len(blob), err)
	}
}

func writeConfigWireModManifest(t *testing.T, dir, id, wireDir string) {
	t.Helper()
	manifest := map[string]any{
		"id": id, "version": "1.0.0", "apiVersion": "0.8.0", "gameVersion": "4.0.25034",
		"server": map[string]any{
			"enabled": true, "required": false, "runtime": "none", "protocol": "ofcm.mod.v1",
			"configWireDirectory": wireDir,
		},
	}
	data, _ := json.Marshal(manifest)
	if err := os.MkdirAll(dir, 0o755); err != nil {
		t.Fatal(err)
	}
	if err := os.WriteFile(filepath.Join(dir, "mod.json"), data, 0o600); err != nil {
		t.Fatal(err)
	}
}

func writeConfigWireFixture(t *testing.T, dir string, fill byte) {
	t.Helper()
	if err := os.MkdirAll(dir, 0o755); err != nil {
		t.Fatal(err)
	}
	index := struct {
		Versions []string `json:"versions"`
		Types    map[string]struct {
			SHA1  string `json:"sha1"`
			Bytes int64  `json:"bytes"`
		} `json:"types"`
	}{Versions: make([]string, 9), Types: make(map[string]struct {
		SHA1  string `json:"sha1"`
		Bytes int64  `json:"bytes"`
	}, 9)}
	for typ := 1; typ <= 9; typ++ {
		data := []byte{fill, byte(typ)}
		name := filepath.Join(dir, "type_"+string(rune('0'+typ))+".bin")
		if err := os.WriteFile(name, data, 0o600); err != nil {
			t.Fatal(err)
		}
		hash := sha1Hex(data)
		index.Versions[typ-1] = hash
		index.Types[string(rune('0'+typ))] = struct {
			SHA1  string `json:"sha1"`
			Bytes int64  `json:"bytes"`
		}{SHA1: hash, Bytes: int64(len(data))}
	}
	raw, _ := json.Marshal(index)
	if err := os.WriteFile(filepath.Join(dir, "index.json"), raw, 0o600); err != nil {
		t.Fatal(err)
	}
}

func sha1Hex(data []byte) string {
	sum := sha1.Sum(data)
	return hex.EncodeToString(sum[:])
}
