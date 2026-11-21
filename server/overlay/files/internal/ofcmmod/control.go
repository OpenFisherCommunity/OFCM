package ofcmmod

import (
	"fmt"
	"os"
	"path/filepath"
	"sort"
	"strings"
)

const ControlFileName = ".ofcm-disabled"

const legacyControlFileName = ".for" + "ge-disabled"

func LoadDisabledModIDs(root string) (map[string]bool, error) {
	result := map[string]bool{}
	for _, name := range []string{ControlFileName, legacyControlFileName} {
		if err := readDisabledFile(root, name, result); err != nil {
			return nil, err
		}
	}
	return result, nil
}

func readDisabledFile(root, name string, result map[string]bool) error {
	path := filepath.Join(root, name)
	data, err := os.ReadFile(path)
	if err != nil {
		if os.IsNotExist(err) {
			return nil
		}
		return err
	}
	for _, line := range strings.Split(string(data), "\n") {
		line = strings.TrimSpace(line)
		if line == "" || strings.HasPrefix(line, "#") {
			continue
		}
		result[line] = true
	}
	return nil
}

func SetModDisabled(root, modID string, disabled bool) error {
	modID = strings.TrimSpace(modID)
	if modID == "" {
		return fmt.Errorf("mod id is required")
	}
	if err := os.MkdirAll(root, 0o755); err != nil {
		return err
	}
	values, err := LoadDisabledModIDs(root)
	if err != nil {
		return err
	}
	if disabled {
		values[modID] = true
	} else {
		delete(values, modID)
	}
	path := filepath.Join(root, ControlFileName)
	legacyPath := filepath.Join(root, legacyControlFileName)
	if len(values) == 0 {
		if err := os.Remove(path); err != nil && !os.IsNotExist(err) {
			return err
		}
		if err := os.Remove(legacyPath); err != nil && !os.IsNotExist(err) {
			return err
		}
		return nil
	}
	ids := make([]string, 0, len(values))
	for id := range values {
		ids = append(ids, id)
	}
	sort.Strings(ids)
	content := "# OFCM disabled server mods; one mod id per line.\n" + strings.Join(ids, "\n") + "\n"
	temp, err := os.CreateTemp(root, ControlFileName+".tmp-*")
	if err != nil {
		return err
	}
	tempName := temp.Name()
	defer os.Remove(tempName)
	if _, err := temp.WriteString(content); err != nil {
		_ = temp.Close()
		return err
	}
	if err := temp.Sync(); err != nil {
		_ = temp.Close()
		return err
	}
	if err := temp.Close(); err != nil {
		return err
	}
	if err := os.Rename(tempName, path); err != nil {
		return err
	}
	if err := os.Remove(legacyPath); err != nil && !os.IsNotExist(err) {
		return err
	}
	return nil
}
