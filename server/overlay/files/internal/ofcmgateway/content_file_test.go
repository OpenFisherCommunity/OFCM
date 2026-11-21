package ofcmgateway

import (
	"context"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"io"
	"net/http"
	"net/http/httptest"
	"os"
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

func TestOfcmContentFileDownload(t *testing.T) {
	root := t.TempDir()
	payload := []byte("ofcm bundle bytes")
	path := filepath.Join(root, "asset.bundle")
	if err := os.WriteFile(path, payload, 0o600); err != nil {
		t.Fatal(err)
	}
	sum := sha256.Sum256(payload)
	hash := hex.EncodeToString(sum[:])

	db, err := store.Open(filepath.Join(t.TempDir(), "content.db"))
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { _ = db.Close() })
	if err := db.Migrate(); err != nil {
		t.Fatal(err)
	}
	if err := ofcmschema.Apply(context.Background(), db.SQL); err != nil {
		t.Fatal(err)
	}
	persistence := NewPersistence(db)
	if err := persistence.SaveOfcmBinding(context.Background(), ofcmcontent.Binding{
		UserID: 1000001, APIVersion: ofcmcontent.APIVersion, ClientID: "test",
		ContentHash: "abc", Accepted: true,
		Mods:         []ofcmcontent.Mod{{ID: "community.example", Version: "1.0.0"}},
		Capabilities: []string{"content.items"},
	}, time.Hour); err != nil {
		t.Fatal(err)
	}
	handler, err := New(config.OFCM{Enabled: true, ModsDirectory: root}, persistence, fakeTokenStore{userID: 1000001}, logging.Discard())
	if err != nil {
		t.Fatal(err)
	}
	server := httptest.NewTLSServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if !handler.HandleHTTP(w, r) {
			http.NotFound(w, r)
		}
	}))
	t.Cleanup(server.Close)

	request, _ := http.NewRequest(http.MethodGet, server.URL+"/ofcm/v1/content/"+hash, nil)
	request.Header.Set("Authorization", "Bearer test")
	response, err := server.Client().Do(request)
	if err != nil {
		t.Fatal(err)
	}
	defer response.Body.Close()
	if response.StatusCode != http.StatusOK {
		t.Fatalf("status=%d", response.StatusCode)
	}
	body, _ := io.ReadAll(response.Body)
	if string(body) != string(payload) {
		t.Fatalf("body=%q", body)
	}

	t.Run("admin-ui", func(t *testing.T) {
		adminResponse, err := server.Client().Get(server.URL + "/ofcm/admin")
		if err != nil {
			t.Fatal(err)
		}
		defer adminResponse.Body.Close()
		if adminResponse.StatusCode != http.StatusOK {
			t.Fatalf("admin status=%d", adminResponse.StatusCode)
		}
	})
	t.Run("admin-status", func(t *testing.T) {
		statusResponse, err := server.Client().Get(server.URL + "/ofcm/v1/admin/status")
		if err != nil {
			t.Fatal(err)
		}
		defer statusResponse.Body.Close()
		if statusResponse.StatusCode != http.StatusOK {
			t.Fatalf("status=%d", statusResponse.StatusCode)
		}
	})
}

func TestHandshakePersistsPlayerScopedContent(t *testing.T) {
	db, err := store.Open(filepath.Join(t.TempDir(), "handshake-content.db"))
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
	persistence := NewPersistence(db)
	handler, err := New(config.OFCM{
		Enabled: true, MaxRequestBytes: 1 << 20, RPCRequestsPerMinute: 20, RPCTimeoutSeconds: 1,
	}, persistence, fakeTokenStore{userID: 1000001}, logging.Discard())
	if err != nil {
		t.Fatal(err)
	}
	server := httptest.NewTLSServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if !handler.HandleHTTP(w, r) {
			http.NotFound(w, r)
		}
	}))
	t.Cleanup(server.Close)
	contentHash := strings.Repeat("a", 64)
	body := `{
	  "apiVersion":"ofcm.v1",
	  "clientId":"test",
	  "contentHash":"` + contentHash + `",
	  "mods":[{"id":"community.example","version":"1.0.0","sides":["client"]}],
	  "capabilities":["content.items","content.maps"],
	  "content":[
	    {"id":"example.shop","ownerModId":"community.example","kind":"shop","displayName":"Example Shop","data":{"items":[]}},
	    {"id":"example.map","ownerModId":"community.example","kind":"map","displayName":"Example Map","data":{"pointsOfInterest":[{"id":"dock","kind":"shop","interaction":"example.shop"}]}}
	  ]
	}`
	request, _ := http.NewRequest(http.MethodPost, server.URL+ofcmcontent.HandshakePath, strings.NewReader(body))
	request.Header.Set("Authorization", "Bearer test")
	request.Header.Set("Content-Type", "application/json")
	response, err := server.Client().Do(request)
	if err != nil {
		t.Fatal(err)
	}
	defer response.Body.Close()
	var handshake ofcmcontent.HandshakeResponse
	if err := json.NewDecoder(response.Body).Decode(&handshake); err != nil {
		t.Fatal(err)
	}
	if response.StatusCode != http.StatusOK || !handshake.Accepted {
		t.Fatalf("status=%d response=%+v", response.StatusCode, handshake)
	}
	shop, found, err := db.ResolveOfcmShop(ctx, 1000001, "example.shop")
	if err != nil || !found || shop.ModID != "community.example" {
		t.Fatalf("shop=%+v found=%v err=%v", shop, found, err)
	}
	poi, found, err := db.ResolveOfcmPOI(ctx, 1000001, "example.map", "dock")
	if err != nil || !found || poi.Interaction != "example.shop" {
		t.Fatalf("poi=%+v found=%v err=%v", poi, found, err)
	}
	if _, found, err := db.ResolveOfcmShop(ctx, 2000002, "example.shop"); err != nil || found {
		t.Fatalf("unbound player found=%v err=%v", found, err)
	}
}
