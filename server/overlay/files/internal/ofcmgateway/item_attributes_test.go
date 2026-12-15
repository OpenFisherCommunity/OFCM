package ofcmgateway

import (
	"context"
	"encoding/json"
	"path/filepath"
	"testing"

	"rf4server/internal/ofcmcontent"
	"rf4server/internal/ofcmschema"
	"rf4server/internal/store"
)

// Both the template and the override can contain identifiers beyond the
// exact integer range of float64. Exercise normalization and the real DB.
func TestItemAttributePrecision(t *testing.T) {
	ctx := context.Background()
	db, err := store.Open(filepath.Join(t.TempDir(), "attrs.db"))
	if err != nil {
		t.Fatal(err)
	}
	defer db.Close()
	if err = db.Migrate(); err != nil {
		t.Fatal(err)
	}
	if err = ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	if _, err = db.SQL.Exec(`INSERT INTO item_def(numeric_id,item_id,category,kind,brand,attrs_json)
       VALUES(7,'base',28,'float','sample','{"bits":9007199254740993,"nested":{"overridden":true}}')`); err != nil {
		t.Fatal(err)
	}
	const hash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef"
	req, err := ofcmcontent.NormalizeRequest(ofcmcontent.HandshakeRequest{
		APIVersion: ofcmcontent.APIVersion, ClientID: "test", ContentHash: hash,
		Items: []ofcmcontent.ItemDefinition{{
			ID: "example.part", SystemID: "example.part", DisplayName: "Float", CategoryID: 28, Kind: "float", TemplateSystemID: "base",
			ServerAttributes: json.RawMessage(`{"nested":{"id":9223372036854775807}}`),
		}},
	})
	if err != nil {
		t.Fatal(err)
	}
	p := NewPersistence(db)
	saveAndRead := func(want string) {
		t.Helper()
		if err := p.SaveOfcmContentPack(ctx, req.ContentHash, req); err != nil {
			t.Fatal(err)
		}
		var raw string
		if err := db.SQL.QueryRow(`SELECT attrs_json FROM ofcm_item_definition WHERE content_hash=? AND item_id='example.part'`, req.ContentHash).Scan(&raw); err != nil {
			t.Fatal(err)
		}
		if raw != want {
			t.Fatalf("merged attributes: %s, want %s", raw, want)
		}
	}
	const merged = `{"bits":9007199254740993,"nested":{"id":9223372036854775807}}`
	saveAndRead(merged)
	// A repeated handshake cannot replace definitions under the same hash.
	req.Items[0].ServerAttributes = json.RawMessage(`{"bits":0}`)
	saveAndRead(merged)
	if _, err := db.SQL.Exec("UPDATE item_def SET attrs_json='null' WHERE item_id='base'"); err != nil {
		t.Fatal(err)
	}
	req.ContentHash = "1" + hash[1:]
	if err := p.SaveOfcmContentPack(ctx, req.ContentHash, req); err == nil {
		t.Fatal("accepted malformed template")
	}
}
