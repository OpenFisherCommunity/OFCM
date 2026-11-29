package ofcmgateway

import (
	"fmt"
	"net/http"
	"os"
	"path/filepath"
	"sort"
	"strings"
	"time"

	"rf4server/internal/ofcmmod"
)

type adminQuarantineEntry struct {
	Name        string `json:"name"`
	Path        string `json:"path"`
	ModID       string `json:"modId,omitempty"`
	DisplayName string `json:"displayName,omitempty"`
	Version     string `json:"version,omitempty"`
	Size        int64  `json:"size"`
	ModifiedAt  string `json:"modifiedAt"`
}

func (h *Handler) handleAdminQuarantine(w http.ResponseWriter, r *http.Request) {
	modsDir, err := filepath.Abs(strings.TrimSpace(h.cfg.ModsDirectory))
	if err != nil || strings.TrimSpace(h.cfg.ModsDirectory) == "" {
		writeOfcmJSON(w, http.StatusBadRequest, map[string]any{"error": "mods_directory_not_configured"})
		return
	}
	switch {
	case r.URL.Path == "/ofcm/v1/admin/quarantine" && r.Method == http.MethodGet:
		entries, err := listQuarantine(modsDir)
		if err != nil {
			writeOfcmJSON(w, http.StatusInternalServerError, map[string]any{"error": "quarantine_list_failed", "detail": err.Error()})
			return
		}
		writeOfcmJSON(w, http.StatusOK, map[string]any{"entries": entries})
	case strings.HasSuffix(r.URL.Path, "/restore") && r.Method == http.MethodPost:
		name := quarantineEntryName(r.URL.Path, "/restore")
		h.restoreQuarantineEntry(w, r, modsDir, name)
	case strings.HasPrefix(r.URL.Path, "/ofcm/v1/admin/quarantine/") && r.Method == http.MethodDelete:
		name := quarantineEntryName(r.URL.Path, "")
		h.purgeQuarantineEntry(w, r, modsDir, name)
	default:
		w.Header().Set("Allow", "GET, POST, DELETE")
		writeOfcmJSON(w, http.StatusMethodNotAllowed, map[string]any{"error": "method_not_allowed"})
	}
}

func (h *Handler) restoreQuarantineEntry(w http.ResponseWriter, r *http.Request, modsDir, name string) {
	source, err := quarantineEntryPath(modsDir, name)
	if err != nil {
		writeOfcmJSON(w, http.StatusBadRequest, map[string]any{"error": "invalid_quarantine_entry"})
		return
	}
	manifest, err := ofcmmod.Load(source)
	if err != nil {
		writeOfcmJSON(w, http.StatusBadRequest, map[string]any{"error": "quarantine_manifest_invalid", "detail": err.Error()})
		return
	}
	target := filepath.Join(modsDir, manifest.ID)
	if !pathWithin(modsDir, target) {
		writeOfcmJSON(w, http.StatusBadRequest, map[string]any{"error": "invalid_mod_id"})
		return
	}
	if _, err := os.Stat(target); err == nil {
		writeOfcmJSON(w, http.StatusConflict, map[string]any{"error": "target_mod_already_exists", "modId": manifest.ID})
		return
	} else if !os.IsNotExist(err) {
		writeOfcmJSON(w, http.StatusInternalServerError, map[string]any{"error": "restore_target_unavailable"})
		return
	}
	if err := os.Rename(source, target); err != nil {
		writeOfcmJSON(w, http.StatusInternalServerError, map[string]any{"error": "restore_failed", "detail": err.Error()})
		return
	}
	_ = h.db.db.AuditLogWrite(r.Context(), "local-admin", "ofcm_mod_restore", manifest.ID, target)
	h.markModsChanged()
	writeOfcmJSON(w, http.StatusOK, map[string]any{
		"ok": true, "modId": manifest.ID, "directory": target, "restartRequired": true,
	})
}

func (h *Handler) purgeQuarantineEntry(w http.ResponseWriter, r *http.Request, modsDir, name string) {
	if r.URL.Query().Get("confirm") != "purge" {
		writeOfcmJSON(w, http.StatusBadRequest, map[string]any{"error": "purge_confirmation_required"})
		return
	}
	target, err := quarantineEntryPath(modsDir, name)
	if err != nil {
		writeOfcmJSON(w, http.StatusBadRequest, map[string]any{"error": "invalid_quarantine_entry"})
		return
	}
	modID := ""
	if manifest, loadErr := ofcmmod.Load(target); loadErr == nil {
		modID = manifest.ID
	}
	if err := os.RemoveAll(target); err != nil {
		writeOfcmJSON(w, http.StatusInternalServerError, map[string]any{"error": "purge_failed", "detail": err.Error()})
		return
	}
	_ = h.db.db.AuditLogWrite(r.Context(), "local-admin", "ofcm_mod_purge", modID, target)
	writeOfcmJSON(w, http.StatusOK, map[string]any{"ok": true, "name": name, "modId": modID})
}

func listQuarantine(modsDir string) ([]adminQuarantineEntry, error) {
	root := filepath.Join(modsDir, ".ofcm-uninstalled")
	entries, err := os.ReadDir(root)
	if os.IsNotExist(err) {
		return []adminQuarantineEntry{}, nil
	}
	if err != nil {
		return nil, err
	}
	out := make([]adminQuarantineEntry, 0, len(entries))
	for _, entry := range entries {
		if !entry.IsDir() {
			continue
		}
		full := filepath.Join(root, entry.Name())
		info, err := entry.Info()
		if err != nil {
			continue
		}
		value := adminQuarantineEntry{
			Name: entry.Name(), Path: full, Size: directorySize(full), ModifiedAt: info.ModTime().Format(time.RFC3339),
		}
		if manifest, loadErr := ofcmmod.Load(full); loadErr == nil {
			value.ModID = manifest.ID
			value.DisplayName = manifest.Name
			value.Version = manifest.Version
		}
		out = append(out, value)
	}
	sort.Slice(out, func(i, j int) bool { return out[i].ModifiedAt > out[j].ModifiedAt })
	return out, nil
}

func quarantineEntryName(urlPath, suffix string) string {
	prefix := "/ofcm/v1/admin/quarantine/"
	name := strings.TrimPrefix(urlPath, prefix)
	name = strings.TrimSuffix(name, suffix)
	return strings.Trim(name, "/")
}

func quarantineEntryPath(modsDir, name string) (string, error) {
	if name == "" || name != filepath.Base(name) || strings.ContainsAny(name, `/\`) || name == "." || name == ".." {
		return "", fmt.Errorf("invalid quarantine entry")
	}
	root := filepath.Join(modsDir, ".ofcm-uninstalled")
	target := filepath.Join(root, name)
	if !pathWithin(root, target) || filepath.Clean(target) == filepath.Clean(root) {
		return "", fmt.Errorf("quarantine path escape")
	}
	if info, err := os.Stat(target); err != nil || !info.IsDir() {
		return "", fmt.Errorf("quarantine entry not found")
	}
	return target, nil
}

func directorySize(root string) int64 {
	var total int64
	_ = filepath.WalkDir(root, func(_ string, entry os.DirEntry, err error) error {
		if err == nil && !entry.IsDir() {
			if info, infoErr := entry.Info(); infoErr == nil {
				total += info.Size()
			}
		}
		return nil
	})
	return total
}
