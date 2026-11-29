package ofcmsigning

import (
	"crypto/ed25519"
	"crypto/rand"
	"os"
	"path/filepath"
	"testing"
	"time"
)

func TestSignAndVerifyDirectory(t *testing.T) {
	root := t.TempDir()
	if err := os.WriteFile(filepath.Join(root, "mod.json"), []byte(`{"id":"example.signed"}`), 0o644); err != nil {
		t.Fatal(err)
	}
	if err := os.MkdirAll(filepath.Join(root, "server"), 0o755); err != nil {
		t.Fatal(err)
	}
	if err := os.WriteFile(filepath.Join(root, "server", "content.json"), []byte(`{"content":[]}`), 0o644); err != nil {
		t.Fatal(err)
	}
	publicKey, privateKey, err := ed25519.GenerateKey(rand.Reader)
	if err != nil {
		t.Fatal(err)
	}
	document, err := SignDirectory(root, "community.example", privateKey)
	if err != nil {
		t.Fatal(err)
	}
	trust := TrustStore{
		Schema: SchemaVersion,
		Publishers: []TrustedPublisher{{
			ID: "community.example",
			Keys: []TrustedKey{{
				ID: document.KeyID, PublicKey: PublicKeyBase64(publicKey),
			}},
		}},
	}
	result, err := VerifyDirectory(root, trust)
	if err != nil {
		t.Fatal(err)
	}
	if !result.Signed || !result.Trusted || result.State != "signed-valid" {
		t.Fatalf("result=%+v", result)
	}
	if err := os.WriteFile(filepath.Join(root, "server", "content.json"), []byte(`{"content":[{"id":"tampered"}]}`), 0o644); err != nil {
		t.Fatal(err)
	}
	if _, err := VerifyDirectory(root, trust); err == nil {
		t.Fatal("tampered package must fail signature verification")
	}
}

func TestSignaturePolicyAndRevocation(t *testing.T) {
	root := t.TempDir()
	if err := os.WriteFile(filepath.Join(root, "mod.json"), []byte(`{"id":"example.policy"}`), 0o644); err != nil {
		t.Fatal(err)
	}
	require := TrustStore{Schema: SchemaVersion, RequireSignature: true}
	if _, err := VerifyDirectory(root, require); err == nil {
		t.Fatal("required signature missing")
	}
	publicKey, privateKey, err := ed25519.GenerateKey(rand.Reader)
	if err != nil {
		t.Fatal(err)
	}
	document, err := SignDirectory(root, "community.revoked", privateKey)
	if err != nil {
		t.Fatal(err)
	}
	revoked := TrustStore{
		Schema:           SchemaVersion,
		RequireSignature: true,
		Publishers: []TrustedPublisher{{
			ID: "community.revoked",
			Keys: []TrustedKey{{
				ID: document.KeyID, PublicKey: PublicKeyBase64(publicKey), Revoked: true,
			}},
		}},
	}
	if _, err := VerifyDirectory(root, revoked); err == nil {
		t.Fatal("revoked signing key must be rejected")
	}
	optional := TrustStore{Schema: SchemaVersion}
	result, err := VerifyDirectory(t.TempDir(), optional)
	if err != nil || result.State != "unsigned" {
		t.Fatalf("optional unsigned result=%+v err=%v", result, err)
	}
}

func TestSaveTrustStoreValidatesPublicKeys(t *testing.T) {
	publicKey, _, err := ed25519.GenerateKey(rand.Reader)
	if err != nil {
		t.Fatal(err)
	}
	path := filepath.Join(t.TempDir(), ".ofcm-trust.json")
	trust := TrustStore{
		Schema: SchemaVersion, RequireSignature: true,
		Publishers: []TrustedPublisher{{
			ID: "community.example",
			Keys: []TrustedKey{{
				ID: KeyID(publicKey), PublicKey: PublicKeyBase64(publicKey),
			}},
		}},
	}
	if _, err := SaveTrustStore(path, trust); err != nil {
		t.Fatal(err)
	}
	loaded, err := LoadTrustStore(path)
	if err != nil || !loaded.RequireSignature || len(loaded.Publishers) != 1 {
		t.Fatalf("loaded=%+v err=%v", loaded, err)
	}
	trust.Publishers[0].Keys[0].ID = "ed25519:0000000000000000"
	if _, err := SaveTrustStore(path, trust); err == nil {
		t.Fatal("key id mismatch must be rejected")
	}
}

func TestDigestDirectoryCacheTracksFileChanges(t *testing.T) {
	root := t.TempDir()
	pathA := filepath.Join(root, "a.json")
	pathB := filepath.Join(root, "b.json")
	write := func(path, content string) {
		t.Helper()
		if err := os.WriteFile(path, []byte(content), 0o644); err != nil {
			t.Fatal(err)
		}
	}
	write(pathA, `{"v":1}`)
	write(pathB, `{"v":2}`)
	first, err := digestDirectory(root)
	if err != nil {
		t.Fatal(err)
	}
	if again, err := digestDirectory(root); err != nil || again != first {
		t.Fatalf("unchanged directory digest drifted: %q -> %q err=%v", first, again, err)
	}

	// Same size and restored mtime stays a cache hit (documented limitation).
	statA, err := os.Stat(pathA)
	if err != nil {
		t.Fatal(err)
	}
	write(pathA, `{"v":9}`)
	if err := os.Chtimes(pathA, statA.ModTime(), statA.ModTime()); err != nil {
		t.Fatal(err)
	}
	if unchanged, err := digestDirectory(root); err != nil || unchanged != first {
		t.Fatalf("unchanged stats must reuse the cached digest: %q vs %q err=%v", first, unchanged, err)
	}

	// Any stat change (mtime, size, membership) must invalidate the cache.
	future := time.Now().Add(time.Minute)
	if err := os.Chtimes(pathA, future, future); err != nil {
		t.Fatal(err)
	}
	tampered, err := digestDirectory(root)
	if err != nil {
		t.Fatal(err)
	}
	if tampered == first {
		t.Fatal("content change with new mtime must change the digest")
	}
	write(filepath.Join(root, "c.json"), `{"v":3}`)
	grown, err := digestDirectory(root)
	if err != nil || grown == tampered {
		t.Fatalf("added file must change the digest: err=%v", err)
	}
	if err := os.Remove(pathB); err != nil {
		t.Fatal(err)
	}
	shrunk, err := digestDirectory(root)
	if err != nil || shrunk == grown {
		t.Fatalf("removed file must change the digest: err=%v", err)
	}
}

func TestVerifyDirectoryDetectsTamperAfterCachedVerify(t *testing.T) {
	root := t.TempDir()
	if err := os.WriteFile(filepath.Join(root, "mod.json"), []byte(`{"id":"example.cache"}`), 0o644); err != nil {
		t.Fatal(err)
	}
	publicKey, privateKey, err := ed25519.GenerateKey(rand.Reader)
	if err != nil {
		t.Fatal(err)
	}
	document, err := SignDirectory(root, "community.example", privateKey)
	if err != nil {
		t.Fatal(err)
	}
	trust := TrustStore{
		Schema: SchemaVersion,
		Publishers: []TrustedPublisher{{
			ID:   "community.example",
			Keys: []TrustedKey{{ID: document.KeyID, PublicKey: PublicKeyBase64(publicKey)}},
		}},
	}
	// First verify computes the digest, second one exercises the cache path.
	for i := 0; i < 2; i++ {
		result, err := VerifyDirectory(root, trust)
		if err != nil || result.State != "signed-valid" {
			t.Fatalf("verify #%d result=%+v err=%v", i, result, err)
		}
	}
	tamperPath := filepath.Join(root, "mod.json")
	if err := os.WriteFile(tamperPath, []byte(`{"id":"example.cache.tampered"}`), 0o644); err != nil {
		t.Fatal(err)
	}
	future := time.Now().Add(time.Hour)
	if err := os.Chtimes(tamperPath, future, future); err != nil {
		t.Fatal(err)
	}
	if _, err := VerifyDirectory(root, trust); err == nil {
		t.Fatal("cached verification must still detect tampered files")
	}
}
