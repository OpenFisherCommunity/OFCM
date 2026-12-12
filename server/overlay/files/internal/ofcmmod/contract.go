package ofcmmod

import (
	"crypto/sha256"
	"encoding/binary"
	"encoding/hex"
	"fmt"
	"hash"
	"os"
	"path/filepath"
	"sort"
	"strings"
)

const (
	contractHashDomain = "rf4-ofcm-contract-v1"
	serverHashDomain   = "rf4-ofcm-server-v1"
)

// ContractHash hashes the shared contract file and every shared file declared
// in mod.json. The algorithm is length-prefixed and deliberately independent of
// JSON formatting outside the files themselves.
func ContractHash(manifest *Manifest) (string, error) {
	if manifest == nil || manifest.Shared == nil {
		return "", nil
	}
	files := append([]string{manifest.Shared.ContractFile}, manifest.Shared.Files...)
	files = uniqueRelativePaths(files)
	hasher := sha256.New()
	writeField(hasher, contractHashDomain)
	writeField(hasher, manifest.ID)
	writeField(hasher, manifest.Version)
	writeField(hasher, fmt.Sprintf("%d", manifest.Shared.ContractVersion))
	writeField(hasher, slash(manifest.Shared.ContractFile))
	for _, relative := range files {
		full, err := packageFile(manifest.Directory, relative)
		if err != nil {
			return "", err
		}
		data, err := os.ReadFile(full)
		if err != nil {
			return "", fmt.Errorf("read shared file %s: %w", relative, err)
		}
		sum := sha256.Sum256(data)
		writeField(hasher, slash(relative))
		writeField(hasher, hex.EncodeToString(sum[:]))
	}
	return hex.EncodeToString(hasher.Sum(nil)), nil
}

// ServerHash covers only server-side files and the server part metadata. It is
// intentionally separate from the client content hash.
func ServerHash(manifest *Manifest) (string, error) {
	if manifest == nil || manifest.Server == nil || !manifest.Server.Enabled {
		return "", nil
	}
	files := append([]string{}, manifest.Server.ContentFiles...)
	if strings.TrimSpace(manifest.Server.Entry) != "" {
		files = append(files, manifest.Server.Entry)
	}
	if strings.TrimSpace(manifest.Server.ConfigWireDirectory) != "" {
		wireFiles, err := directoryFiles(manifest.Directory, manifest.Server.ConfigWireDirectory)
		if err != nil {
			return "", fmt.Errorf("read server.configWireDirectory: %w", err)
		}
		files = append(files, wireFiles...)
	}
	files = uniqueRelativePaths(files)
	hasher := sha256.New()
	writeField(hasher, serverHashDomain)
	writeField(hasher, manifest.ID)
	writeField(hasher, manifest.Version)
	writeField(hasher, manifest.Server.Protocol)
	for _, relative := range files {
		full, err := packageFile(manifest.Directory, relative)
		if err != nil {
			return "", err
		}
		data, err := os.ReadFile(full)
		if err != nil {
			return "", fmt.Errorf("read server file %s: %w", relative, err)
		}
		sum := sha256.Sum256(data)
		writeField(hasher, slash(relative))
		writeField(hasher, hex.EncodeToString(sum[:]))
	}
	return hex.EncodeToString(hasher.Sum(nil)), nil
}

func packageFile(root string, relative string) (string, error) {
	if strings.TrimSpace(relative) == "" {
		return "", fmt.Errorf("empty package file path")
	}
	rootAbs, err := filepath.Abs(root)
	if err != nil {
		return "", err
	}
	fileAbs, err := filepath.Abs(filepath.Join(rootAbs, filepath.FromSlash(relative)))
	if err != nil {
		return "", err
	}
	prefix := rootAbs + string(filepath.Separator)
	if fileAbs != rootAbs && !strings.HasPrefix(fileAbs, prefix) {
		return "", fmt.Errorf("package file escapes mod directory: %s", relative)
	}
	return fileAbs, nil
}

func directoryFiles(root, relativeDir string) ([]string, error) {
	base, err := packageFile(root, relativeDir)
	if err != nil {
		return nil, err
	}
	info, err := os.Stat(base)
	if err != nil {
		return nil, err
	}
	if !info.IsDir() {
		return nil, fmt.Errorf("not a directory: %s", relativeDir)
	}
	var files []string
	err = filepath.WalkDir(base, func(path string, entry os.DirEntry, walkErr error) error {
		if walkErr != nil {
			return walkErr
		}
		if entry.IsDir() {
			return nil
		}
		if entry.Type()&os.ModeSymlink != 0 || !entry.Type().IsRegular() {
			return fmt.Errorf("unsupported file in %s: %s", relativeDir, path)
		}
		relative, err := filepath.Rel(root, path)
		if err != nil {
			return err
		}
		files = append(files, slash(relative))
		return nil
	})
	sort.Strings(files)
	return files, err
}

func uniqueRelativePaths(values []string) []string {
	seen := make(map[string]struct{}, len(values))
	out := make([]string, 0, len(values))
	for _, value := range values {
		value = slash(strings.TrimSpace(value))
		if value == "" || value == "." {
			continue
		}
		if _, exists := seen[value]; exists {
			continue
		}
		seen[value] = struct{}{}
		out = append(out, value)
	}
	sort.Strings(out)
	return out
}

func slash(value string) string {
	return strings.ReplaceAll(filepath.ToSlash(value), "\\", "/")
}

func writeField(hasher hash.Hash, value string) {
	var size [4]byte
	binary.BigEndian.PutUint32(size[:], uint32(len(value)))
	_, _ = hasher.Write(size[:])
	_, _ = hasher.Write([]byte(value))
}
