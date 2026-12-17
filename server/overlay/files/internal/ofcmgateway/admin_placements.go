package ofcmgateway

import (
	"encoding/json"
	"fmt"
	"io"
	"mime"
	"net/http"

	"rf4server/internal/store"
)

// The parent dispatcher limits this API to local administration. Protect
// mutations from cross-site forms, tolerate non-browser loopback tools.
func (h *Handler) handlePlacements(w http.ResponseWriter, r *http.Request) {
	w.Header().Set("Cache-Control", "no-store")
	fail := func(status int, reason string) { writeOfcmJSON(w, status, map[string]any{"error": reason}) }
	db := h.db.db
	switch r.Method {
	case http.MethodGet:
		c, err := db.OfcmPlacements(r.Context())
		if err != nil {
			fail(500, "placement_catalog_unavailable")
			return
		}
		writeOfcmJSON(w, 200, c)
	case http.MethodPost, http.MethodDelete:
		typ, _, err := mime.ParseMediaType(r.Header.Get("Content-Type"))
		scheme := "http://"
		if r.TLS != nil {
			scheme = "https://"
		}
		if origin := r.Header.Get("Origin"); origin != "" && origin != scheme+r.Host {
			fail(403, "placement_origin")
			return
		}
		if typ != "application/json" || err != nil {
			fail(415, "placement_json_required")
			return
		}
		var p store.Placement
		dec := json.NewDecoder(http.MaxBytesReader(w, r.Body, 8192))
		dec.DisallowUnknownFields()
		if dec.Decode(&p) != nil || dec.Decode(new(any)) != io.EOF {
			fail(400, "invalid_placement")
			return
		}
		remove := r.Method == http.MethodDelete
		if err := db.UpdateOfcmPlacement(r.Context(), p, remove); err != nil {
			fail(409, err.Error())
			return
		}
		action := "ofcm_placement_update"
		if remove {
			action = "ofcm_placement_remove"
		}
		detail, _ := json.Marshal(p)
		_ = db.AuditLogWrite(r.Context(), "local-admin", action, fmt.Sprint(p.ID), string(detail))
		writeOfcmJSON(w, 200, map[string]bool{"ok": true})
	default:
		w.Header().Set("Allow", "GET, POST, DELETE")
		fail(405, "method_not_allowed")
	}
}
