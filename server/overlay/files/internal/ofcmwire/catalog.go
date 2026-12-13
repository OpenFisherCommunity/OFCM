// Package ofcmwire reads the same config_wire catalog for the simulator and SDK.
package ofcmwire

import (
	"crypto/sha1"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"fmt"
	"os"
	"path/filepath"
	"strconv"
	"strings"
)

const (
	maxConfigWireIndexBytes = 1 << 20
	maxConfigWireTypeBytes  = 128 << 20
)

type configWireIndex struct {
	Versions []string `json:"versions"`
	Types    map[string]struct {
		SHA1  string `json:"sha1"`
		Bytes int64  `json:"bytes"`
	} `json:"types"`
}

type Catalog struct {
	Directory   string
	ModID       string
	Fingerprint string
	Versions    [][]byte
	Blobs       map[int][]byte
}

// Load validates the index and all nine payloads before returning a catalog.
func Load(directory, owner string) (*Catalog, error) {
	root, err := filepath.Abs(strings.TrimSpace(directory))
	if err != nil {
		return nil, err
	}
	root, err = filepath.EvalSymlinks(root)
	if err != nil {
		return nil, err
	}
	info, err := os.Stat(root)
	if err != nil {
		return nil, err
	}
	if !info.IsDir() {
		return nil, fmt.Errorf("not a directory")
	}

	indexRaw, err := readConfigWireFile(root, "index.json", maxConfigWireIndexBytes)
	if err != nil {
		return nil, err
	}
	var index configWireIndex
	decoder := json.NewDecoder(strings.NewReader(string(indexRaw)))
	decoder.DisallowUnknownFields()
	if err := decoder.Decode(&index); err != nil {
		return nil, fmt.Errorf("parse index.json: %w", err)
	}
	if len(index.Versions) != 9 {
		return nil, fmt.Errorf("index.json versions must contain exactly 9 entries")
	}
	if len(index.Types) != 9 {
		return nil, fmt.Errorf("index.json types must contain exactly 9 entries")
	}

	catalog := &Catalog{
		Directory: root,
		ModID:     owner,
		Versions:  make([][]byte, 9),
		Blobs:     make(map[int][]byte, 9),
	}
	hasher := sha256.New()
	writeConfigWireField(hasher, "rf4-ofcm-config-wire-v1")
	writeConfigWireField(hasher, hex.EncodeToString(sha256Bytes(indexRaw)))
	for typ := 1; typ <= 9; typ++ {
		meta, ok := index.Types[strconv.Itoa(typ)]
		if !ok {
			return nil, fmt.Errorf("index.json missing type %d", typ)
		}
		expectedSHA1 := strings.ToLower(strings.TrimSpace(meta.SHA1))
		if len(expectedSHA1) != 40 || !isLowerHex(expectedSHA1) {
			return nil, fmt.Errorf("type %d has invalid SHA1", typ)
		}
		if meta.Bytes <= 0 || meta.Bytes > maxConfigWireTypeBytes {
			return nil, fmt.Errorf("type %d has invalid byte length %d", typ, meta.Bytes)
		}
		name := fmt.Sprintf("type_%d.bin", typ)
		blob, err := readConfigWireFile(root, name, maxConfigWireTypeBytes)
		if err != nil {
			return nil, err
		}
		if int64(len(blob)) != meta.Bytes {
			return nil, fmt.Errorf("%s size mismatch: expected %d, got %d", name, meta.Bytes, len(blob))
		}
		sum := sha1.Sum(blob)
		actualSHA1 := hex.EncodeToString(sum[:])
		if actualSHA1 != expectedSHA1 {
			return nil, fmt.Errorf("%s SHA1 mismatch: expected %s, got %s", name, expectedSHA1, actualSHA1)
		}
		if !strings.EqualFold(index.Versions[typ-1], actualSHA1) {
			return nil, fmt.Errorf("index.json version[%d] does not match %s", typ-1, name)
		}
		catalog.Versions[typ-1] = []byte(expectedSHA1)
		catalog.Blobs[typ] = blob
		writeConfigWireField(hasher, name)
		writeConfigWireField(hasher, strconv.Itoa(len(blob)))
		writeConfigWireField(hasher, expectedSHA1)
	}
	catalog.Fingerprint = hex.EncodeToString(hasher.Sum(nil))
	return catalog, nil
}

func readConfigWireFile(root, relative string, limit int64) ([]byte, error) {
	candidate := filepath.Join(root, filepath.FromSlash(relative))
	candidate, err := filepath.Abs(candidate)
	if err != nil {
		return nil, err
	}
	rel, err := filepath.Rel(root, candidate)
	if err != nil || rel == ".." || strings.HasPrefix(rel, ".."+string(filepath.Separator)) || filepath.IsAbs(rel) {
		return nil, fmt.Errorf("config_wire path escapes directory: %s", relative)
	}
	info, err := os.Lstat(candidate)
	if err != nil {
		return nil, err
	}
	if info.Mode()&os.ModeSymlink != 0 || !info.Mode().IsRegular() {
		return nil, fmt.Errorf("config_wire file is not a regular file: %s", relative)
	}
	if info.Size() <= 0 || info.Size() > limit {
		return nil, fmt.Errorf("config_wire file size out of range: %s (%d)", relative, info.Size())
	}
	data, err := os.ReadFile(candidate)
	if err != nil {
		return nil, err
	}
	return data, nil
}

func sha256Bytes(data []byte) []byte {
	sum := sha256.Sum256(data)
	return sum[:]
}

func isLowerHex(value string) bool {
	for _, ch := range value {
		if (ch < '0' || ch > '9') && (ch < 'a' || ch > 'f') {
			return false
		}
	}
	return true
}

func writeConfigWireField(hasher interface{ Write([]byte) (int, error) }, value string) {
	var size [4]byte
	length := uint32(len(value))
	size[0] = byte(length >> 24)
	size[1] = byte(length >> 16)
	size[2] = byte(length >> 8)
	size[3] = byte(length)
	_, _ = hasher.Write(size[:])
	_, _ = hasher.Write([]byte(value))
}
