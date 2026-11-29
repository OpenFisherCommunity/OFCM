package ofcmgateway

import (
	"fmt"
	"net/http"
	"os"
	"path/filepath"
	"strings"
	"time"

	"rf4server/internal/ofcmmod"
)

type adminUninstallResponse struct {
	OK              bool   `json:"ok"`
	ModID           string `json:"modId"`
	QuarantinePath  string `json:"quarantinePath"`
	RestartRequired bool   `json:"restartRequired"`
}

func (h *Handler) handleAdminModUninstall(w http.ResponseWriter, r *http.Request) {
	modID := strings.Trim(strings.TrimSuffix(strings.TrimPrefix(r.URL.Path, "/ofcm/v1/admin/mods/"), "/uninstall"), "/")
	if !validAdminModID(modID) {
		writeOfcmJSON(w, http.StatusBadRequest, map[string]any{"error": "invalid_mod_id"})
		return
	}
	modsDir, err := filepath.Abs(strings.TrimSpace(h.cfg.ModsDirectory))
	if err != nil || strings.TrimSpace(h.cfg.ModsDirectory) == "" {
		writeOfcmJSON(w, http.StatusBadRequest, map[string]any{"error": "mods_directory_not_configured"})
		return
	}
	scan, err := ofcmmod.Scan(modsDir, ofcmmod.ScanOptions{})
	if err != nil {
		writeOfcmJSON(w, http.StatusInternalServerError, map[string]any{"error": "scan_mods_failed", "detail": err.Error()})
		return
	}
	var sourceDir string
	for _, pkg := range scan.Packages {
		if pkg.Manifest.ID == modID {
			sourceDir = pkg.Manifest.Directory
			break
		}
	}
	if sourceDir == "" {
		writeOfcmJSON(w, http.StatusNotFound, map[string]any{"error": "mod_not_found", "modId": modID})
		return
	}
	sourceDir, err = filepath.Abs(sourceDir)
	if err != nil || !pathWithin(modsDir, sourceDir) || filepath.Clean(sourceDir) == filepath.Clean(modsDir) {
		writeOfcmJSON(w, http.StatusBadRequest, map[string]any{"error": "unsafe_mod_directory"})
		return
	}
	quarantineRoot := filepath.Join(modsDir, ".ofcm-uninstalled")
	if err := os.MkdirAll(quarantineRoot, 0o755); err != nil {
		writeOfcmJSON(w, http.StatusInternalServerError, map[string]any{"error": "quarantine_unavailable"})
		return
	}
	quarantinePath := filepath.Join(quarantineRoot, fmt.Sprintf("%d-%s", time.Now().UnixNano(), modID))
	if err := os.Rename(sourceDir, quarantinePath); err != nil {
		writeOfcmJSON(w, http.StatusInternalServerError, map[string]any{"error": "mod_uninstall_failed", "detail": err.Error()})
		return
	}
	_ = h.db.db.AuditLogWrite(r.Context(), "local-admin", "ofcm_mod_uninstall", modID, quarantinePath)
	h.markModsChanged()
	writeOfcmJSON(w, http.StatusOK, adminUninstallResponse{
		OK: true, ModID: modID, QuarantinePath: quarantinePath, RestartRequired: true,
	})
}

func validAdminModID(value string) bool {
	if len(value) < 3 || len(value) > 128 {
		return false
	}
	for _, character := range value {
		if character >= 'a' && character <= 'z' || character >= '0' && character <= '9' ||
			character == '.' || character == '_' || character == '-' {
			continue
		}
		return false
	}
	return true
}
