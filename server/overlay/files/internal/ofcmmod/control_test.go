package ofcmmod

import (
	"os"
	"path/filepath"
	"testing"
)

func TestLoadDisabledModIDsMigratesLegacyControlFile(t *testing.T) {
	root := t.TempDir()
	legacyName := ".for" + "ge-disabled"
	if err := os.WriteFile(filepath.Join(root, legacyName), []byte("community.legacy\ncommunity.keep\n"), 0o644); err != nil {
		t.Fatal(err)
	}
	values, err := LoadDisabledModIDs(root)
	if err != nil {
		t.Fatal(err)
	}
	if !values["community.legacy"] || !values["community.keep"] {
		t.Fatalf("legacy control file was not loaded: %#v", values)
	}
	if err := SetModDisabled(root, "community.legacy", false); err != nil {
		t.Fatal(err)
	}
	if _, err := os.Stat(filepath.Join(root, legacyName)); !os.IsNotExist(err) {
		t.Fatalf("legacy control file still exists: %v", err)
	}
	data, err := os.ReadFile(filepath.Join(root, ControlFileName))
	if err != nil {
		t.Fatal(err)
	}
	if string(data) != "# OFCM disabled server mods; one mod id per line.\ncommunity.keep\n" {
		t.Fatalf("unexpected migrated control file: %q", data)
	}
}
