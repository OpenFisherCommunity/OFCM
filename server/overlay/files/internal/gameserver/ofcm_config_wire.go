package gameserver

import (
	"fmt"
	"os"
	"path/filepath"
	"sort"
	"strings"
	"sync"

	"rf4server/internal/ofcmmod"
	"rf4server/internal/ofcmwire"
)

const configWireDirectoryEnv = "RF4_CONFIG_WIRE_DIR"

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
	catalog *ofcmwire.Catalog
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
		catalog, err := ofcmwire.Load(explicit, "env:"+configWireDirectoryEnv)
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
		catalog *ofcmwire.Catalog
	}, 0, len(candidates))
	var validationWarnings []string
	for _, item := range candidates {
		catalog, err := ofcmwire.Load(item.dir, item.modID)
		if err != nil {
			validationWarnings = append(validationWarnings, fmt.Sprintf("%s: %v", item.modID, err))
			continue
		}
		catalog.ModID = item.modID
		valid = append(valid, struct {
			candidate
			catalog *ofcmwire.Catalog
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

func statusForCatalog(catalog *ofcmwire.Catalog, source, modID string) ConfigWireStatus {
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

func setConfigWireCatalog(catalog *ofcmwire.Catalog) {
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
