package ofcmgateway

import (
	"context"
	"os"
	"path/filepath"
	"testing"

	"rf4server/internal/ofcmcontent"
	"rf4server/internal/ofcmmod"
	"rf4server/internal/ofcmschema"
	"rf4server/internal/ofcmstore"
	"rf4server/internal/store"
)

func TestPackTemplateAttributes(t *testing.T) {
	ctx := context.Background()
	for _, mode := range []string{"install", "child-first", "parent-first"} {
		t.Run(mode, func(t *testing.T) {
			root := t.TempDir()
			must := func(err error) {
				t.Helper()
				if err != nil {
					t.Fatal(err)
				}
			}
			must(os.WriteFile(filepath.Join(root, "mod.json"), []byte(`{
				"id":"example.pack","version":"1.0.0","server":{"contentFiles":["items.json"]}}`), 0600))
			must(os.WriteFile(filepath.Join(root, "items.json"), []byte(`{"content":[
				{"id":"example.pack.child","kind":"item","categoryId":6,"systemId":"@child",
				 "templateSystemId":"@parent","serverAttributes":{"nested":{"custom":true}}},
				{"id":"example.pack.parent","kind":"item","categoryId":6,"systemId":"@parent",
				 "templateSystemId":"base","serverAttributes":{"drag":3,"nested":{"stock":true}}}
			]}`), 0600))
			scan, err := ofcmmod.Scan(root, ofcmmod.ScanOptions{})
			must(err)
			pkg := scan.Packages[0]
			content, err := ofcmmod.LoadContent(pkg.Manifest)
			must(err)
			items := content.Items
			child, parent := items[0].SystemID, items[1].SystemID
			db, err := store.Open(filepath.Join(t.TempDir(), "test.db"))
			must(err)
			defer db.Close()
			must(db.Migrate())
			must(ofcmschema.Apply(ctx, db.SQL))
			_, err = db.SQL.Exec(`INSERT INTO item_def(numeric_id,item_id,category,kind,brand,attrs_json)
				VALUES(7,'base',6,'reel','example','{"bits":9007199254740993,"drag":1}')`)
			must(err)
			if mode == "install" {
				must(ofcmstore.New(db).InstallPackage(ctx, pkg))
			} else {
				if mode == "parent-first" {
					items[0], items[1] = items[1], items[0]
				}
				req := ofcmcontent.HandshakeRequest{Items: items, APIVersion: ofcmcontent.APIVersion, ClientID: "test"}
				must(NewPersistence(db).SaveOfcmContentPack(ctx, pkg.ServerHash, req))
			}
			for id, want := range map[string]string{
				parent: `{"bits":9007199254740993,"drag":3,"nested":{"stock":true}}`,
				child:  `{"bits":9007199254740993,"drag":3,"nested":{"custom":true}}`,
			} {
				var raw string
				must(db.SQL.QueryRow("SELECT attrs_json FROM ofcm_item_definition WHERE item_id=?", id).Scan(&raw))
				if raw != want {
					t.Errorf("%s: got %s, want %s", id, raw, want)
				}
			}
		})
	}
}
