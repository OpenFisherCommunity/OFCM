package ofcmgateway

import (
	"context"
	"net/http"
	"net/http/httptest"
	"path/filepath"
	"strings"
	"testing"
	"time"

	"rf4server/internal/config"
	"rf4server/internal/logging"
	"rf4server/internal/ofcmcontent"
	"rf4server/internal/ofcmschema"
	"rf4server/internal/store"
)

func TestBindingRenewalKeepsCatalogVisibleAndExpiredStaysHidden(t *testing.T) {
	ctx := context.Background()
	must := func(err error) {
		t.Helper()
		if err != nil {
			t.Fatal(err)
		}
	}
	db, err := store.Open(filepath.Join(t.TempDir(), "renew.db"))
	must(err)
	defer db.Close()
	must(db.Migrate())
	must(ofcmschema.Apply(ctx, db.SQL))
	const uid int64 = 77
	_, err = db.EnsureProfile(ctx, uid)
	must(err)
	p := NewPersistence(db)

	const hash = "renew-hash"
	defs := []store.OfcmItemDef{{ItemID: "set.rod", ContentHash: hash, Category: 3, AttrsJSON: "{}", ConfigType: "rod"}}
	must(db.SaveOfcmContentPack(ctx, store.OfcmContentPack{
		ContentHash: hash, APIVersion: ofcmcontent.APIVersion, ClientID: "test",
		ModsJSON: "[]", CapabilitiesJSON: "[]", ManifestJSON: "{}",
	}, defs))
	row := &store.Item{
		UID: uid, GUID: "abcdef0123456789abcdef0123456789", NumericID: 16434, TypeID: 7777,
		ItemID: "set.rod", Container: "backpack", Qty: 1, FieldsJSON: "[]", Origin: store.OfcmItemOrigin(hash),
	}
	must(db.InsertItem(ctx, row))

	const epoch = 5
	must(p.saveLoginBinding(ctx, ofcmcontent.Binding{
		UserID: uid, APIVersion: ofcmcontent.APIVersion, ClientID: "test",
		ContentHash: hash, Accepted: true,
	}, 24*time.Hour, epoch, 1))
	must(p.bindLoginItems(ctx, uid, hash, []ofcmcontent.ItemBinding{{SystemID: row.ItemID, NumericID: row.NumericID}}, epoch))

	cctx := store.WithLoginCatalog(ctx, epoch)
	guids, err := db.ItemGUIDsByContainers(cctx, uid, []string{"backpack"})
	must(err)
	if len(guids) != 1 {
		t.Fatalf("initial OFCM item not visible: %v", guids)
	}

	// 限流设为每分钟 1 次：第一次通过限流触发续期，第二次 429 不续期。
	h, err := New(config.OFCM{Enabled: true, HandshakeTTLHours: 24, MaxRequestBytes: 4096, RPCRequestsPerMinute: 1, RPCTimeoutSeconds: 3},
		p, fakeTokenStore{userID: uid}, logging.Discard())
	must(err)
	expiresAt := func() int64 {
		var e float64
		if err := db.SQL.QueryRowContext(ctx, `SELECT expires_at FROM gw_ofcm_binding WHERE userid=?`, uid).Scan(&e); err != nil {
			t.Fatal(err)
		}
		return int64(e)
	}
	setNear := func() {
		if _, err := db.SQL.ExecContext(ctx, `UPDATE gw_ofcm_binding SET expires_at=? WHERE userid=?`, float64(time.Now().Add(time.Hour).Unix()), uid); err != nil {
			t.Fatal(err)
		}
	}
	send := func() int {
		body := `{"apiVersion":"ofcm.v1","requestId":"r1","method":"ofcm.ping"}`
		req := httptest.NewRequest(http.MethodPost, "https://localhost"+ofcmcontent.RPCPath, strings.NewReader(body))
		req.Header.Set("Authorization", "Bearer test")
		w := httptest.NewRecorder()
		h.HandleHTTP(w, req)
		return w.Code
	}

	setNear()
	before := expiresAt()
	if code := send(); code != http.StatusOK {
		t.Fatalf("first RPC status=%d", code)
	}
	if expiresAt() <= before+3600 {
		t.Fatal("near-expiry binding not renewed after valid RPC")
	}
	guids, err = db.ItemGUIDsByContainers(cctx, uid, []string{"backpack"})
	must(err)
	if len(guids) != 1 {
		t.Fatalf("OFCM item disappeared after renewal: %v", guids)
	}

	setNear()
	stamp := expiresAt()
	if code := send(); code != http.StatusTooManyRequests {
		t.Fatalf("expected 429 rate_limited, got %d", code)
	}
	if expiresAt() != stamp {
		t.Fatal("rate_limited request caused renewal SQL write")
	}

	// 已过期绑定不被复活且物品隐藏；原生物品不受影响。
	if _, err := db.SQL.ExecContext(ctx, `UPDATE gw_ofcm_binding SET expires_at=? WHERE userid=?`, float64(time.Now().Add(-time.Second).Unix()), uid); err != nil {
		t.Fatal(err)
	}
	guids, err = db.ItemGUIDsByContainers(cctx, uid, []string{"backpack"})
	must(err)
	if len(guids) != 0 {
		t.Fatalf("expired binding OFCM item still visible: %v", guids)
	}
	renewed, err := p.RenewOfcmBindingIfNeeded(ctx, uid, 24*time.Hour)
	must(err)
	if renewed {
		t.Fatal("expired binding resurrected by renewal")
	}
	native := &store.Item{UID: uid, GUID: "11111111111111111111111111111111", NumericID: 100, TypeID: 7777, Container: "backpack", Qty: 1}
	must(db.InsertItem(ctx, native))
	guids, err = db.ItemGUIDsByContainers(cctx, uid, []string{"backpack"})
	must(err)
	if len(guids) != 1 || guids[0] != native.GUID {
		t.Fatalf("native item affected by binding expiry: %v", guids)
	}
}
