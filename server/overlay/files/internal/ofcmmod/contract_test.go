package ofcmmod

import (
	"os"
	"path/filepath"
	"testing"
)

func writePackageFile(t *testing.T, dir string, relative string, body string) {
	t.Helper()
	full := filepath.Join(dir, filepath.FromSlash(relative))
	if err := os.MkdirAll(filepath.Dir(full), 0o755); err != nil {
		t.Fatal(err)
	}
	if err := os.WriteFile(full, []byte(body), 0o600); err != nil {
		t.Fatal(err)
	}
}

func TestContractAndServerHashAreDeterministic(t *testing.T) {
	dir := t.TempDir()
	writePackageFile(t, dir, "mod.json", `{
	  "id": "community.example.contract",
	  "version": "1.0.0",
	  "server": {
	    "entry": "server/mod.exe",
	    "contentFiles": ["server/shop.json"]
	  },
	  "shared": {
	    "contractFile": "shared/contract.json",
	    "files": ["shared/items.json"]
	  }
	}`)
	writePackageFile(t, dir, "shared/contract.json", `{"schema":1}`)
	writePackageFile(t, dir, "shared/items.json", `{"content":[]}`)
	writePackageFile(t, dir, "server/shop.json", `{"content":[]}`)
	writePackageFile(t, dir, "server/mod.exe", "server")
	manifest, err := Load(dir)
	if err != nil {
		t.Fatal(err)
	}
	contractA, err := ContractHash(manifest)
	if err != nil {
		t.Fatal(err)
	}
	contractB, err := ContractHash(manifest)
	if err != nil {
		t.Fatal(err)
	}
	const expectedContractHash = "f1665239b5942f4407db5938416eb3ecd10a6b4716d19fc5db042799fcf85885"
	if contractA != expectedContractHash || contractA != contractB {
		t.Fatalf("contract hash=%q/%q, want %s", contractA, contractB, expectedContractHash)
	}
	serverA, err := ServerHash(manifest)
	if err != nil {
		t.Fatal(err)
	}
	serverB, err := ServerHash(manifest)
	if err != nil {
		t.Fatal(err)
	}
	if serverA == "" || serverA != serverB || len(serverA) != 64 {
		t.Fatalf("server hash=%q/%q", serverA, serverB)
	}
}

func TestContractHashChangesWithSharedContent(t *testing.T) {
	dir := t.TempDir()
	writePackageFile(t, dir, "mod.json", `{
	  "id": "community.example.contract",
	  "version": "1.0.0",
	  "shared": {
	    "contractFile": "shared/contract.json",
	    "files": ["shared/items.json"]
	  }
	}`)
	writePackageFile(t, dir, "shared/contract.json", `{"schema":1}`)
	writePackageFile(t, dir, "shared/items.json", `{"content":[]}`)
	firstManifest, err := Load(dir)
	if err != nil {
		t.Fatal(err)
	}
	first, err := ContractHash(firstManifest)
	if err != nil {
		t.Fatal(err)
	}
	writePackageFile(t, dir, "shared/items.json", `{"content":[{"id":"x"}]}`)
	secondManifest, err := Load(dir)
	if err != nil {
		t.Fatal(err)
	}
	second, err := ContractHash(secondManifest)
	if err != nil {
		t.Fatal(err)
	}
	if first == second {
		t.Fatal("contract hash must change when shared content changes")
	}
}

func TestServerHashChangesWithConfigWire(t *testing.T) {
	dir := t.TempDir()
	writePackageFile(t, dir, "mod.json", `{
	  "id": "community.example.wire",
	  "version": "1.0.0",
	  "server": {
	    "configWireDirectory": "server/config_wire"
	  }
	}`)
	writePackageFile(t, dir, "server/config_wire/index.json", `{"versions":[]}`)
	manifest, err := Load(dir)
	if err != nil {
		t.Fatal(err)
	}
	first, err := ServerHash(manifest)
	if err != nil {
		t.Fatal(err)
	}
	writePackageFile(t, dir, "server/config_wire/index.json", `{"versions":["changed"]}`)
	manifest, err = Load(dir)
	if err != nil {
		t.Fatal(err)
	}
	second, err := ServerHash(manifest)
	if err != nil {
		t.Fatal(err)
	}
	if first == second {
		t.Fatal("server hash must include configWireDirectory files")
	}
}
