package gameserver

import (
	"crypto/sha1"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"fmt"
	"os"
	"path/filepath"
	"sort"
	"strconv"
	"strings"
	"sync"

	"rf4server/internal/ofcmmod"
)

const configWireDirectoryEnv = "RF4_CONFIG_WIRE_DIR"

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

type configWireCatalog struct {
	Directory   string
	ModID       string
	Fingerprint string
	Versions    [][]byte
	Blobs       map[int][]byte
}

// ConfigWireStatus describes which global wire source the gameserver selected.
type ConfigWireStatus struct {
	Source      string
	Directory   string
	ModID       string
	Fingerprint string
	Warning     string
}

var configWireRuntime struct {
	sync.RWMutex
	catalog *configWireCatalog
}

// ConfigureConfigWire selects one deterministic global config_wire source.
//
// Resolution order:
//  1. RF4_CONFIG_WIRE_DIR, when set;
//  2. enabled Mods declaring server.configWireDirectory;
//  3. the embedded OFCM baseline.
//
// Multiple Mods may declare the same wire bytes, but conflicting declarations are
// rejected instead of depending on filesystem or load order. An invalid override
// falls back to the embedded baseline with an explicit status warning.
func ConfigureConfigWire(modsDirectory string) (ConfigWireStatus, error) {
	if explicit := strings.TrimSpace(os.Getenv(configWireDirectoryEnv)); explicit != "" {
		catalog, err := loadConfigWireCatalog(explicit, "env:"+configWireDirectoryEnv)
		if err != nil {
			setConfigWireCatalog(nil)
			return ConfigWireStatus{
				Source:    "embedded",
				Directory: explicit,
				Warning:   fmt.Sprintf("%s override rejected; using embedded config_wire: %v", configWireDirectoryEnv, err),
			}, nil
		}
		setConfigWireCatalog(catalog)
		return statusForCatalog(catalog, "env", ""), nil
	}

	if strings.TrimSpace(modsDirectory) == "" {
		setConfigWireCatalog(nil)
		return ConfigWireStatus{Source: "embedded"}, nil
	}
	scan, err := ofcmmod.Scan(modsDirectory, ofcmmod.ScanOptions{})
	if err != nil {
		return ConfigWireStatus{}, fmt.Errorf("scan server config_wire declarations: %w", err)
	}
	disabled, err := ofcmmod.LoadDisabledModIDs(modsDirectory)
	if err != nil {
		return ConfigWireStatus{}, fmt.Errorf("load disabled Mods for config_wire: %w", err)
	}

	type candidate struct {
		modID string
		dir   string
	}
	var candidates []candidate
	for _, pkg := range scan.Packages {
		manifest := pkg.Manifest
		if manifest == nil || manifest.Server == nil || !manifest.Server.Enabled ||
			disabled[manifest.ID] || strings.TrimSpace(manifest.Server.ConfigWireDirectory) == "" {
			continue
		}
		dir := filepath.Join(manifest.Directory, filepath.FromSlash(manifest.Server.ConfigWireDirectory))
		candidates = append(candidates, candidate{modID: manifest.ID, dir: dir})
	}
	sort.Slice(candidates, func(i, j int) bool { return candidates[i].modID < candidates[j].modID })

	if len(candidates) == 0 {
		setConfigWireCatalog(nil)
		return ConfigWireStatus{Source: "embedded"}, nil
	}

	valid := make([]struct {
		candidate
		catalog *configWireCatalog
	}, 0, len(candidates))
	var validationWarnings []string
	for _, item := range candidates {
		catalog, err := loadConfigWireCatalog(item.dir, item.modID)
		if err != nil {
			validationWarnings = append(validationWarnings, fmt.Sprintf("%s: %v", item.modID, err))
			continue
		}
		catalog.ModID = item.modID
		valid = append(valid, struct {
			candidate
			catalog *configWireCatalog
		}{candidate: item, catalog: catalog})
	}
	if len(valid) == 0 {
		setConfigWireCatalog(nil)
		return ConfigWireStatus{
			Source:  "embedded",
			Warning: "all Mod config_wire declarations were invalid; using embedded baseline: " + strings.Join(validationWarnings, "; "),
		}, nil
	}
	reference := valid[0]
	for _, item := range valid[1:] {
		if item.catalog.Fingerprint != reference.catalog.Fingerprint {
			setConfigWireCatalog(nil)
			return ConfigWireStatus{}, fmt.Errorf(
				"config_wire conflict: %s declares %s from %s, but %s declares %s from %s",
				reference.modID, reference.catalog.Fingerprint, reference.dir,
				item.modID, item.catalog.Fingerprint, item.dir)
		}
	}
	setConfigWireCatalog(reference.catalog)
	status := statusForCatalog(reference.catalog, "mod", reference.modID)
	if len(validationWarnings) > 0 {
		status.Warning = "ignored invalid duplicate declarations: " + strings.Join(validationWarnings, "; ")
	}
	return status, nil
}

func statusForCatalog(catalog *configWireCatalog, source, modID string) ConfigWireStatus {
	if catalog == nil {
		return ConfigWireStatus{Source: "embedded"}
	}
	return ConfigWireStatus{
		Source:      source,
		Directory:   catalog.Directory,
		ModID:       modID,
		Fingerprint: catalog.Fingerprint,
	}
}

func setConfigWireCatalog(catalog *configWireCatalog) {
	configWireRuntime.Lock()
	configWireRuntime.catalog = catalog
	configWireRuntime.Unlock()
}

func configuredConfigBlob(typ int) ([]byte, bool, error) {
	if typ < 1 || typ > 9 {
		return nil, true, fmt.Errorf("类型越界 %d", typ)
	}
	configWireRuntime.RLock()
	catalog := configWireRuntime.catalog
	if catalog == nil {
		configWireRuntime.RUnlock()
		return nil, false, nil
	}
	blob, ok := catalog.Blobs[typ]
	configWireRuntime.RUnlock()
	if !ok {
		return nil, true, fmt.Errorf("config_wire 缺少 type_%d.bin", typ)
	}
	return append([]byte(nil), blob...), true, nil
}

func configuredConfigVersions() ([][]byte, bool) {
	configWireRuntime.RLock()
	catalog := configWireRuntime.catalog
	if catalog == nil {
		configWireRuntime.RUnlock()
		return nil, false
	}
	versions := make([][]byte, len(catalog.Versions))
	for i, version := range catalog.Versions {
		versions[i] = append([]byte(nil), version...)
	}
	configWireRuntime.RUnlock()
	return versions, true
}

func loadConfigWireCatalog(directory, owner string) (*configWireCatalog, error) {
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

	catalog := &configWireCatalog{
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
