package ofcmgateway

import (
	"archive/zip"
	"bytes"
	"context"
	"crypto/ed25519"
	"crypto/rand"
	"crypto/sha256"
	"encoding/json"
	"fmt"
	"io"
	"io/fs"
	"mime/multipart"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"strings"
	"testing"

	"rf4server/internal/config"
	"rf4server/internal/logging"
	"rf4server/internal/ofcmmod"
	"rf4server/internal/ofcmschema"
	"rf4server/internal/ofcmsigning"
	"rf4server/internal/store"
)

type adminInstallTestResponse struct {
	StatusCode int
	Body       []byte
}

func TestReceivePackageStreamsWithinLimit(t *testing.T) {
	payload := bytes.Repeat([]byte("01234567"), 8193)
	for _, tc := range []struct {
		name   string
		limit  int
		fields []string
		fail   bool
	}{
		{"exact limit with flag last", len(payload), []string{"package", "overwrite"}, false},
		{"flag first", len(payload), []string{"overwrite", "package"}, false},
		{"single byte over", len(payload) - 1, []string{"package"}, true},
		{"duplicate upload", len(payload), []string{"package", "package"}, true},
		{"duplicate flag", len(payload), []string{"overwrite", "package", "overwrite"}, true},
		{"oversized field", len(payload), []string{"package", "long"}, true},
		{"truncated multipart", len(payload), []string{"package"}, true},
	} {
		t.Run(tc.name, func(t *testing.T) {
			var body bytes.Buffer
			w := multipart.NewWriter(&body)
			for _, name := range tc.fields {
				switch name {
				case "package":
					f, err := w.CreateFormFile("package", "archive.zip")
					if err != nil {
						t.Fatal(err)
					}
					if _, err := f.Write(payload); err != nil {
						t.Fatal(err)
					}
				case "long":
					if err := w.WriteField("overwrite", strings.Repeat("1", 33)); err != nil {
						t.Fatal(err)
					}
				default:
					if err := w.WriteField(name, "true"); err != nil {
						t.Fatal(err)
					}
				}
			}
			if tc.name != "truncated multipart" {
				if err := w.Close(); err != nil {
					t.Fatal(err)
				}
			}
			req := httptest.NewRequest("POST", "/", &body)
			req.Header.Set("Content-Type", w.FormDataContentType())
			dest := filepath.Join(t.TempDir(), "upload")
			hash, overwrite, err := receivePackage(req, dest, int64(tc.limit))
			if tc.fail {
				if err == nil {
					t.Fatal("accepted invalid form")
				}
				return
			}
			if err != nil {
				t.Fatal(err)
			}
			data, err := os.ReadFile(dest)
			if err != nil {
				t.Fatal(err)
			}
			if !overwrite || !bytes.Equal(payload, data) || hash != fmt.Sprintf("%x", sha256.Sum256(payload)) ||
				(req.MultipartForm != nil && len(req.MultipartForm.File) != 0) {
				t.Fatalf("bad upload: overwrite=%v hash=%q saved=%d", overwrite, hash, len(data))
			}
		})
	}
}

func TestAdminModInstallUploadsValidatedPackage(t *testing.T) {
	modsDir := t.TempDir()
	handler := newAdminInstallTestHandler(t, modsDir)
	server := httptest.NewTLSServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if !handler.HandleHTTP(w, r) {
			http.NotFound(w, r)
		}
	}))
	t.Cleanup(server.Close)

	archive := buildOfcmTestZip(t, "community.upload.test", false)
	response := uploadOfcmTestZip(t, server.Client(), server.URL, archive, false)
	if response.StatusCode != http.StatusOK {
		t.Fatalf("status=%d body=%s", response.StatusCode, response.Body)
	}
	var installed adminInstallResponse
	if err := json.Unmarshal(response.Body, &installed); err != nil {
		t.Fatal(err)
	}
	if !installed.OK || installed.ModID != "community.upload.test" || installed.SHA256 == "" {
		t.Fatalf("installed=%+v", installed)
	}
	manifestPath := filepath.Join(modsDir, installed.ModID, "mod.json")
	if _, err := os.Stat(manifestPath); err != nil {
		t.Fatalf("installed manifest missing: %v", err)
	}

	conflict := uploadOfcmTestZip(t, server.Client(), server.URL, archive, false)
	if conflict.StatusCode != http.StatusConflict {
		t.Fatalf("conflict status=%d body=%s", conflict.StatusCode, conflict.Body)
	}
	overwritten := uploadOfcmTestZip(t, server.Client(), server.URL, archive, true)
	if overwritten.StatusCode != http.StatusOK {
		t.Fatalf("overwrite status=%d body=%s", overwritten.StatusCode, overwritten.Body)
	}

	uninstall, err := server.Client().Post(
		server.URL+"/ofcm/v1/admin/mods/community.upload.test/uninstall", "application/json", nil)
	if err != nil {
		t.Fatal(err)
	}
	uninstallBody, _ := io.ReadAll(uninstall.Body)
	uninstall.Body.Close()
	if uninstall.StatusCode != http.StatusOK {
		t.Fatalf("uninstall status=%d body=%s", uninstall.StatusCode, uninstallBody)
	}
	if _, err := os.Stat(filepath.Join(modsDir, "community.upload.test")); !os.IsNotExist(err) {
		t.Fatalf("uninstalled directory still visible: %v", err)
	}
	quarantined, err := filepath.Glob(filepath.Join(modsDir, ".ofcm-uninstalled", "*-community.upload.test"))
	if err != nil || len(quarantined) != 1 {
		t.Fatalf("quarantine=%v err=%v", quarantined, err)
	}
	scan, err := ofcmmod.Scan(modsDir, ofcmmod.ScanOptions{})
	if err != nil || len(scan.Packages) != 0 {
		t.Fatalf("quarantine must not be scanned as active Mod: packages=%v err=%v", scan, err)
	}
	var auditCount int
	if err := handler.db.db.SQL.QueryRow(
		`SELECT COUNT(*) FROM audit_log WHERE action='ofcm_mod_uninstall' AND target='community.upload.test'`).Scan(&auditCount); err != nil || auditCount != 1 {
		t.Fatalf("audit=%d err=%v", auditCount, err)
	}
	if err := handler.db.db.SQL.QueryRow(
		`SELECT COUNT(*) FROM audit_log WHERE action='ofcm_mod_install' AND target='community.upload.test'`).Scan(&auditCount); err != nil || auditCount < 1 {
		t.Fatalf("install audit=%d err=%v", auditCount, err)
	}

	entryName := filepath.Base(quarantined[0])
	restore, err := server.Client().Post(
		server.URL+"/ofcm/v1/admin/quarantine/"+entryName+"/restore", "application/json", nil)
	if err != nil {
		t.Fatal(err)
	}
	restore.Body.Close()
	if restore.StatusCode != http.StatusOK {
		t.Fatalf("restore status=%d", restore.StatusCode)
	}
	if _, err := os.Stat(filepath.Join(modsDir, "community.upload.test", "mod.json")); err != nil {
		t.Fatalf("restored mod missing: %v", err)
	}

	uninstall, err = server.Client().Post(
		server.URL+"/ofcm/v1/admin/mods/community.upload.test/uninstall", "application/json", nil)
	if err != nil {
		t.Fatal(err)
	}
	uninstall.Body.Close()
	if uninstall.StatusCode != http.StatusOK {
		t.Fatalf("second uninstall status=%d", uninstall.StatusCode)
	}
	quarantined, err = filepath.Glob(filepath.Join(modsDir, ".ofcm-uninstalled", "*-community.upload.test"))
	if err != nil || len(quarantined) != 1 {
		t.Fatalf("second quarantine=%v err=%v", quarantined, err)
	}
	entryName = filepath.Base(quarantined[0])
	request, _ := http.NewRequest(http.MethodDelete,
		server.URL+"/ofcm/v1/admin/quarantine/"+entryName+"?confirm=purge", nil)
	purge, err := server.Client().Do(request)
	if err != nil {
		t.Fatal(err)
	}
	purge.Body.Close()
	if purge.StatusCode != http.StatusOK {
		t.Fatalf("purge status=%d", purge.StatusCode)
	}
	if _, err := os.Stat(quarantined[0]); !os.IsNotExist(err) {
		t.Fatalf("purged quarantine still exists: %v", err)
	}
}

func TestAdminModInstallRequiresTrustedSignature(t *testing.T) {
	modsDir := t.TempDir()
	handler := newAdminInstallTestHandler(t, modsDir)
	server := httptest.NewTLSServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if !handler.HandleHTTP(w, r) {
			http.NotFound(w, r)
		}
	}))
	t.Cleanup(server.Close)

	publicKey, privateKey, err := ed25519.GenerateKey(rand.Reader)
	if err != nil {
		t.Fatal(err)
	}
	trust := ofcmsigning.TrustStore{
		Schema: ofcmsigning.SchemaVersion, RequireSignature: true,
		Publishers: []ofcmsigning.TrustedPublisher{{
			ID: "community.publisher",
			Keys: []ofcmsigning.TrustedKey{{
				ID: ofcmsigning.KeyID(publicKey), PublicKey: ofcmsigning.PublicKeyBase64(publicKey),
			}},
		}},
	}
	trustJSON, _ := json.Marshal(trust)
	if err := os.WriteFile(filepath.Join(modsDir, ".ofcm-trust.json"), trustJSON, 0o644); err != nil {
		t.Fatal(err)
	}

	unsigned := uploadOfcmTestZip(t, server.Client(), server.URL, buildOfcmTestZip(t, "community.signature.test", false), false)
	if unsigned.StatusCode != http.StatusBadRequest || !bytes.Contains(unsigned.Body, []byte("signature_required")) {
		t.Fatalf("unsigned status=%d body=%s", unsigned.StatusCode, unsigned.Body)
	}
	modDir := filepath.Join(t.TempDir(), "signed-package")
	if err := os.MkdirAll(filepath.Join(modDir, "server"), 0o755); err != nil {
		t.Fatal(err)
	}
	manifest := `{"id":"community.signature.test","name":"Signed Test","version":"1.0.0","apiVersion":"0.8.0","gameVersion":"*","server":{"enabled":true,"runtime":"none","protocol":"ofcm.mod.v1","contentFiles":["server/content.json"]}}`
	if err := os.WriteFile(filepath.Join(modDir, "mod.json"), []byte(manifest), 0o644); err != nil {
		t.Fatal(err)
	}
	if err := os.WriteFile(filepath.Join(modDir, "server", "content.json"), []byte(`{"content":[]}`), 0o644); err != nil {
		t.Fatal(err)
	}
	if _, err := ofcmsigning.SignDirectory(modDir, "community.publisher", privateKey); err != nil {
		t.Fatal(err)
	}
	signed := uploadOfcmTestZip(t, server.Client(), server.URL, zipDirectory(t, modDir), false)
	if signed.StatusCode != http.StatusOK {
		t.Fatalf("signed status=%d body=%s", signed.StatusCode, signed.Body)
	}
	var response adminInstallResponse
	if err := json.Unmarshal(signed.Body, &response); err != nil {
		t.Fatal(err)
	}
	if response.SignatureState != "signed-valid" || response.PublisherID != "community.publisher" {
		t.Fatalf("response=%+v", response)
	}
}

func TestAdminModInstallRejectsZipSlip(t *testing.T) {
	modsDir := t.TempDir()
	handler := newAdminInstallTestHandler(t, modsDir)
	server := httptest.NewTLSServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if !handler.HandleHTTP(w, r) {
			http.NotFound(w, r)
		}
	}))
	t.Cleanup(server.Close)

	archive := buildOfcmTestZip(t, "community.upload.slip", true)
	response := uploadOfcmTestZip(t, server.Client(), server.URL, archive, false)
	if response.StatusCode != http.StatusBadRequest {
		t.Fatalf("status=%d body=%s", response.StatusCode, response.Body)
	}
	if _, err := os.Stat(filepath.Join(modsDir, "escape.txt")); !os.IsNotExist(err) {
		t.Fatalf("zip slip escaped installation root: %v", err)
	}
}

func newAdminInstallTestHandler(t *testing.T, modsDir string) *Handler {
	t.Helper()
	return newAdminInstallTestHandlerWithConfig(t, modsDir, config.OFCM{})
}

func newAdminInstallTestHandlerWithConfig(t *testing.T, modsDir string, ofcm config.OFCM) *Handler {
	t.Helper()
	ofcm.Enabled = true
	ofcm.ModsDirectory = modsDir
	db, err := store.Open(filepath.Join(t.TempDir(), "admin-install.db"))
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
	handler, err := New(ofcm, NewPersistence(db), fakeTokenStore{}, logging.Discard())
	if err != nil {
		t.Fatal(err)
	}
	return handler
}

func buildOfcmTestZip(t *testing.T, modID string, zipSlip bool) []byte {
	t.Helper()
	var buffer bytes.Buffer
	writer := zip.NewWriter(&buffer)
	manifest := `{"id":"` + modID + `","name":"Upload Test","version":"1.0.0","apiVersion":"0.8.0","gameVersion":"*","server":{"enabled":true,"runtime":"none","protocol":"ofcm.mod.v1","contentFiles":["server/content.json"]}}`
	writeZipFile(t, writer, "package/mod.json", manifest)
	writeZipFile(t, writer, "package/server/content.json", `{"content":[]}`)
	if zipSlip {
		writeZipFile(t, writer, "../escape.txt", "escaped")
	}
	if err := writer.Close(); err != nil {
		t.Fatal(err)
	}
	return buffer.Bytes()
}

func buildOfcmTestZipWithGameVersion(t *testing.T, modID, gameVersion string) []byte {
	t.Helper()
	var buffer bytes.Buffer
	writer := zip.NewWriter(&buffer)
	manifest := `{"id":"` + modID + `","name":"Upload Test","version":"1.0.0","apiVersion":"0.8.0","gameVersion":"` + gameVersion + `","server":{"enabled":true,"runtime":"none","protocol":"ofcm.mod.v1","contentFiles":["server/content.json"]}}`
	writeZipFile(t, writer, "package/mod.json", manifest)
	writeZipFile(t, writer, "package/server/content.json", `{"content":[]}`)
	if err := writer.Close(); err != nil {
		t.Fatal(err)
	}
	return buffer.Bytes()
}

func writeZipFile(t *testing.T, writer *zip.Writer, name, content string) {
	t.Helper()
	entry, err := writer.Create(name)
	if err != nil {
		t.Fatal(err)
	}
	if _, err := entry.Write([]byte(content)); err != nil {
		t.Fatal(err)
	}
}

func zipDirectory(t *testing.T, root string) []byte {
	t.Helper()
	var buffer bytes.Buffer
	writer := zip.NewWriter(&buffer)
	err := filepath.WalkDir(root, func(path string, entry fs.DirEntry, walkErr error) error {
		if walkErr != nil {
			return walkErr
		}
		if entry.IsDir() {
			return nil
		}
		relative, err := filepath.Rel(root, path)
		if err != nil {
			return err
		}
		data, err := os.ReadFile(path)
		if err != nil {
			return err
		}
		writeZipFile(t, writer, "package/"+filepath.ToSlash(relative), string(data))
		return nil
	})
	if err != nil {
		t.Fatal(err)
	}
	if err := writer.Close(); err != nil {
		t.Fatal(err)
	}
	return buffer.Bytes()
}

func uploadOfcmTestZip(t *testing.T, client *http.Client, baseURL string, archive []byte, overwrite bool) adminInstallTestResponse {
	t.Helper()
	var body bytes.Buffer
	writer := multipart.NewWriter(&body)
	part, err := writer.CreateFormFile("package", "mod.zip")
	if err != nil {
		t.Fatal(err)
	}
	if _, err := part.Write(archive); err != nil {
		t.Fatal(err)
	}
	if overwrite {
		_ = writer.WriteField("overwrite", "1")
	}
	if err := writer.Close(); err != nil {
		t.Fatal(err)
	}
	request, _ := http.NewRequest(http.MethodPost, baseURL+"/ofcm/v1/admin/mods/install", bytes.NewReader(body.Bytes()))
	request.Header.Set("Content-Type", writer.FormDataContentType())
	response, err := client.Do(request)
	if err != nil {
		t.Fatal(err)
	}
	defer response.Body.Close()
	data, _ := io.ReadAll(response.Body)
	return adminInstallTestResponse{StatusCode: response.StatusCode, Body: data}
}

func TestAdminModInstallRejectsGameVersionMismatch(t *testing.T) {
	modsDir := t.TempDir()
	handler := newAdminInstallTestHandlerWithConfig(t, modsDir, config.OFCM{
		RequiredAPIVersion:  "0.8.0",
		RequiredGameVersion: "4.0.999",
	})
	server := httptest.NewTLSServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if !handler.HandleHTTP(w, r) {
			http.NotFound(w, r)
		}
	}))
	t.Cleanup(server.Close)

	compatible := uploadOfcmTestZip(t, server.Client(), server.URL, buildOfcmTestZip(t, "community.version.star", false), false)
	if compatible.StatusCode != http.StatusOK {
		t.Fatalf("wildcard gameVersion must pass admission: status=%d body=%s", compatible.StatusCode, compatible.Body)
	}
	rejected := uploadOfcmTestZip(t, server.Client(), server.URL,
		buildOfcmTestZipWithGameVersion(t, "community.version.mismatch", "4.0.25034"), false)
	if rejected.StatusCode != http.StatusBadRequest || !bytes.Contains(rejected.Body, []byte("gameVersion")) {
		t.Fatalf("mismatched gameVersion must be rejected at install time: status=%d body=%s",
			rejected.StatusCode, rejected.Body)
	}
	if _, err := os.Stat(filepath.Join(modsDir, "community.version.mismatch")); !os.IsNotExist(err) {
		t.Fatalf("rejected package must not be installed: %v", err)
	}
}

type adminStatusTestMod struct {
	ID          string `json:"id"`
	NativeEntry string `json:"nativeEntry"`
	HookCount   int    `json:"hookCount"`
	Enabled     bool   `json:"enabled"`
	Server      bool   `json:"server"`
}

type adminStatusTestView struct {
	RestartRequired bool                 `json:"restartRequired"`
	Mods            []adminStatusTestMod `json:"mods"`
	Warnings        []string             `json:"warnings"`
}

func getAdminStatus(t *testing.T, client *http.Client, baseURL string) adminStatusTestView {
	t.Helper()
	response, err := client.Get(baseURL + "/ofcm/v1/admin/status")
	if err != nil {
		t.Fatal(err)
	}
	defer response.Body.Close()
	data, err := io.ReadAll(response.Body)
	if err != nil {
		t.Fatal(err)
	}
	if response.StatusCode != http.StatusOK {
		t.Fatalf("status=%d body=%s", response.StatusCode, data)
	}
	var view adminStatusTestView
	if err := json.Unmarshal(data, &view); err != nil {
		t.Fatal(err)
	}
	return view
}

func postAdminJSON(t *testing.T, client *http.Client, baseURL, path, body string) adminInstallTestResponse {
	t.Helper()
	response, err := client.Post(baseURL+path, "application/json", strings.NewReader(body))
	if err != nil {
		t.Fatal(err)
	}
	defer response.Body.Close()
	data, _ := io.ReadAll(response.Body)
	return adminInstallTestResponse{StatusCode: response.StatusCode, Body: data}
}

func writeOfcmLegacyNativeMod(t *testing.T, modsDir, modID string) {
	t.Helper()
	dir := filepath.Join(modsDir, modID)
	if err := os.MkdirAll(filepath.Join(dir, "client", "native"), 0o755); err != nil {
		t.Fatal(err)
	}
	manifest := `{"id":"` + modID + `","name":"Legacy Native","version":"1.0.0","apiVersion":"0.8.0","gameVersion":"*",` +
		`"runtime":"native","nativeEntry":"client/native/legacy.dll",` +
		`"hooks":[{"id":"probe","module":"GameAssembly.dll","export":"ofcm_probe"}]}`
	if err := os.WriteFile(filepath.Join(dir, "mod.json"), []byte(manifest), 0o644); err != nil {
		t.Fatal(err)
	}
	if err := os.WriteFile(filepath.Join(dir, "client", "native", "legacy.dll"), []byte("legacy"), 0o644); err != nil {
		t.Fatal(err)
	}
}

func TestAdminStatusReportsPendingRestartAndLegacyFields(t *testing.T) {
	modsDir := t.TempDir()
	handler := newAdminInstallTestHandler(t, modsDir)
	server := httptest.NewTLSServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if !handler.HandleHTTP(w, r) {
			http.NotFound(w, r)
		}
	}))
	t.Cleanup(server.Close)

	if status := getAdminStatus(t, server.Client(), server.URL); status.RestartRequired {
		t.Fatal("fresh server must not report restartRequired")
	}

	// Legacy top-level manifest fields surface in the admin view.
	writeOfcmLegacyNativeMod(t, modsDir, "community.status.legacy")
	status := getAdminStatus(t, server.Client(), server.URL)
	if status.RestartRequired {
		t.Fatal("copying a Mod directory without an admin action must not flag restart")
	}
	var legacy *adminStatusTestMod
	for index := range status.Mods {
		if status.Mods[index].ID == "community.status.legacy" {
			legacy = &status.Mods[index]
		}
	}
	if legacy == nil || legacy.NativeEntry != "client/native/legacy.dll" || legacy.HookCount != 1 || !legacy.Enabled {
		t.Fatalf("legacy mod view=%+v", legacy)
	}

	// Installing marks the directory dirty even though nothing is disabled.
	installed := uploadOfcmTestZip(t, server.Client(), server.URL, buildOfcmTestZip(t, "community.status.server", false), false)
	if installed.StatusCode != http.StatusOK {
		t.Fatalf("install status=%d body=%s", installed.StatusCode, installed.Body)
	}
	status = getAdminStatus(t, server.Client(), server.URL)
	if !status.RestartRequired {
		t.Fatal("install must report pending restart")
	}

	// Disabling a Mod without a server part still requires a restart to reload
	// client content state; only the dirty flag can signal it.
	toggle := postAdminJSON(t, server.Client(), server.URL,
		"/ofcm/v1/admin/mods/community.status.legacy/enabled", `{"enabled":false}`)
	if toggle.StatusCode != http.StatusOK {
		t.Fatalf("toggle status=%d body=%s", toggle.StatusCode, toggle.Body)
	}
	status = getAdminStatus(t, server.Client(), server.URL)
	if !status.RestartRequired {
		t.Fatal("enable/disable changes must keep reporting pending restart")
	}
	for _, mod := range status.Mods {
		if mod.ID == "community.status.legacy" && mod.Enabled {
			t.Fatal("disabled legacy mod must show enabled=false")
		}
	}

	invalid := postAdminJSON(t, server.Client(), server.URL,
		"/ofcm/v1/admin/mods/XX/enabled", `{"enabled":false}`)
	if invalid.StatusCode != http.StatusBadRequest {
		t.Fatalf("invalid mod id must be rejected: status=%d body=%s", invalid.StatusCode, invalid.Body)
	}

	// Database failures surface as warnings instead of silently empty sections.
	if _, err := handler.db.db.SQL.Exec(`DROP TABLE gw_ofcm_binding`); err != nil {
		t.Fatal(err)
	}
	status = getAdminStatus(t, server.Client(), server.URL)
	found := false
	for _, warning := range status.Warnings {
		if strings.Contains(warning, "bindings query failed") {
			found = true
		}
	}
	if !found {
		t.Fatalf("bindings warning missing: %v", status.Warnings)
	}
}
