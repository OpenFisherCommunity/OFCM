package gameserver

import (
	"context"
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"

	"rf4server/internal/config"
	"rf4server/internal/logging"
	"rf4server/internal/ofcmmod"
	"rf4server/internal/ofcmschema"
	"rf4server/internal/ofcmstore"
	"rf4server/internal/store"
)

func TestLocalShopItemReferences(t *testing.T) {
	db := openItemTestDB(t)
	const uid int64 = 1000001
	ctx := store.WithItemOwner(context.Background(), uid)
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	if _, err := db.EnsureProfile(ctx, uid); err != nil {
		t.Fatal(err)
	}
	if _, err := db.SQL.ExecContext(ctx, "UPDATE profile SET silver=1000 WHERE uid=?", uid); err != nil {
		t.Fatal(err)
	}
	root := t.TempDir()
	files := map[string]string{
		"mod.json": `{"id":"example.gear","version":"1.0.0","server":{"contentFiles":["shop.json","items.json"]}}`,
		"shop.json": `{"content":[{"id":"example.gear.shop","kind":"shop","data":{"items":[
 {"id":"sale","itemId":"@float","price":50},{"systemId":"@float","price":120},{"itemId":"mono_15065","price":90}
 ]}}]}`,
		"items.json": `{"content":[{"id":"example.gear.float","kind":"item","systemId":"@float","displayName":"Float","categoryId":28,"configType":"njfihkpgdkn"}]}`,
	}
	for name, doc := range files {
		if err := os.WriteFile(filepath.Join(root, name), []byte(doc), 0600); err != nil {
			t.Fatal(err)
		}
	}
	m, err := ofcmmod.Load(root)
	if err != nil {
		t.Fatal(err)
	}
	hash := strings.Repeat("a", 64)
	if err := ofcmstore.New(db).InstallPackage(ctx, ofcmmod.Package{Manifest: m, ServerHash: hash}); err != nil {
		t.Fatal(err)
	}
	var canonical string
	if err := db.SQL.QueryRowContext(ctx, "SELECT item_id FROM ofcm_item_definition WHERE content_hash=?", hash).Scan(&canonical); err != nil {
		t.Fatal(err)
	}
	now := time.Now().Unix()
	if _, err := db.SQL.ExecContext(ctx, `INSERT INTO gw_ofcm_binding(userid,api_version,client_id,content_hash,mods_json,capabilities_json,accepted,reason,updated_at,expires_at)
 VALUES(?,'ofcm.v1','test',?,'[{"id":"example.gear","version":"1.0.0"}]','[]',1,'',?,?)`, uid, hash, now, now+3600); err != nil {
		t.Fatal(err)
	}
	if err := db.BindOfcmItemNumericIDs(ctx, uid, hash, []store.OfcmItemBinding{{SystemID: canonical, NumericID: 16434}}); err != nil {
		t.Fatal(err)
	}
	rows, err := db.ShopItems(ctx, "example.gear.shop")
	if err != nil || len(rows) != 3 {
		t.Fatalf("shelf: %+v %v", rows, err)
	}
	if rows[0].ItemID != canonical || rows[1].ItemID != canonical || rows[2].ItemID != "mono_15065" {
		t.Errorf("shelf item IDs: %q %q %q; canonical: %q", rows[0].ItemID, rows[1].ItemID, rows[2].ItemID, canonical)
	}
	srv := NewServer(config.Game{}, logging.Discard(), nil)
	srv.SetDB(db)
	for key, price := range map[string]int64{"sale": 50, "@float": 120} {
		got, err := srv.PurchaseOfcmShopItem(ctx, uid, "example.gear", "example.gear.shop", key, 1)
		if err != nil || got.ItemID != canonical || got.ChargedSilver != price || got.ItemGUID == "" {
			t.Errorf("buy %q: %+v %v", key, got, err)
		}
	}
	var balance int64
	if err := db.SQL.QueryRowContext(ctx, "SELECT silver FROM profile WHERE uid=?", uid).Scan(&balance); err != nil || balance != 830 {
		t.Errorf("balance=%d err=%v", balance, err)
	}
}
