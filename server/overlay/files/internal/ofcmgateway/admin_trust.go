package ofcmgateway

import (
	"encoding/json"
	"fmt"
	"net/http"
	"path/filepath"
	"strings"

	"rf4server/internal/ofcmsigning"
)

func (h *Handler) handleAdminTrustStore(w http.ResponseWriter, r *http.Request) {
	modsDir := strings.TrimSpace(h.cfg.ModsDirectory)
	if modsDir == "" {
		writeOfcmJSON(w, http.StatusBadRequest, map[string]any{"error": "mods_directory_not_configured"})
		return
	}
	path := filepath.Join(modsDir, ".ofcm-trust.json")
	switch r.Method {
	case http.MethodGet:
		trust, err := ofcmsigning.LoadTrustStore(path)
		if err != nil {
			writeOfcmJSON(w, http.StatusInternalServerError, map[string]any{"error": "trust_store_invalid", "detail": err.Error()})
			return
		}
		writeOfcmJSON(w, http.StatusOK, trust)
	case http.MethodPut, http.MethodPost:
		r.Body = http.MaxBytesReader(w, r.Body, 1<<20)
		var trust ofcmsigning.TrustStore
		decoder := json.NewDecoder(r.Body)
		decoder.DisallowUnknownFields()
		if err := decoder.Decode(&trust); err != nil {
			writeOfcmJSON(w, http.StatusBadRequest, map[string]any{"error": "invalid_trust_store_json", "detail": err.Error()})
			return
		}
		if err := requireJSONEOF(decoder); err != nil {
			writeOfcmJSON(w, http.StatusBadRequest, map[string]any{"error": "invalid_trust_store_json", "detail": err.Error()})
			return
		}
		normalized, err := ofcmsigning.SaveTrustStore(path, trust)
		if err != nil {
			writeOfcmJSON(w, http.StatusBadRequest, map[string]any{"error": "trust_store_validation_failed", "detail": err.Error()})
			return
		}
		detail, _ := json.Marshal(normalized)
		_ = h.db.db.AuditLogWrite(r.Context(), "local-admin", "ofcm_trust_update", path, string(detail))
		writeOfcmJSON(w, http.StatusOK, map[string]any{
			"ok": true, "path": path, "trust": normalized,
			"restartRequired": false,
			"detail":          fmt.Sprintf("publishers=%d", len(normalized.Publishers)),
		})
	default:
		w.Header().Set("Allow", "GET, PUT, POST")
		writeOfcmJSON(w, http.StatusMethodNotAllowed, map[string]any{"error": "method_not_allowed"})
	}
}
