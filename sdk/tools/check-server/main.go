// Command check-server validates one staged package without starting a sidecar,
// reading the live simulator configuration or resolving external dependencies.
package main

import (
	"encoding/json"
	"fmt"
	"os"
	"path/filepath"

	"rf4server/internal/ofcmmod"
	"rf4server/internal/ofcmwire"
)

func main() {
	if len(os.Args) != 2 {
		fmt.Fprintln(os.Stderr, "usage: check-server <staged-mod-directory>")
		os.Exit(2)
	}
	report, err := inspect(os.Args[1])
	if err == nil {
		err = json.NewEncoder(os.Stdout).Encode(report)
	}
	if err != nil {
		fmt.Fprintln(os.Stderr, err)
		os.Exit(1)
	}
}

func inspect(dir string) (map[string]string, error) {
	manifest, err := ofcmmod.Load(dir)
	if err != nil {
		return nil, err
	}
	result := make(map[string]string)
	if manifest.Shared != nil {
		digest, err := ofcmmod.ContractHash(manifest)
		if err != nil {
			return nil, err
		}
		result["contractHash"] = digest
	}
	server := manifest.Server
	if server == nil || !server.Enabled {
		return result, nil
	}
	if server.Protocol != ofcmmod.DefaultServerProtocol {
		return nil, fmt.Errorf("unsupported server.protocol %q", server.Protocol)
	}
	if _, err := ofcmmod.LoadContent(manifest); err != nil {
		return nil, fmt.Errorf("server.contentFiles: %w", err)
	}
	if server.ConfigWireDirectory != "" {
		catalog, err := ofcmwire.Load(filepath.Join(dir, filepath.FromSlash(server.ConfigWireDirectory)), manifest.ID)
		if err != nil {
			return nil, fmt.Errorf("server.configWireDirectory: %w", err)
		}
		result["configWireFingerprint"] = catalog.Fingerprint
	}
	digest, err := ofcmmod.ServerHash(manifest)
	if err != nil {
		return nil, err
	}
	result["serverHash"] = digest
	return result, nil
}
