// Package ofcmmod defines the server-side view of a dual-sided OFCM mod package.
// It is intentionally independent from gateway/gameserver so the OFCM overlay can be
// built and tested without merging upstream main.
package ofcmmod

import (
	"encoding/hex"
	"encoding/json"
	"fmt"
	"os"
	"path/filepath"
	"regexp"
	"strings"

	"rf4server/internal/ofcmcontent"
)

const DefaultServerProtocol = "ofcm.mod.v1"

type ClientPart struct {
	Enabled      bool             `json:"enabled"`
	Runtime      string           `json:"runtime,omitempty"`
	Entry        string           `json:"entry,omitempty"`
	EntryType    string           `json:"entryType,omitempty"`
	NativeEntry  string           `json:"nativeEntry,omitempty"`
	ContentFiles []string         `json:"contentFiles,omitempty"`
	Capabilities []string         `json:"capabilities,omitempty"`
	Hooks        []HookDescriptor `json:"hooks,omitempty"`
}

// Match the client loader: omitting client.enabled enables the client part.
func (c *ClientPart) UnmarshalJSON(data []byte) error {
	type plain ClientPart
	v := plain{Enabled: true}
	if err := json.Unmarshal(data, &v); err != nil {
		return err
	}
	*c = ClientPart(v)
	return nil
}

type HookDescriptor struct {
	ID       string `json:"id"`
	Module   string `json:"module"`
	Export   string `json:"export,omitempty"`
	RVA      string `json:"rva,omitempty"`
	Pattern  string `json:"pattern,omitempty"`
	Prologue string `json:"prologue,omitempty"`
	Mode     string `json:"mode,omitempty"`
}

var modIDPattern = regexp.MustCompile(`^[a-z0-9][a-z0-9._-]{2,127}$`)

// Manifest is the server-relevant portion of a mod.json package manifest.
type Manifest struct {
	RequiresRuntime  *ofcmcontent.RuntimeRequirements `json:"requiresRuntime,omitempty"`
	ID               string                           `json:"id"`
	Name             string                           `json:"name,omitempty"`
	Version          string                           `json:"version"`
	APIVersion       string                           `json:"apiVersion,omitempty"`
	GameVersion      string                           `json:"gameVersion,omitempty"`
	Scope            string                           `json:"scope,omitempty"`
	Runtime          string                           `json:"runtime,omitempty"`
	NativeEntry      string                           `json:"nativeEntry,omitempty"`
	Hooks            []HookDescriptor                 `json:"hooks,omitempty"`
	Client           *ClientPart                      `json:"client,omitempty"`
	ContentFiles     []string                         `json:"contentFiles,omitempty"`
	Dependencies     []string                         `json:"dependencies,omitempty"`
	LoadAfter        []string                         `json:"loadAfter,omitempty"`
	Capabilities     []string                         `json:"capabilities,omitempty"`
	Server           *ServerPart                      `json:"server,omitempty"`
	Shared           *SharedPart                      `json:"shared,omitempty"`
	Directory        string                           `json:"-"`
	ManifestPath     string                           `json:"-"`
	ClientEntryAsset string                           `json:"entryAssembly,omitempty"`
}

type ServerPart struct {
	Enabled                   bool              `json:"enabled"`
	Required                  bool              `json:"required"`
	Protocol                  string            `json:"protocol,omitempty"`
	Runtime                   string            `json:"runtime,omitempty"`
	Entry                     string            `json:"entry,omitempty"`
	ContentFiles              []string          `json:"contentFiles,omitempty"`
	Capabilities              []string          `json:"capabilities,omitempty"`
	ExpectedClientContentHash string            `json:"expectedClientContentHash,omitempty"`
	StateSchemaVersion        int               `json:"stateSchemaVersion,omitempty"`
	ConfigWireDirectory       string            `json:"configWireDirectory,omitempty"`
	Settings                  map[string]string `json:"settings,omitempty"`
}

func (s *ServerPart) UnmarshalJSON(data []byte) error {
	type serverPartJSON struct {
		Enabled                   *bool             `json:"enabled"`
		Required                  *bool             `json:"required"`
		Protocol                  string            `json:"protocol,omitempty"`
		Runtime                   string            `json:"runtime,omitempty"`
		Entry                     string            `json:"entry,omitempty"`
		ContentFiles              []string          `json:"contentFiles,omitempty"`
		Capabilities              []string          `json:"capabilities,omitempty"`
		ExpectedClientContentHash string            `json:"expectedClientContentHash,omitempty"`
		StateSchemaVersion        int               `json:"stateSchemaVersion,omitempty"`
		ConfigWireDirectory       string            `json:"configWireDirectory,omitempty"`
		Settings                  map[string]string `json:"settings,omitempty"`
	}
	var raw serverPartJSON
	if err := json.Unmarshal(data, &raw); err != nil {
		return err
	}
	*s = ServerPart{
		Enabled:                   raw.Enabled == nil || *raw.Enabled,
		Required:                  raw.Required == nil || *raw.Required,
		Protocol:                  raw.Protocol,
		Runtime:                   raw.Runtime,
		Entry:                     raw.Entry,
		ContentFiles:              raw.ContentFiles,
		Capabilities:              raw.Capabilities,
		ExpectedClientContentHash: raw.ExpectedClientContentHash,
		StateSchemaVersion:        raw.StateSchemaVersion,
		ConfigWireDirectory:       raw.ConfigWireDirectory,
		Settings:                  raw.Settings,
	}
	return nil
}

type SharedPart struct {
	ContractFile    string   `json:"contractFile,omitempty"`
	ContractVersion int      `json:"contractVersion,omitempty"`
	Files           []string `json:"files,omitempty"`
}

// Load reads <directory>/mod.json and validates server-side path boundaries.
func Load(directory string) (*Manifest, error) {
	if strings.TrimSpace(directory) == "" {
		return nil, fmt.Errorf("mod directory is required")
	}
	root, err := filepath.Abs(directory)
	if err != nil {
		return nil, err
	}
	path := filepath.Join(root, "mod.json")
	data, err := os.ReadFile(path)
	if err != nil {
		return nil, fmt.Errorf("read mod manifest: %w", err)
	}

	var manifest Manifest
	if err := json.Unmarshal(data, &manifest); err != nil {
		return nil, fmt.Errorf("parse mod manifest: %w", err)
	}
	manifest.Directory = root
	manifest.ManifestPath = path
	normalize(&manifest)
	if err := validate(&manifest); err != nil {
		return nil, err
	}
	if _, err := packageRuntime(&manifest, nil); err != nil {
		return nil, err
	}
	return &manifest, nil
}

func normalize(manifest *Manifest) {
	manifest.ID = strings.TrimSpace(manifest.ID)
	manifest.Name = strings.TrimSpace(manifest.Name)
	manifest.Version = strings.TrimSpace(manifest.Version)
	manifest.APIVersion = strings.TrimSpace(manifest.APIVersion)
	manifest.GameVersion = strings.TrimSpace(manifest.GameVersion)
	manifest.Scope = strings.ToLower(strings.TrimSpace(manifest.Scope))
	if manifest.Scope == "" {
		manifest.Scope = "player"
	}
	manifest.Runtime = strings.ToLower(strings.TrimSpace(manifest.Runtime))
	manifest.NativeEntry = strings.TrimSpace(manifest.NativeEntry)
	for index := range manifest.Hooks {
		hook := &manifest.Hooks[index]
		hook.ID = strings.TrimSpace(hook.ID)
		hook.Module = strings.TrimSpace(hook.Module)
		hook.Export = strings.TrimSpace(hook.Export)
		hook.RVA = strings.TrimSpace(hook.RVA)
		hook.Pattern = strings.TrimSpace(hook.Pattern)
		hook.Prologue = strings.TrimSpace(hook.Prologue)
		hook.Mode = strings.ToLower(strings.TrimSpace(hook.Mode))
	}
	if manifest.Client != nil {
		manifest.Client.Runtime = strings.ToLower(strings.TrimSpace(manifest.Client.Runtime))
		manifest.Client.Entry = strings.TrimSpace(manifest.Client.Entry)
		manifest.Client.EntryType = strings.TrimSpace(manifest.Client.EntryType)
		manifest.Client.NativeEntry = strings.TrimSpace(manifest.Client.NativeEntry)
		manifest.Client.ContentFiles = cleanStrings(manifest.Client.ContentFiles)
		manifest.Client.Capabilities = cleanStrings(manifest.Client.Capabilities)
		for index := range manifest.Client.Hooks {
			hook := &manifest.Client.Hooks[index]
			hook.ID = strings.TrimSpace(hook.ID)
			hook.Module = strings.TrimSpace(hook.Module)
			hook.Export = strings.TrimSpace(hook.Export)
			hook.RVA = strings.TrimSpace(hook.RVA)
			hook.Pattern = strings.TrimSpace(hook.Pattern)
			hook.Prologue = strings.TrimSpace(hook.Prologue)
			hook.Mode = strings.ToLower(strings.TrimSpace(hook.Mode))
		}
		if manifest.Client.Runtime == "" {
			manifest.Client.Runtime = "auto"
		}
	}
	if manifest.Runtime == "" {
		switch {
		case manifest.Client != nil && manifest.Client.Entry != "":
			manifest.Runtime = "managed"
		case manifest.Client != nil && manifest.Client.NativeEntry != "":
			manifest.Runtime = "native"
		case len(manifest.ContentFiles) > 0 || (manifest.Client != nil && len(manifest.Client.ContentFiles) > 0):
			manifest.Runtime = "declarative"
		default:
			manifest.Runtime = "none"
		}
	}
	manifest.ContentFiles = cleanStrings(manifest.ContentFiles)
	manifest.Dependencies = cleanStrings(manifest.Dependencies)
	manifest.LoadAfter = cleanStrings(manifest.LoadAfter)
	manifest.Capabilities = cleanStrings(manifest.Capabilities)
	manifest.ClientEntryAsset = strings.TrimSpace(manifest.ClientEntryAsset)
	if manifest.ClientEntryAsset == "" && manifest.Client != nil {
		manifest.ClientEntryAsset = manifest.Client.Entry
	}

	if manifest.Server != nil {
		manifest.Server.Protocol = strings.TrimSpace(manifest.Server.Protocol)
		manifest.Server.Runtime = strings.ToLower(strings.TrimSpace(manifest.Server.Runtime))
		if manifest.Server.Runtime == "" {
			if manifest.Server.Entry != "" {
				manifest.Server.Runtime = "sidecar"
			} else {
				manifest.Server.Runtime = "none"
			}
		}
		if manifest.Server.Protocol == "" {
			manifest.Server.Protocol = DefaultServerProtocol
		}
		manifest.Server.Entry = strings.TrimSpace(manifest.Server.Entry)
		manifest.Server.ContentFiles = cleanStrings(manifest.Server.ContentFiles)
		manifest.Server.Capabilities = cleanStrings(manifest.Server.Capabilities)
		manifest.Server.ExpectedClientContentHash = strings.ToLower(strings.TrimSpace(manifest.Server.ExpectedClientContentHash))
		if manifest.Server.StateSchemaVersion == 0 {
			manifest.Server.StateSchemaVersion = 1
		}
		if manifest.Server.Settings == nil {
			manifest.Server.Settings = map[string]string{}
		}
	}

	if manifest.Shared != nil {
		manifest.Shared.ContractFile = strings.TrimSpace(manifest.Shared.ContractFile)
		if manifest.Shared.ContractFile == "" {
			manifest.Shared.ContractFile = "shared/contract.json"
		}
		if manifest.Shared.ContractVersion == 0 {
			manifest.Shared.ContractVersion = 1
		}
		manifest.Shared.Files = cleanStrings(manifest.Shared.Files)
	}
}

func validate(manifest *Manifest) error {
	if !modIDPattern.MatchString(manifest.ID) {
		return fmt.Errorf("invalid mod id %q", manifest.ID)
	}
	if manifest.Version == "" {
		return fmt.Errorf("mod version is required")
	}
	if manifest.Scope != "player" && manifest.Scope != "global" {
		return fmt.Errorf("scope must be player or global")
	}
	switch manifest.Runtime {
	case "none", "managed", "native", "declarative":
	default:
		return fmt.Errorf("unsupported client runtime %q", manifest.Runtime)
	}
	if manifest.Client != nil {
		if err := validateRelativePath(manifest.Client.Entry, "client.entry"); err != nil {
			return err
		}
		if err := validateRelativePath(manifest.Client.NativeEntry, "client.nativeEntry"); err != nil {
			return err
		}
		for _, path := range manifest.Client.ContentFiles {
			if err := validateRelativePath(path, "client.contentFiles"); err != nil {
				return err
			}
		}
		if err := validateHooks(manifest.Client.Hooks); err != nil {
			return err
		}
	}
	for _, path := range manifest.ContentFiles {
		if err := validateRelativePath(path, "contentFiles"); err != nil {
			return err
		}
	}
	for _, path := range manifest.Dependencies {
		if strings.TrimSpace(path) == "" {
			return fmt.Errorf("dependencies contains an empty id")
		}
	}
	for _, path := range manifest.LoadAfter {
		if strings.TrimSpace(path) == "" {
			return fmt.Errorf("loadAfter contains an empty id")
		}
	}
	if manifest.Server != nil {
		if manifest.Server.Protocol == "" {
			return fmt.Errorf("server.protocol cannot be empty")
		}
		if err := validateRelativePath(manifest.Server.Entry, "server.entry"); err != nil {
			return err
		}
		for _, path := range manifest.Server.ContentFiles {
			if err := validateRelativePath(path, "server.contentFiles"); err != nil {
				return err
			}
		}
		if err := validateRelativePath(manifest.Server.ConfigWireDirectory, "server.configWireDirectory"); err != nil {
			return err
		}
		if manifest.Server.Enabled && manifest.Server.Entry == "" && len(manifest.Server.ContentFiles) == 0 && manifest.Server.ConfigWireDirectory == "" {
			return fmt.Errorf("server part requires entry, contentFiles or configWireDirectory")
		}
		if manifest.Server.StateSchemaVersion <= 0 {
			return fmt.Errorf("server.stateSchemaVersion must be positive")
		}
		if manifest.Server.ExpectedClientContentHash != "" && !isSHA256(manifest.Server.ExpectedClientContentHash) {
			return fmt.Errorf("server.expectedClientContentHash must be a 64-character SHA-256 hex digest")
		}
	}
	if manifest.Shared != nil {
		if err := validateRelativePath(manifest.Shared.ContractFile, "shared.contractFile"); err != nil {
			return err
		}
		if manifest.Shared.ContractVersion <= 0 {
			return fmt.Errorf("shared.contractVersion must be positive")
		}
		for _, path := range manifest.Shared.Files {
			if err := validateRelativePath(path, "shared.files"); err != nil {
				return err
			}
		}
	}
	return nil
}

func validateHooks(hooks []HookDescriptor) error {
	seen := make(map[string]struct{}, len(hooks))
	for _, hook := range hooks {
		if hook.ID == "" || len(hook.ID) > 128 {
			return fmt.Errorf("invalid hook id %q", hook.ID)
		}
		if _, exists := seen[hook.ID]; exists {
			return fmt.Errorf("duplicate hook id %q", hook.ID)
		}
		seen[hook.ID] = struct{}{}
		if hook.Module == "" || filepath.Base(hook.Module) != hook.Module || hook.Module == "." || hook.Module == ".." {
			return fmt.Errorf("hook %s has invalid module", hook.ID)
		}
		targets := 0
		for _, value := range []string{hook.Export, hook.RVA, hook.Pattern} {
			if strings.TrimSpace(value) != "" {
				targets++
			}
		}
		if targets != 1 {
			return fmt.Errorf("hook %s must specify exactly one of export, rva or pattern", hook.ID)
		}
		switch hook.Mode {
		case "", "inline", "hwbp", "execute", "il2cpp":
		default:
			return fmt.Errorf("hook %s has unsupported mode %q", hook.ID, hook.Mode)
		}
		if hook.Pattern != "" && !validHexPattern(hook.Pattern) {
			return fmt.Errorf("hook %s has invalid pattern", hook.ID)
		}
		if hook.Prologue != "" && !validHexPattern(hook.Prologue) {
			return fmt.Errorf("hook %s has invalid prologue", hook.ID)
		}
	}
	return nil
}

func validHexPattern(value string) bool {
	tokens := strings.Fields(value)
	if len(tokens) == 0 {
		return false
	}
	for _, token := range tokens {
		if token == "?" || token == "??" {
			continue
		}
		if len(token) != 2 {
			return false
		}
		if _, err := hex.DecodeString(token); err != nil {
			return false
		}
	}
	return true
}
func validateRelativePath(path string, field string) error {
	if path == "" {
		return nil
	}
	if filepath.IsAbs(path) {
		return fmt.Errorf("%s must be relative: %s", field, path)
	}
	cleaned := filepath.Clean(path)
	if cleaned == ".." || strings.HasPrefix(cleaned, ".."+string(filepath.Separator)) {
		return fmt.Errorf("%s escapes mod directory: %s", field, path)
	}
	return nil
}

func cleanStrings(values []string) []string {
	out := make([]string, 0, len(values))
	seen := make(map[string]struct{}, len(values))
	for _, value := range values {
		value = strings.TrimSpace(value)
		if value == "" {
			continue
		}
		if _, exists := seen[value]; exists {
			continue
		}
		seen[value] = struct{}{}
		out = append(out, value)
	}
	return out
}

func isSHA256(value string) bool {
	if len(value) != 64 {
		return false
	}
	for _, ch := range value {
		if (ch < '0' || ch > '9') && (ch < 'a' || ch > 'f') {
			return false
		}
	}
	return true
}
