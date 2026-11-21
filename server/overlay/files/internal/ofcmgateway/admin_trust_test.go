package ofcmgateway

import (
	"bytes"
	"crypto/ed25519"
	"crypto/rand"
	"encoding/json"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"testing"

	"rf4server/internal/ofcmsigning"
)

func TestAdminTrustStoreRoundTrip(t *testing.T) {
	modsDir := t.TempDir()
	handler := newAdminInstallTestHandler(t, modsDir)
	server := httptest.NewTLSServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if !handler.HandleHTTP(w, r) {
			http.NotFound(w, r)
		}
	}))
	t.Cleanup(server.Close)

	response, err := server.Client().Get(server.URL + "/ofcm/v1/admin/trust")
	if err != nil {
		t.Fatal(err)
	}
	var initial ofcmsigning.TrustStore
	if err := json.NewDecoder(response.Body).Decode(&initial); err != nil {
		t.Fatal(err)
	}
	response.Body.Close()
	if initial.Schema != ofcmsigning.SchemaVersion || initial.RequireSignature {
		t.Fatalf("initial=%+v", initial)
	}

	publicKey, _, err := ed25519.GenerateKey(rand.Reader)
	if err != nil {
		t.Fatal(err)
	}
	trust := ofcmsigning.TrustStore{
		Schema: ofcmsigning.SchemaVersion, RequireSignature: true,
		Publishers: []ofcmsigning.TrustedPublisher{{
			ID: "community.example",
			Keys: []ofcmsigning.TrustedKey{{
				ID: ofcmsigning.KeyID(publicKey), PublicKey: ofcmsigning.PublicKeyBase64(publicKey),
			}},
		}},
	}
	data, _ := json.Marshal(trust)
	request, _ := http.NewRequest(http.MethodPut, server.URL+"/ofcm/v1/admin/trust", bytes.NewReader(data))
	request.Header.Set("Content-Type", "application/json")
	update, err := server.Client().Do(request)
	if err != nil {
		t.Fatal(err)
	}
	if update.StatusCode != http.StatusOK {
		var body bytes.Buffer
		_, _ = body.ReadFrom(update.Body)
		t.Fatalf("status=%d body=%s", update.StatusCode, body.String())
	}
	update.Body.Close()
	loaded, err := ofcmsigning.LoadTrustStore(filepath.Join(modsDir, ".ofcm-trust.json"))
	if err != nil || !loaded.RequireSignature || len(loaded.Publishers) != 1 {
		t.Fatalf("loaded=%+v err=%v", loaded, err)
	}

	trust.Publishers[0].Keys[0].ID = "ed25519:0000000000000000"
	data, _ = json.Marshal(trust)
	request, _ = http.NewRequest(http.MethodPut, server.URL+"/ofcm/v1/admin/trust", bytes.NewReader(data))
	request.Header.Set("Content-Type", "application/json")
	invalid, err := server.Client().Do(request)
	if err != nil {
		t.Fatal(err)
	}
	invalid.Body.Close()
	if invalid.StatusCode != http.StatusBadRequest {
		t.Fatalf("invalid status=%d", invalid.StatusCode)
	}
	if _, err := os.Stat(filepath.Join(modsDir, ".ofcm-trust.json")); err != nil {
		t.Fatalf("valid trust store should remain after rejected update: %v", err)
	}
}
