package ofcmgateway

import (
	"context"
	"encoding/json"
	"path/filepath"
	"strings"
	"testing"

	"rf4server/internal/ofcmcontent"
	"rf4server/internal/ofcmschema"
	"rf4server/internal/store"
)

func TestHandshakeRollsBackOnFishIndexFailure(t *testing.T) {
	ctx := context.Background()
	db, err := store.Open(filepath.Join(t.TempDir(), "handshake.db"))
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
	s := NewPersistence(db)
	hash := strings.Repeat("a", 64)
	request := ofcmcontent.HandshakeRequest{
		APIVersion: ofcmcontent.APIVersion, ClientID: "test", ContentHash: hash,
		Items: []ofcmcontent.ItemDefinition{{SystemID: "ofcm_float", DisplayName: "old"}},
		Content: []ofcmcontent.ContentDefinition{
			{ID: "example.first", OwnerModID: "example", Kind: "fish", Data: json.RawMessage(`{"fishKey":"silver"}`)},
			{ID: "example.second", OwnerModID: "example", Kind: "fish", Data: json.RawMessage(`{"fishKey":"silver"}`)},
		},
	}
	for i := 0; i < 2; i++ {
		if err := s.SaveOfcmContentPack(ctx, hash, request); err == nil || !strings.Contains(err.Error(), "duplicate OFCM fish key") {
			t.Errorf("attempt %d: %v", i+1, err)
		}
	}
	for _, table := range []string{"ofcm_content_pack", "ofcm_item_definition", "ofcm_content_definition", "ofcm_fish_definition"} {
		var n int
		if err := db.SQL.QueryRowContext(ctx, "SELECT COUNT(*) FROM "+table+" WHERE content_hash=?", hash).Scan(&n); err != nil || n != 0 {
			t.Errorf("%s after failed handshake: %d (%v)", table, n, err)
		}
	}
	request.Content = request.Content[:1]
	request.Items[0].DisplayName = "corrected"
	if err := s.SaveOfcmContentPack(ctx, hash, request); err != nil {
		t.Fatal(err)
	}
	request.Items[0].DisplayName = "replaced"
	request.Content[0].Data = json.RawMessage(`{"fishKey":"gold"}`)
	if err := s.SaveOfcmContentPack(ctx, hash, request); err != nil {
		t.Fatal(err)
	}
	var display, key string
	err = db.SQL.QueryRowContext(ctx, `SELECT i.display_name,f.fish_key FROM ofcm_item_definition i JOIN ofcm_fish_definition f USING(content_hash) WHERE i.content_hash=?`, hash).Scan(&display, &key)
	if err != nil || display != "corrected" || key != "silver" {
		t.Fatalf("first successful write: %q %q (%v)", display, key, err)
	}
}
