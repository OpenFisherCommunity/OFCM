package ofcmsigning

import (
	"crypto/ed25519"
	"crypto/rand"
	"os"
	"path/filepath"
	"testing"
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
