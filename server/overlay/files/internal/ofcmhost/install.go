// Package ofcmhost composes the OFCM overlay without changing upstream
// gateway/gameserver entrypoints.
package ofcmhost

import (
	"context"
	"encoding/json"
	"fmt"
	"io"
	"os"
	"path/filepath"

	"rf4server/internal/ofcmmod"
	"rf4server/internal/ofcmplugin"
	"rf4server/internal/ofcmstore"
	"rf4server/internal/store"
)

type Sidecar struct {
	ModID        string
	Host         *ofcmplugin.Host
	Capabilities map[string]bool
}

func (s Sidecar) HasCapability(capability string) bool {
	return s.Capabilities[capability] && s.Host != nil && s.Host.HasCapability(capability)
}

// InstallServerMods scans a OFCM Mods directory and installs every enabled
// Server part. The caller must apply ofcmschema first.
func InstallServerMods(
	ctx context.Context,
	db *store.DB,
	modsDirectory string,
	options ofcmmod.ScanOptions,
) ([]ofcmmod.Package, error) {
	if db == nil || db.SQL == nil {
		return nil, fmt.Errorf("database is required")
	}
	if modsDirectory == "" {
		return nil, nil
	}
	scan, err := ofcmmod.Scan(modsDirectory, options)
	if err != nil {
		return nil, err
	}
	disabled, err := ofcmmod.LoadDisabledModIDs(modsDirectory)
	if err != nil {
		return nil, fmt.Errorf("load OFCM disabled mods: %w", err)
	}
	repo := ofcmstore.New(db)
	installed := make([]ofcmmod.Package, 0, len(scan.Packages))
	for _, pkg := range scan.Packages {
		if disabled[pkg.Manifest.ID] || pkg.Manifest.Server == nil || !pkg.Manifest.Server.Enabled {
			if _, err := db.SQL.ExecContext(ctx, "UPDATE ofcm_mod_install SET enabled=0 WHERE mod_id=?", pkg.Manifest.ID); err != nil {
				return nil, fmt.Errorf("disable %s: %w", pkg.Manifest.ID, err)
			}
			continue
		}
		if err := repo.InstallPackage(ctx, pkg); err != nil {
			return nil, fmt.Errorf("install %s: %w", pkg.Manifest.ID, err)
		}
		installed = append(installed, pkg)
	}
	// Only a successful full scan is authoritative. An explicit single-package
	// import must not disable neighbouring maps. Keep saves, purchases and overrides.
	if _, statErr := os.Stat(filepath.Join(modsDirectory, "mod.json")); os.IsNotExist(statErr) {
		ids := make([]string, 0, len(installed))
		for _, pkg := range installed {
			ids = append(ids, pkg.Manifest.ID)
		}
		raw, err := json.Marshal(ids)
		if err != nil {
			return nil, err
		}
		_, err = db.SQL.ExecContext(ctx, `UPDATE ofcm_mod_install AS mi SET enabled=0
   WHERE mi.enabled=1 AND mi.mod_id NOT IN (SELECT value FROM json_each(?))
   AND EXISTS(SELECT 1 FROM ofcm_content_definition d WHERE d.mod_id=mi.mod_id
      AND d.content_hash=COALESCE(NULLIF(mi.contract_hash,''),mi.server_hash)
      AND d.kind='map' AND json_extract(d.properties_json,'$.travelMode')='independent')`, string(raw))
		if err != nil {
			return nil, fmt.Errorf("reconcile OFCM water directory: %w", err)
		}
	}
	return installed, nil
}

// StartSidecars launches every Server Mod that declares server.entry.
func StartSidecars(
	ctx context.Context,
	packages []ofcmmod.Package,
	stderr io.Writer,
) ([]Sidecar, error) {
	sidecars := make([]Sidecar, 0)
	for _, pkg := range packages {
		if pkg.Manifest.Server == nil || !pkg.Manifest.Server.Enabled || pkg.Manifest.Server.Entry == "" {
			continue
		}
		entry := filepath.Join(pkg.Manifest.Directory, filepath.FromSlash(pkg.Manifest.Server.Entry))
		host, err := ofcmplugin.Start(
			ctx,
			entry,
			nil,
			os.Environ(),
			ofcmplugin.HandshakeRequest{
				Protocol: ofcmplugin.Protocol,
				ModID:    pkg.Manifest.ID,
				Version:  pkg.Manifest.Version,
			},
			stderr,
		)
		if err != nil {
			closeSidecars(sidecars)
			return nil, fmt.Errorf("start sidecar %s: %w", pkg.Manifest.ID, err)
		}
		approved := make(map[string]bool, len(pkg.Manifest.Server.Capabilities))
		for _, capability := range pkg.Manifest.Server.Capabilities {
			approved[capability] = true
		}
		sidecars = append(sidecars, Sidecar{
			ModID: pkg.Manifest.ID, Host: host, Capabilities: approved,
		})
	}
	return sidecars, nil
}

func CloseSidecars(sidecars []Sidecar) {
	closeSidecars(sidecars)
}

func closeSidecars(sidecars []Sidecar) {
	for _, sidecar := range sidecars {
		if sidecar.Host != nil {
			_ = sidecar.Host.Close()
		}
	}
}
