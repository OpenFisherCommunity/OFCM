package ofcmmod

import (
	"errors"
	"fmt"
	"os"
	"path/filepath"
	"sort"
	"strings"
)

type ScanOptions struct {
	OfcmAPIVersion      string
	GameVersion         string
	SupportedProtocols  []string
	AllowedCapabilities []string
}

type Package struct {
	Manifest     *Manifest
	ContractHash string
	ServerHash   string
}

type ScanResult struct {
	Packages []Package
	Order    []string
}

type packageNode struct {
	Package
	dependencies []string
	loadAfter    []string
}

// Scan discovers mod packages under root and validates server-side install
// constraints. A root containing mod.json is treated as a single package.
func Scan(root string, options ScanOptions) (*ScanResult, error) {
	if strings.TrimSpace(root) == "" {
		return nil, fmt.Errorf("mods directory is required")
	}
	rootAbs, err := filepath.Abs(root)
	if err != nil {
		return nil, err
	}
	dirs, err := packageDirectories(rootAbs)
	if err != nil {
		return nil, err
	}
	if len(dirs) == 0 {
		return &ScanResult{}, nil
	}

	protocols := stringSet(options.SupportedProtocols)
	if len(protocols) == 0 {
		protocols[DefaultServerProtocol] = struct{}{}
	}
	capabilities := stringSet(options.AllowedCapabilities)

	nodes := make(map[string]*packageNode, len(dirs))
	ordered := make([]*packageNode, 0, len(dirs))
	for _, dir := range dirs {
		manifest, err := Load(dir)
		if err != nil {
			return nil, fmt.Errorf("load %s: %w", dir, err)
		}
		if existing, ok := nodes[manifest.ID]; ok {
			return nil, fmt.Errorf("duplicate mod id %q in %s and %s", manifest.ID, existing.Manifest.Directory, dir)
		}
		if err := validatePackage(manifest, options); err != nil {
			return nil, fmt.Errorf("mod %s: %w", manifest.ID, err)
		}
		contract, err := ContractHash(manifest)
		if err != nil {
			return nil, fmt.Errorf("mod %s contract: %w", manifest.ID, err)
		}
		server, err := ServerHash(manifest)
		if err != nil {
			return nil, fmt.Errorf("mod %s server: %w", manifest.ID, err)
		}
		if manifest.Server != nil && manifest.Server.Enabled {
			if _, ok := protocols[manifest.Server.Protocol]; !ok {
				return nil, fmt.Errorf("mod %s uses unsupported server protocol %s", manifest.ID, manifest.Server.Protocol)
			}
			if len(capabilities) > 0 {
				for _, capability := range manifest.Server.Capabilities {
					if _, ok := capabilities[capability]; !ok {
						return nil, fmt.Errorf("mod %s requests unsupported capability %s", manifest.ID, capability)
					}
				}
			}
		}
		node := &packageNode{
			Package: Package{
				Manifest:     manifest,
				ContractHash: contract,
				ServerHash:   server,
			},
			dependencies: append([]string(nil), manifest.Dependencies...),
			loadAfter:    append([]string(nil), manifest.LoadAfter...),
		}
		nodes[manifest.ID] = node
		ordered = append(ordered, node)
	}

	for _, node := range ordered {
		for _, dependency := range append(node.dependencies, node.loadAfter...) {
			if dependency == "" || dependency == node.Manifest.ID {
				continue
			}
			if _, ok := nodes[dependency]; !ok {
				if contains(node.dependencies, dependency) {
					return nil, fmt.Errorf("mod %s is missing dependency %s", node.Manifest.ID, dependency)
				}
			}
		}
	}
	order, err := topologicalOrder(nodes)
	if err != nil {
		return nil, err
	}
	out := make([]Package, 0, len(order))
	for _, id := range order {
		out = append(out, nodes[id].Package)
	}
	return &ScanResult{Packages: out, Order: order}, nil
}

func packageDirectories(root string) ([]string, error) {
	if _, err := os.Stat(filepath.Join(root, "mod.json")); err == nil {
		return []string{root}, nil
	}
	entries, err := os.ReadDir(root)
	if err != nil {
		if errors.Is(err, os.ErrNotExist) {
			return nil, fmt.Errorf("mods directory does not exist: %s", root)
		}
		return nil, err
	}
	dirs := make([]string, 0, len(entries))
	for _, entry := range entries {
		if !entry.IsDir() || strings.HasPrefix(entry.Name(), ".") {
			continue
		}
		dir := filepath.Join(root, entry.Name())
		if _, err := os.Stat(filepath.Join(dir, "mod.json")); err == nil {
			dirs = append(dirs, dir)
		}
	}
	sort.Strings(dirs)
	return dirs, nil
}

// A single configured version remains an exact pin. A host upgrading a
// world can explicitly keep the previous contract available to old mods.
func acceptsAPI(allowed, requested string) bool {
	if allowed == "" || requested == "" || requested == "*" {
		return true
	}
	for version := range strings.SplitSeq(allowed, ",") {
		if strings.TrimSpace(version) == requested {
			return true
		}
	}
	return false
}

func validatePackage(manifest *Manifest, options ScanOptions) error {
	if !acceptsAPI(options.OfcmAPIVersion, manifest.APIVersion) {
		return fmt.Errorf("apiVersion %s is not supported by OFCM %s", manifest.APIVersion, options.OfcmAPIVersion)
	}
	if options.GameVersion != "" && manifest.GameVersion != "" && manifest.GameVersion != "*" &&
		manifest.GameVersion != options.GameVersion {
		return fmt.Errorf("gameVersion %s does not match server %s", manifest.GameVersion, options.GameVersion)
	}
	// Server packages may intentionally contain only the server/shared sides of
	// a dual-sided Mod. Client files are validated and hashed by the OFCM client
	// on the machine that actually owns them; requiring them here would force
	// every map/server package to duplicate large client-only resources.
	serverFiles := append([]string(nil), manifest.ServerContentFiles()...)
	for _, relative := range serverFiles {
		if err := requirePackageFile(manifest.Directory, relative); err != nil {
			return err
		}
	}
	if manifest.Server != nil && manifest.Server.Entry != "" {
		if err := requirePackageFile(manifest.Directory, manifest.Server.Entry); err != nil {
			return err
		}
	}
	if manifest.Shared != nil {
		if err := requirePackageFile(manifest.Directory, manifest.Shared.ContractFile); err != nil {
			return err
		}
		for _, relative := range manifest.Shared.Files {
			if err := requirePackageFile(manifest.Directory, relative); err != nil {
				return err
			}
		}
	}
	return nil
}

// ServerContentFiles is a convenience helper for the common server-side file set.
func (m *Manifest) ServerContentFiles() []string {
	if m == nil || m.Server == nil || !m.Server.Enabled {
		return nil
	}
	return append([]string(nil), m.Server.ContentFiles...)
}

func requirePackageFile(root string, relative string) error {
	full, err := packageFile(root, relative)
	if err != nil {
		return err
	}
	if info, err := os.Stat(full); err != nil || info.IsDir() {
		return fmt.Errorf("package file not found: %s", relative)
	}
	return nil
}

func stringSet(values []string) map[string]struct{} {
	out := make(map[string]struct{}, len(values))
	for _, value := range values {
		value = strings.TrimSpace(value)
		if value != "" {
			out[value] = struct{}{}
		}
	}
	return out
}

func contains(values []string, target string) bool {
	for _, value := range values {
		if value == target {
			return true
		}
	}
	return false
}

func topologicalOrder(nodes map[string]*packageNode) ([]string, error) {
	state := make(map[string]uint8, len(nodes))
	var order []string
	var visit func(string) error
	visit = func(id string) error {
		if state[id] == 1 {
			return fmt.Errorf("mod dependency cycle at %s", id)
		}
		if state[id] == 2 {
			return nil
		}
		node, ok := nodes[id]
		if !ok {
			return nil
		}
		state[id] = 1
		requirements := append([]string{}, node.dependencies...)
		requirements = append(requirements, node.loadAfter...)
		sort.Strings(requirements)
		for _, dependency := range requirements {
			if _, exists := nodes[dependency]; !exists {
				continue
			}
			if err := visit(dependency); err != nil {
				return err
			}
		}
		state[id] = 2
		order = append(order, id)
		return nil
	}
	ids := make([]string, 0, len(nodes))
	for id := range nodes {
		ids = append(ids, id)
	}
	sort.Strings(ids)
	for _, id := range ids {
		if err := visit(id); err != nil {
			return nil, err
		}
	}
	return order, nil
}
