package ofcmsigning

import (
	"crypto/ed25519"
	"crypto/sha256"
	"encoding/base64"
	"encoding/hex"
	"encoding/json"
	"fmt"
	"io/fs"
	"os"
	"path/filepath"
	"sort"
	"strings"
	"time"
)

const (
	SchemaVersion = 1
	SignatureFile = "ofcm-signature.json"
)

type fileDigest struct {
	Path   string `json:"path"`
	SHA256 string `json:"sha256"`
	Size   int64  `json:"size"`
}

type Document struct {
	Schema      int    `json:"schema"`
	PublisherID string `json:"publisherId"`
	KeyID       string `json:"keyId"`
	Algorithm   string `json:"algorithm"`
	PayloadHash string `json:"payloadHash"`
	SignedAt    int64  `json:"signedAt"`
	Signature   string `json:"signature"`
}

type TrustStore struct {
	Schema           int                `json:"schema"`
	RequireSignature bool               `json:"requireSignature"`
	Publishers       []TrustedPublisher `json:"publishers"`
}

type TrustedPublisher struct {
	ID   string       `json:"id"`
	Keys []TrustedKey `json:"keys"`
}

type TrustedKey struct {
	ID        string `json:"id"`
	PublicKey string `json:"publicKey"`
	Revoked   bool   `json:"revoked"`
}

type Result struct {
	Signed      bool
	Trusted     bool
	PublisherID string
	KeyID       string
	PayloadHash string
	State       string
}

func LoadTrustStore(path string) (TrustStore, error) {
	var trust TrustStore
	data, err := os.ReadFile(path)
	if os.IsNotExist(err) {
		return TrustStore{Schema: SchemaVersion}, nil
	}
	if err != nil {
		return trust, err
	}
	if err := json.Unmarshal(data, &trust); err != nil {
		return trust, fmt.Errorf("parse trust store: %w", err)
	}
	if trust.Schema == 0 {
		trust.Schema = SchemaVersion
	}
	if trust.Schema != SchemaVersion {
		return trust, fmt.Errorf("unsupported trust schema: %d", trust.Schema)
	}
	return trust, nil
}

func SaveTrustStore(path string, trust TrustStore) (TrustStore, error) {
	normalized, err := validateTrustStore(trust)
	if err != nil {
		return TrustStore{}, err
	}
	data, err := json.MarshalIndent(normalized, "", "  ")
	if err != nil {
		return TrustStore{}, err
	}
	if err := os.MkdirAll(filepath.Dir(path), 0o755); err != nil {
		return TrustStore{}, err
	}
	temp := path + ".tmp"
	if err := os.WriteFile(temp, append(data, '\n'), 0o644); err != nil {
		return TrustStore{}, err
	}
	if err := os.Rename(temp, path); err != nil {
		_ = os.Remove(temp)
		return TrustStore{}, err
	}
	return normalized, nil
}

func validateTrustStore(trust TrustStore) (TrustStore, error) {
	if trust.Schema == 0 {
		trust.Schema = SchemaVersion
	}
	if trust.Schema != SchemaVersion {
		return TrustStore{}, fmt.Errorf("unsupported trust schema: %d", trust.Schema)
	}
	seenPublishers := make(map[string]struct{}, len(trust.Publishers))
	for publisherIndex := range trust.Publishers {
		publisher := &trust.Publishers[publisherIndex]
		publisher.ID = strings.TrimSpace(publisher.ID)
		if !validIdentifier(publisher.ID) {
			return TrustStore{}, fmt.Errorf("invalid_publisher_id")
		}
		lowerPublisher := strings.ToLower(publisher.ID)
		if _, exists := seenPublishers[lowerPublisher]; exists {
			return TrustStore{}, fmt.Errorf("duplicate_publisher:%s", publisher.ID)
		}
		seenPublishers[lowerPublisher] = struct{}{}
		seenKeys := make(map[string]struct{}, len(publisher.Keys))
		for keyIndex := range publisher.Keys {
			key := &publisher.Keys[keyIndex]
			key.ID = strings.TrimSpace(key.ID)
			key.PublicKey = strings.TrimSpace(key.PublicKey)
			if key.ID == "" {
				return TrustStore{}, fmt.Errorf("missing_signing_key_id")
			}
			if _, exists := seenKeys[key.ID]; exists {
				return TrustStore{}, fmt.Errorf("duplicate_signing_key:%s", key.ID)
			}
			seenKeys[key.ID] = struct{}{}
			publicKey, err := base64.StdEncoding.DecodeString(key.PublicKey)
			if err != nil || len(publicKey) != ed25519.PublicKeySize {
				return TrustStore{}, fmt.Errorf("invalid_signing_public_key:%s", key.ID)
			}
			if KeyID(ed25519.PublicKey(publicKey)) != key.ID {
				return TrustStore{}, fmt.Errorf("signing_key_id_mismatch:%s", key.ID)
			}
		}
	}
	return trust, nil
}

func validIdentifier(value string) bool {
	if len(value) < 3 || len(value) > 128 {
		return false
	}
	for _, character := range value {
		if character >= 'a' && character <= 'z' || character >= '0' && character <= '9' ||
			character == '.' || character == '_' || character == '-' {
			continue
		}
		return false
	}
	return true
}

func SignDirectory(root, publisherID string, privateKey ed25519.PrivateKey) (Document, error) {
	_, payloadHash, err := digestDirectory(root)
	if err != nil {
		return Document{}, err
	}
	keyID := KeyID(privateKey.Public().(ed25519.PublicKey))
	message := signingMessage(publisherID, keyID, payloadHash)
	document := Document{
		Schema:      SchemaVersion,
		PublisherID: strings.TrimSpace(publisherID),
		KeyID:       keyID,
		Algorithm:   "ed25519",
		PayloadHash: payloadHash,
		SignedAt:    time.Now().Unix(),
		Signature:   base64.StdEncoding.EncodeToString(ed25519.Sign(privateKey, []byte(message))),
	}
	data, err := json.MarshalIndent(document, "", "  ")
	if err != nil {
		return Document{}, err
	}
	if err := os.WriteFile(filepath.Join(root, SignatureFile), append(data, '\n'), 0o644); err != nil {
		return Document{}, err
	}
	return document, nil
}

func VerifyDirectory(root string, trust TrustStore) (Result, error) {
	var result Result
	signaturePath := filepath.Join(root, SignatureFile)
	data, err := os.ReadFile(signaturePath)
	if os.IsNotExist(err) {
		if trust.RequireSignature {
			return result, fmt.Errorf("signature_required")
		}
		result.State = "unsigned"
		return result, nil
	}
	if err != nil {
		return result, err
	}
	var document Document
	if err := json.Unmarshal(data, &document); err != nil {
		return result, fmt.Errorf("invalid_signature_document: %w", err)
	}
	if document.Schema != SchemaVersion || document.Algorithm != "ed25519" ||
		strings.TrimSpace(document.PublisherID) == "" || strings.TrimSpace(document.KeyID) == "" {
		return result, fmt.Errorf("invalid_signature_document")
	}
	_, payloadHash, err := digestDirectory(root)
	if err != nil {
		return result, err
	}
	result.Signed = true
	result.PublisherID = document.PublisherID
	result.KeyID = document.KeyID
	result.PayloadHash = payloadHash
	result.State = "signed-untrusted"
	if document.PayloadHash != payloadHash {
		result.State = "invalid"
		return result, fmt.Errorf("signature_payload_mismatch")
	}
	key, keyErr := findTrustedKey(trust, document.PublisherID, document.KeyID)
	if keyErr != nil {
		if trust.RequireSignature {
			result.State = "invalid"
			return result, keyErr
		}
		return result, nil
	}
	publicKey, err := base64.StdEncoding.DecodeString(key.PublicKey)
	if err != nil || len(publicKey) != ed25519.PublicKeySize {
		result.State = "invalid"
		return result, fmt.Errorf("invalid_trusted_public_key")
	}
	signature, err := base64.StdEncoding.DecodeString(document.Signature)
	if err != nil {
		result.State = "invalid"
		return result, fmt.Errorf("invalid_signature_encoding")
	}
	message := signingMessage(document.PublisherID, document.KeyID, document.PayloadHash)
	if !ed25519.Verify(ed25519.PublicKey(publicKey), []byte(message), signature) {
		result.State = "invalid"
		return result, fmt.Errorf("signature_verification_failed")
	}
	result.Trusted = true
	result.State = "signed-valid"
	return result, nil
}

func KeyID(publicKey ed25519.PublicKey) string {
	sum := sha256.Sum256(publicKey)
	return "ed25519:" + hex.EncodeToString(sum[:8])
}

func PublicKeyBase64(publicKey ed25519.PublicKey) string {
	return base64.StdEncoding.EncodeToString(publicKey)
}

func findTrustedKey(trust TrustStore, publisherID, keyID string) (TrustedKey, error) {
	for _, publisher := range trust.Publishers {
		if !strings.EqualFold(strings.TrimSpace(publisher.ID), strings.TrimSpace(publisherID)) {
			continue
		}
		for _, key := range publisher.Keys {
			if key.ID != keyID {
				continue
			}
			if key.Revoked {
				return TrustedKey{}, fmt.Errorf("signing_key_revoked")
			}
			return key, nil
		}
		return TrustedKey{}, fmt.Errorf("signing_key_untrusted")
	}
	return TrustedKey{}, fmt.Errorf("publisher_untrusted")
}

func digestDirectory(root string) ([]byte, string, error) {
	root, err := filepath.Abs(root)
	if err != nil {
		return nil, "", err
	}
	var files []fileDigest
	err = filepath.WalkDir(root, func(path string, entry fs.DirEntry, walkErr error) error {
		if walkErr != nil {
			return walkErr
		}
		if entry.IsDir() {
			return nil
		}
		info, err := entry.Info()
		if err != nil {
			return err
		}
		if !info.Mode().IsRegular() {
			return fmt.Errorf("non-regular file is not signable: %s", path)
		}
		relative, err := filepath.Rel(root, path)
		if err != nil {
			return err
		}
		relative = filepath.ToSlash(relative)
		if strings.EqualFold(relative, SignatureFile) {
			return nil
		}
		data, err := os.ReadFile(path)
		if err != nil {
			return err
		}
		sum := sha256.Sum256(data)
		files = append(files, fileDigest{
			Path: relative, SHA256: hex.EncodeToString(sum[:]), Size: info.Size(),
		})
		return nil
	})
	if err != nil {
		return nil, "", err
	}
	sort.Slice(files, func(i, j int) bool { return files[i].Path < files[j].Path })
	payload, err := json.Marshal(files)
	if err != nil {
		return nil, "", err
	}
	sum := sha256.Sum256(payload)
	return payload, hex.EncodeToString(sum[:]), nil
}

func signingMessage(publisherID, keyID, payloadHash string) string {
	return "ofcm-signature-v1\n" + strings.TrimSpace(publisherID) + "\n" + strings.TrimSpace(keyID) + "\n" + strings.TrimSpace(payloadHash)
}
