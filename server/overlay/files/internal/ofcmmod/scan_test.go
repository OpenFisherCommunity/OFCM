package ofcmmod

import (
	"os"
	"path/filepath"
	"testing"
)

func writePackage(t *testing.T, root string, id string, manifest string, files map[string]string) {
	t.Helper()
	dir := filepath.Join(root, id)
	if err := os.MkdirAll(dir, 0o755); err != nil {
		t.Fatal(err)
	}
	if err := os.WriteFile(filepath.Join(dir, "mod.json"), []byte(manifest), 0o600); err != nil {
		t.Fatal(err)
	}
	for relative, body := range files {
		writePackageFile(t, dir, relative, body)
	}
}

func TestScanValidatesDependenciesAndHashes(t *testing.T) {
	root := t.TempDir()
	writePackage(t, root, "community.example.core", `{
	  "id": "community.example.core",
	  "version": "1.0.0",
	  "apiVersion": "0.8.0",
	  "gameVersion": "4.0.25034",
	  "server": {
	    "contentFiles": ["server/core.json"],
	    "capabilities": ["content.items"]
	  },
	  "shared": {
	    "contractFile": "shared/contract.json",
	    "files": ["shared/items.json"]
	  }
	}`, map[string]string{
		"server/core.json":     `{"content":[]}`,
		"shared/contract.json": `{"schema":1}`,
		"shared/items.json":    `{"content":[]}`,
	})
	writePackage(t, root, "community.example.lake", `{
	  "id": "community.example.lake",
	  "version": "1.0.0",
	  "apiVersion": "0.8.0",
	  "gameVersion": "4.0.25034",
	  "dependencies": ["community.example.core"],
	  "server": {
	    "contentFiles": ["server/lake.json"],
	    "capabilities": ["content.maps"]
	  },
	  "shared": {
	    "contractFile": "shared/contract.json",
	    "files": ["shared/maps.json"]
	  }
	}`, map[string]string{
		"server/lake.json":     `{"content":[]}`,
		"shared/contract.json": `{"schema":1}`,
		"shared/maps.json":     `{"content":[]}`,
	})
	result, err := Scan(root, ScanOptions{
		OfcmAPIVersion:      "0.8.0",
		GameVersion:         "4.0.25034",
		SupportedProtocols:  []string{DefaultServerProtocol},
		AllowedCapabilities: []string{"content.items", "content.maps"},
	})
	if err != nil {
		t.Fatal(err)
	}
	if len(result.Packages) != 2 || result.Order[0] != "community.example.core" || result.Order[1] != "community.example.lake" {
		t.Fatalf("result=%+v", result)
	}
	if result.Packages[0].ContractHash == "" || result.Packages[0].ServerHash == "" {
		t.Fatalf("hashes missing: %+v", result.Packages[0])
	}
}

func TestScanRejectsMissingDependency(t *testing.T) {
	root := t.TempDir()
	writePackage(t, root, "community.example.lake", `{
	  "id": "community.example.lake",
	  "version": "1.0.0",
	  "dependencies": ["community.example.missing"]
	}`, nil)
	if _, err := Scan(root, ScanOptions{}); err == nil {
		t.Fatal("expected missing dependency rejection")
	}
}

func TestScanRejectsUnknownCapability(t *testing.T) {
	root := t.TempDir()
	writePackage(t, root, "community.example.bad", `{
	  "id": "community.example.bad",
	  "version": "1.0.0",
	  "server": {
	    "entry": "server/bad.exe",
	    "capabilities": ["database.write"]
	  }
	}`, map[string]string{"server/bad.exe": "x"})
	if _, err := Scan(root, ScanOptions{AllowedCapabilities: []string{"content.items"}}); err == nil {
		t.Fatal("expected unknown capability rejection")
	}
}

func TestScanAllowsServerOnlySplitPackage(t *testing.T) {
	root := t.TempDir()
	writePackage(t, root, "community.example.split", `{
	  "id": "community.example.split",
	  "version": "1.0.0",
	  "apiVersion": "0.8.0",
	  "gameVersion": "4.0.25034",
	  "client": {
	    "runtime": "declarative",
	    "contentFiles": ["client/content/items.json"],
	    "nativeEntry": "client/native/example.dll"
	  },
	  "server": {
	    "contentFiles": ["server/content.json"],
	    "capabilities": ["content.items"]
	  }
	}`, map[string]string{"server/content.json": `{"content":[]}`})

	result, err := Scan(root, ScanOptions{
		OfcmAPIVersion:      "0.8.0",
		GameVersion:         "4.0.25034",
		AllowedCapabilities: []string{"content.items"},
	})
	if err != nil {
		t.Fatal(err)
	}
	if len(result.Packages) != 1 || result.Packages[0].Manifest.ID != "community.example.split" {
		t.Fatalf("result=%+v", result)
	}
}

func TestScanMixedAPIWorld(t *testing.T) {
	root := t.TempDir()
	writePackage(t, root, "demo.fish", `{"id":"demo.fish","version":"1.0.0","apiVersion":"0.8.0"}`, nil)
	writePackage(t, root, "demo.lake", `{"id":"demo.lake","version":"1.0.0","apiVersion":"0.9.0","dependencies":["demo.fish"]}`, nil)
	scan, err := Scan(root, ScanOptions{OfcmAPIVersion: "0.8.0, 0.9.0"})
	if err != nil || len(scan.Packages) != 2 {
		t.Fatalf("expected a two-package world, got %+v: %v", scan, err)
	}
	for _, pin := range []string{"0.8.0", "0.9.0", "0.8.0,0.9.01"} {
		if _, err := Scan(root, ScanOptions{OfcmAPIVersion: pin}); err == nil {
			t.Errorf("accepted both packages with API restriction %q", pin)
		}
	}
}
