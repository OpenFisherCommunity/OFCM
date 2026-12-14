package ofcmstore_test

import (
	"context"
	"os"
	"path/filepath"
	"strings"
	"testing"

	"rf4server/internal/ofcmmod"
	"rf4server/internal/ofcmschema"
	"rf4server/internal/ofcmstore"
	"rf4server/internal/store"
)

func TestInstallPackagePersistsContentPOIsAndShops(t *testing.T) {
	root := t.TempDir()
	modDir := filepath.Join(root, "community.example.server")
	if err := os.MkdirAll(filepath.Join(modDir, "server"), 0o755); err != nil {
		t.Fatal(err)
	}
	if err := os.MkdirAll(filepath.Join(modDir, "shared"), 0o755); err != nil {
		t.Fatal(err)
	}
	if err := os.WriteFile(filepath.Join(modDir, "mod.json"), []byte(`{
	  "id": "community.example.server",
	  "version": "1.0.0",
	  "server": {
	    "contentFiles": ["server/content.json"]
	  },
	  "shared": {
	    "contractFile": "shared/contract.json",
	    "files": ["shared/items.json"]
	  }
	}`), 0o600); err != nil {
		t.Fatal(err)
	}
	if err := os.WriteFile(filepath.Join(modDir, "shared", "contract.json"), []byte(`{"schema":1}`), 0o600); err != nil {
		t.Fatal(err)
	}
	if err := os.WriteFile(filepath.Join(modDir, "shared", "items.json"), []byte(`{"content":[]}`), 0o600); err != nil {
		t.Fatal(err)
	}
	if err := os.WriteFile(filepath.Join(modDir, "server", "content.json"), []byte(`{
	  "content": [
	    {
	      "id": "community.example.server.float",
	      "kind": "item",
	      "systemId": "ofcm_store_float",
	      "displayName": "OFCM Store Float",
	      "categoryId": 28,
	      "configType": "njfihkpgdkn",
	      "serverAttributes": {"hgaijieklek": 20992}
	    },
	    {
	      "id": "community.example.server.lake",
	      "kind": "map",
	      "displayName": "OFCM Store Lake",
	      "mapKey": "community_lake", "sceneName": "lake_scene",
	      "data": {"travel":{"templateLevelKey":"level_001_lake","defaultSpot":2},"pointsOfInterest": [{"id": "dock", "kind": "spawn", "position": [1,2,3]}]}
	    },
	    {
	      "id": "community.example.server.shop",
	      "kind": "shop",
	      "displayName": "OFCM Store Shop",
	      "data": {"items": []}
	    }
	  ]
	}`), 0o600); err != nil {
		t.Fatal(err)
	}
	scan, err := ofcmmod.Scan(modDir, ofcmmod.ScanOptions{})
	if err != nil {
		t.Fatal(err)
	}
	db, err := store.Open(filepath.Join(root, "store.db"))
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { _ = db.Close() })
	if err := db.Migrate(); err != nil {
		t.Fatal(err)
	}
	ctx := context.Background()
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	repo := ofcmstore.New(db)
	if err := repo.InstallPackage(ctx, scan.Packages[0]); err != nil {
		t.Fatal(err)
	}
	const userID int64 = 1000001
	if _, err := db.SQL.ExecContext(ctx, `
		INSERT INTO gw_ofcm_binding(userid,api_version,client_id,content_hash,mods_json,capabilities_json,
		                            accepted,reason,updated_at,expires_at)
		VALUES(?,?,?,?,?,?,?,?,?,?)`,
		userID, "ofcm.v1", "test", "test-hash",
		`[{"id":"community.example.server","version":"1.0.0"}]`, `[]`, 1, "", 1.0, 9999999999.0); err != nil {
		t.Fatal(err)
	}
	dest, found, err := store.OfcmMapDestination(ctx, db.SQL, userID, "community_lake")
	if err != nil || !found || dest.SceneName != "lake_scene" || dest.DefaultSpot != 2 || dest.MapID != "community.example.server.lake" {
		t.Fatalf("map route=%+v found=%v err=%v", dest, found, err)
	}
	pois, err := repo.ListMapPOIs(ctx, userID, "community.example.server.lake")
	if err != nil || len(pois) != 1 || pois[0].POIID != "dock" {
		t.Fatalf("pois=%+v err=%v", pois, err)
	}
	shops, err := repo.ListShops(ctx, userID, "community.example.server")
	if err != nil || len(shops) != 1 || shops[0].ShopID != "community.example.server.shop" {
		t.Fatalf("shops=%+v err=%v", shops, err)
	}
	var definitions int
	if err := db.SQL.QueryRowContext(ctx, `SELECT COUNT(*) FROM ofcm_content_definition WHERE mod_id=?`, "community.example.server").Scan(&definitions); err != nil {
		t.Fatal(err)
	}
	if definitions != 3 {
		t.Fatalf("definitions=%d", definitions)
	}
	var installed int
	if err := db.SQL.QueryRowContext(ctx, `SELECT COUNT(*) FROM ofcm_mod_install WHERE mod_id=?`, "community.example.server").Scan(&installed); err != nil {
		t.Fatal(err)
	}
	if installed != 1 {
		t.Fatalf("installed=%d", installed)
	}
}

func TestInstallMapFishProvider(t *testing.T) {
	root := t.TempDir()
	write := func(id, name, content string) {
		t.Helper()
		dir := filepath.Join(root, id)
		if err := os.MkdirAll(dir, 0700); err != nil {
			t.Fatal(err)
		}
		if err := os.WriteFile(filepath.Join(dir, name), []byte(content), 0600); err != nil {
			t.Fatal(err)
		}
	}
	write("example.alpha", "mod.json", `{"id":"example.alpha","version":"1.0.0","scope":"global","server":{"contentFiles":["fish.json"]}}`)
	write("example.alpha", "fish.json", `{"content":[{"id":"example.alpha.silver","kind":"fish","fishKey":"@silver","properties":{"exportFish":"true"}}]}`)
	write("example.world", "mod.json", `{"id":"example.world","version":"1.0.0","scope":"global","dependencies":["example.alpha"],"server":{"contentFiles":["map.json"]}}`)
	write("example.world", "map.json", `{"content":[{"id":"example.world.lake","kind":"map","mapKey":"lake","sceneName":"lake_scene","data":{"fishRoster":[{"fishKey":"@silver","providerModId":"example.alpha","weight":2.5}]}}]}`)
	scan, err := ofcmmod.Scan(root, ofcmmod.ScanOptions{})
	if err != nil {
		t.Fatal(err)
	}
	db, err := store.Open(filepath.Join(root, "providers.db"))
	if err != nil {
		t.Fatal(err)
	}
	defer db.Close()
	ctx := context.Background()
	if err := db.Migrate(); err != nil {
		t.Fatal(err)
	}
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	repo := ofcmstore.New(db)
	if err := repo.InstallPackage(ctx, scan.Packages[1]); err == nil || !strings.Contains(err.Error(), "not exported") {
		t.Fatalf("missing provider: %v", err)
	}
	for _, pkg := range scan.Packages {
		if err := repo.InstallPackage(ctx, pkg); err != nil {
			t.Fatal(err)
		}
	}
	rows, err := db.OfcmFishRoster(ctx, 1, "lake")
	if err != nil || len(rows) != 1 || rows[0].FishKey != "ofcm_63321a3533541def_silver" || rows[0].Catches != 2.5 {
		t.Fatalf("import: %+v %v", rows, err)
	}
}
