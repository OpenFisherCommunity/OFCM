package ofcmstore_test

import (
	"context"
	"fmt"
	"os"
	"path/filepath"
	"strings"
	"testing"

	"rf4server/internal/ofcmmod"
	"rf4server/internal/ofcmschema"
	"rf4server/internal/ofcmstore"
	"rf4server/internal/store"
)

func TestFailedFishUpgradeKeepsInstalledPackage(t *testing.T) {
	ctx := context.Background()
	db, err := store.Open(filepath.Join(t.TempDir(), "install.db"))
	if err != nil {
		t.Fatal(err)
	}
	defer db.Close()
	if err := db.Migrate(); err != nil {
		t.Fatal(err)
	}
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}

	root := t.TempDir()
	if err := os.WriteFile(filepath.Join(root, "mod.json"), []byte(`{"id":"example.pack","version":"1.0.0","server":{"contentFiles":["content.json"]}}`), 0o600); err != nil {
		t.Fatal(err)
	}
	manifest, err := ofcmmod.Load(root)
	if err != nil {
		t.Fatal(err)
	}
	repo := ofcmstore.New(db)
	install := func(hash string, spot int, extra string) error {
		t.Helper()
		doc := fmt.Sprintf(`{"content":[
			{"id":"example.pack.item","kind":"item","systemId":"ofcm_float","displayName":"Float","categoryId":28,"configType":"njfihkpgdkn"},
			{"id":"example.pack.map","kind":"map","mapKey":"lake","sceneName":"lake_scene","data":{"travel":{"templateLevelKey":"level_001_lake","defaultSpot":%d},"pointsOfInterest":[{"id":"dock","kind":"spawn"}]}},
			{"id":"example.pack.shop","kind":"shop","data":{"items":[]}},
			{"id":"example.pack.fish","kind":"fish","data":{"fishKey":"@silver","mapKeys":["lake"]}}%s]}`, spot, extra)
		if err := os.WriteFile(filepath.Join(root, "content.json"), []byte(doc), 0o600); err != nil {
			t.Fatal(err)
		}
		return repo.InstallPackage(ctx, ofcmmod.Package{Manifest: manifest, ServerHash: hash})
	}
	oldHash, newHash := strings.Repeat("a", 64), strings.Repeat("b", 64)
	if err := install(oldHash, 2, ""); err != nil {
		t.Fatal(err)
	}
	if err := install(newHash, 3, `,{"id":"example.pack.other","kind":"fish","fishKey":"@silver"}`); err == nil || !strings.Contains(err.Error(), "duplicate OFCM fish key") {
		t.Fatalf("upgrade: %v", err)
	}
	var installed string
	if err := db.SQL.QueryRowContext(ctx, "SELECT server_hash FROM ofcm_mod_install WHERE mod_id='example.pack'").Scan(&installed); err != nil || installed != oldHash {
		t.Errorf("installed hash after failure: %q (%v)", installed, err)
	}
	var spot int
	if err := db.SQL.QueryRowContext(ctx, "SELECT default_spot FROM ofcm_map_travel WHERE mod_id='example.pack'").Scan(&spot); err != nil || spot != 2 {
		t.Errorf("default spot after failure: %d (%v)", spot, err)
	}
	for table, want := range map[string]int{
		"ofcm_content_pack": 1, "ofcm_item_definition": 1, "ofcm_content_definition": 4,
		"ofcm_shop": 1, "ofcm_map_poi": 1, "ofcm_fish_definition": 1, "ofcm_map_fish_roster": 1,
	} {
		var old, next int
		if err := db.SQL.QueryRowContext(ctx, "SELECT COUNT(*) FILTER (WHERE content_hash=?),COUNT(*) FILTER (WHERE content_hash=?) FROM "+table, oldHash, newHash).Scan(&old, &next); err != nil {
			t.Fatal(err)
		}
		if old != want || next != 0 {
			t.Errorf("%s after failed upgrade: old=%d want %d, new=%d want 0", table, old, want, next)
		}
	}
	if err := install(newHash, 3, ""); err != nil {
		t.Fatal(err)
	}
	var count int
	if err := db.SQL.QueryRowContext(ctx, "SELECT COUNT(*) FROM ofcm_map_fish_roster WHERE content_hash=? AND map_key='lake'", newHash).Scan(&count); err != nil || count != 1 {
		t.Fatalf("corrected roster: %d (%v)", count, err)
	}
}
