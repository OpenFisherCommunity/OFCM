package ofcmmod

import (
	"os"
	"path/filepath"
	"testing"
)

func writeManifest(t *testing.T, body string) string {
	t.Helper()
	dir := t.TempDir()
	if err := os.WriteFile(filepath.Join(dir, "mod.json"), []byte(body), 0o600); err != nil {
		t.Fatal(err)
	}
	return dir
}

func TestLoadDualSidedManifest(t *testing.T) {
	dir := writeManifest(t, `{
	  "id": "community.example.lake",
	  "version": "1.2.0",
	  "apiVersion": "0.8.0",
	  "contentFiles": ["shared/items.json"],
	  "server": {
	    "enabled": true,
	    "required": true,
	    "entry": "server/Example.Server.exe",
	    "contentFiles": ["server/shops.json"],
	    "capabilities": ["content.items", "items.grant"],
	    "stateSchemaVersion": 2
	  },
	  "shared": {
	    "contractFile": "shared/contract.json",
	    "contractVersion": 3
	  }
	}`)
	manifest, err := Load(dir)
	if err != nil {
		t.Fatal(err)
	}
	if manifest.Server == nil || manifest.Server.Protocol != DefaultServerProtocol {
		t.Fatalf("server=%+v", manifest.Server)
	}
	if manifest.Server.Entry != "server/Example.Server.exe" || manifest.Server.StateSchemaVersion != 2 {
		t.Fatalf("server=%+v", manifest.Server)
	}
	if manifest.Shared == nil || manifest.Shared.ContractVersion != 3 {
		t.Fatalf("shared=%+v", manifest.Shared)
	}
}

func TestLoadRejectsEscapedServerEntry(t *testing.T) {
	dir := writeManifest(t, `{
	  "id": "community.example.escape",
	  "version": "1.0.0",
	  "server": {
	    "entry": "../outside.exe"
	  }
	}`)
	if _, err := Load(dir); err == nil {
		t.Fatal("expected escaped server entry rejection")
	}
}

func TestLoadRejectsEmptyServerPart(t *testing.T) {
	dir := writeManifest(t, `{
	  "id": "community.example.empty",
	  "version": "1.0.0",
	  "server": {
	    "enabled": true
	  }
	}`)
	if _, err := Load(dir); err == nil {
		t.Fatal("expected empty server part rejection")
	}
}

func TestLoadAcceptsConfigWireDirectory(t *testing.T) {
	dir := writeManifest(t, `{
	  "id": "community.example.wire",
	  "version": "1.0.0",
	  "server": {
	    "enabled": true,
	    "configWireDirectory": "server/config_wire"
	  }
	}`)
	if err := os.MkdirAll(filepath.Join(dir, "server", "config_wire"), 0o755); err != nil {
		t.Fatal(err)
	}
	manifest, err := Load(dir)
	if err != nil {
		t.Fatal(err)
	}
	if manifest.Server == nil || manifest.Server.ConfigWireDirectory != "server/config_wire" {
		t.Fatalf("server=%+v", manifest.Server)
	}
}

func TestLoadRejectsEscapedConfigWireDirectory(t *testing.T) {
	dir := writeManifest(t, `{
	  "id": "community.example.wire.escape",
	  "version": "1.0.0",
	  "server": {
	    "configWireDirectory": "../config_wire"
	  }
	}`)
	if _, err := Load(dir); err == nil {
		t.Fatal("expected escaped config wire directory rejection")
	}
}
