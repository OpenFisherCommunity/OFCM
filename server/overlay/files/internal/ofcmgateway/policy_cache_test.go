package ofcmgateway

import (
	"context"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"strings"
	"sync/atomic"
	"testing"
	"time"

	"rf4server/internal/config"
	"rf4server/internal/logging"
	"rf4server/internal/ofcmcontent"
	"rf4server/internal/ofcmmod"
	"rf4server/internal/ofcmschema"
	"rf4server/internal/store"
)

func writePolicyCacheTestMod(t testing.TB, root string) {
	t.Helper()
	dir := filepath.Join(root, "journal")
	if err := os.MkdirAll(dir, 0o755); err != nil {
		t.Fatal(err)
	}
	if err := os.WriteFile(filepath.Join(dir, "mod.json"), []byte(
		`{"id":"journal","version":"1.0.0","client":{"contentFiles":["client.json"]},"server":{"runtime":"none","enabled":true,"contentFiles":["items.json"],"capabilities":["content.objects"]}}`), 0o600); err != nil {
		t.Fatal(err)
	}
	if err := os.WriteFile(filepath.Join(dir, "items.json"), []byte(`{"content":[]}`), 0o600); err != nil {
		t.Fatal(err)
	}
	if err := os.WriteFile(filepath.Join(dir, "client.json"), []byte(`{"content":[]}`), 0o600); err != nil {
		t.Fatal(err)
	}
}

func TestPolicyAndObjectsCachedAcrossRequestsAndInvalidated(t *testing.T) {
	root := t.TempDir()
	writePolicyCacheTestMod(t, root)
	cfg := config.OFCM{Enabled: true, ModsDirectory: root, MaxRequestBytes: 4096, RPCRequestsPerMinute: 10000, RPCTimeoutSeconds: 3}

	db, err := store.Open(filepath.Join(t.TempDir(), "cache.db"))
	if err != nil {
		t.Fatal(err)
	}
	defer db.Close()
	if err := db.Migrate(); err != nil {
		t.Fatal(err)
	}
	if err := ofcmschema.Apply(context.Background(), db.SQL); err != nil {
		t.Fatal(err)
	}
	p := NewPersistence(db)
	if err := p.SaveOfcmBinding(context.Background(), ofcmcontent.Binding{
		UserID: 1000001, APIVersion: ofcmcontent.APIVersion, ClientID: "test",
		ContentHash: "h", Accepted: true, Mods: []ofcmcontent.Mod{{ID: "journal", Version: "1.0.0"}},
	}, time.Hour); err != nil {
		t.Fatal(err)
	}
	h, err := New(cfg, p, fakeTokenStore{userID: 1000001}, logging.Discard())
	if err != nil {
		t.Fatal(err)
	}

	wantPolicy, err := ofcmPolicy(cfg)
	if err != nil {
		t.Fatal(err)
	}
	wantObjects := map[string]ofcmmod.Package{}
	if _, err := scanOfcmPolicy(cfg, wantObjects); err != nil {
		t.Fatal(err)
	}
	gotPolicy, gotObjects, err := h.policyAndObjects()
	if err != nil {
		t.Fatal(err)
	}
	if gotPolicy.RequiredContentHash != wantPolicy.RequiredContentHash || len(gotPolicy.RequiredMods) != len(wantPolicy.RequiredMods) {
		t.Fatalf("cached policy differs: %+v want %+v", gotPolicy, wantPolicy)
	}
	if len(gotObjects) != len(wantObjects) {
		t.Fatalf("cached objects differ: %d want %d", len(gotObjects), len(wantObjects))
	}
	for id := range wantObjects {
		if _, ok := gotObjects[id]; !ok {
			t.Fatalf("missing object package %s", id)
		}
	}

	h.invalidatePolicyCache()
	var scans atomic.Int32
	baseFn := h.scanModsFn
	h.scanModsFn = func(dir string, opt ofcmmod.ScanOptions) (*ofcmmod.ScanResult, error) {
		scans.Add(1)
		return baseFn(dir, opt)
	}
	for i := 0; i < 15; i++ {
		body := `{"apiVersion":"ofcm.v1","requestId":"r","method":"ofcm.ping"}`
		r := httptest.NewRequest(http.MethodPost, "https://localhost"+ofcmcontent.RPCPath, strings.NewReader(body))
		r.Header.Set("Authorization", "Bearer test")
		w := httptest.NewRecorder()
		if !h.HandleHTTP(w, r) || w.Code != http.StatusOK {
			t.Fatalf("RPC status=%d body=%s", w.Code, w.Body.String())
		}
		pw := httptest.NewRecorder()
		if !h.HandleHTTP(pw, httptest.NewRequest(http.MethodGet, "https://localhost"+ofcmcontent.PolicyPath, nil)) || pw.Code != http.StatusOK {
			t.Fatalf("Policy status=%d", pw.Code)
		}
	}
	if got := scans.Load(); got != 1 {
		t.Fatalf("Scan called %d times for 30 requests, want 1", got)
	}
	h.markModsChanged()
	for i := 0; i < 3; i++ {
		pw := httptest.NewRecorder()
		h.HandleHTTP(pw, httptest.NewRequest(http.MethodGet, "https://localhost"+ofcmcontent.PolicyPath, nil))
	}
	if got := scans.Load(); got != 2 {
		t.Fatalf("Scan after markModsChanged = %d, want 2", got)
	}
}

func TestScanPolicyDelegationEquivalence(t *testing.T) {
	root := t.TempDir()
	writePolicyCacheTestMod(t, root)
	cfg := config.OFCM{ModsDirectory: root}

	wantPolicy, wantObjs, err := scanOfcmServerState(cfg, ofcmmod.Scan)
	if err != nil {
		t.Fatal(err)
	}
	gotNilPolicy, err := scanOfcmPolicy(cfg, nil)
	if err != nil {
		t.Fatal(err)
	}
	if gotNilPolicy.RequiredContentHash != wantPolicy.RequiredContentHash || len(gotNilPolicy.RequiredMods) != len(wantPolicy.RequiredMods) {
		t.Fatal("scanOfcmPolicy(nil) differs from scanOfcmServerState")
	}
	objs := map[string]ofcmmod.Package{"stale": {}}
	gotPolicy, err := scanOfcmPolicy(cfg, objs)
	if err != nil {
		t.Fatal(err)
	}
	if gotPolicy.RequiredContentHash != wantPolicy.RequiredContentHash || len(gotPolicy.RequiredMods) != len(wantPolicy.RequiredMods) || len(objs) != len(wantObjs) {
		t.Fatal("scanOfcmPolicy(objects) differs")
	}
	for id := range wantObjs {
		if _, ok := objs[id]; !ok {
			t.Fatalf("missing object %s", id)
		}
	}
	h := &Handler{cfg: cfg, scanModsFn: ofcmmod.Scan}
	cachedPolicy, cachedObjs, err := h.policyAndObjects()
	if err != nil {
		t.Fatal(err)
	}
	if cachedPolicy.RequiredContentHash != gotPolicy.RequiredContentHash || len(cachedPolicy.RequiredMods) != len(gotPolicy.RequiredMods) || len(cachedObjs) != len(objs) {
		t.Fatal("cached path and scanOfcmPolicy path not equivalent")
	}
}

func BenchmarkPolicyAndObjectsCached(b *testing.B) {
	root := b.TempDir()
	writePolicyCacheTestMod(b, root)
	h := &Handler{cfg: config.OFCM{ModsDirectory: root}, scanModsFn: ofcmmod.Scan}
	if _, _, err := h.policyAndObjects(); err != nil {
		b.Fatal(err)
	}
	b.ReportAllocs()
	b.ResetTimer()
	for i := 0; i < b.N; i++ {
		if _, _, err := h.policyAndObjects(); err != nil {
			b.Fatal(err)
		}
	}
}
