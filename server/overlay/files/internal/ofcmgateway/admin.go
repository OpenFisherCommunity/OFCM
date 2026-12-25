package ofcmgateway

import (
	"embed"
	"encoding/json"
	"fmt"
	"net"
	"net/http"
	"path/filepath"
	"sort"
	"strings"
	"time"

	"rf4server/internal/ofcmmod"
	"rf4server/internal/ofcmsigning"
)

//go:embed admin.html
var adminAssets embed.FS

type adminModView struct {
	ID             string   `json:"id"`
	Name           string   `json:"name"`
	Version        string   `json:"version"`
	APIVersion     string   `json:"apiVersion"`
	GameVersion    string   `json:"gameVersion"`
	Scope          string   `json:"scope"`
	Runtime        string   `json:"runtime"`
	ClientRuntime  string   `json:"clientRuntime"`
	ServerRuntime  string   `json:"serverRuntime"`
	NativeEntry    string   `json:"nativeEntry"`
	HookCount      int      `json:"hookCount"`
	Enabled        bool     `json:"enabled"`
	Client         bool     `json:"client"`
	Server         bool     `json:"server"`
	Shared         bool     `json:"shared"`
	ClientEntry    string   `json:"clientEntry"`
	ServerEntry    string   `json:"serverEntry"`
	Capabilities   []string `json:"capabilities"`
	Directory      string   `json:"directory"`
	SignatureState string   `json:"signatureState"`
	PublisherID    string   `json:"publisherId,omitempty"`
	SignerKeyID    string   `json:"signerKeyId,omitempty"`
}

type adminBindingMod struct {
	ID      string `json:"id"`
	Version string `json:"version,omitempty"`
}

type adminHookStatusView struct {
	UserID    int64  `json:"userId"`
	ModID     string `json:"modId"`
	HookID    string `json:"hookId"`
	State     string `json:"state"`
	Detail    string `json:"detail"`
	Address   string `json:"address"`
	UpdatedAt string `json:"updatedAt"`
}

type adminBindingView struct {
	UserID       int64             `json:"userId"`
	ContentHash  string            `json:"contentHash"`
	Accepted     bool              `json:"accepted"`
	Reason       string            `json:"reason"`
	ClientID     string            `json:"clientId"`
	Mods         []adminBindingMod `json:"mods"`
	Capabilities []string          `json:"capabilities"`
	ExpiresAt    string            `json:"expiresAt"`
}

func (h *Handler) handleAdminHTTP(w http.ResponseWriter, r *http.Request) bool {
	path := r.URL.Path
	if path != "/ofcm/admin" && !strings.HasPrefix(path, "/ofcm/v1/admin/") {
		return false
	}
	if !isLoopbackRequest(r) {
		writeOfcmJSON(w, http.StatusForbidden, map[string]any{"error": "ofcm_admin_loopback_only"})
		return true
	}
	w.Header().Set("X-Content-Type-Options", "nosniff")
	w.Header().Set("Referrer-Policy", "no-referrer")
	if path == "/ofcm/admin" {
		if r.Method != http.MethodGet {
			w.Header().Set("Allow", http.MethodGet)
			http.Error(w, "method not allowed", http.StatusMethodNotAllowed)
			return true
		}
		html, err := adminAssets.ReadFile("admin.html")
		if err != nil {
			http.Error(w, "admin ui unavailable", http.StatusInternalServerError)
			return true
		}
		w.Header().Set("Content-Type", "text/html; charset=utf-8")
		w.Header().Set("Content-Security-Policy", "default-src 'self'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; connect-src 'self'")
		_, _ = w.Write(html)
		return true
	}

	switch {
	case path == "/ofcm/v1/admin/placements":
		h.handlePlacements(w, r)
	case path == "/ofcm/v1/admin/status" && r.Method == http.MethodGet:
		h.writeAdminStatus(w, r)
	case path == "/ofcm/v1/admin/health" && r.Method == http.MethodGet:
		writeOfcmJSON(w, http.StatusOK, map[string]any{"ok": true, "serverTime": time.Now().Unix()})
	case path == "/ofcm/v1/admin/quarantine" || strings.HasPrefix(path, "/ofcm/v1/admin/quarantine/"):
		h.handleAdminQuarantine(w, r)
	case path == "/ofcm/v1/admin/trust":
		h.handleAdminTrustStore(w, r)
	case path == "/ofcm/v1/admin/mods/install" && r.Method == http.MethodPost:
		h.handleAdminModInstall(w, r)
	case strings.HasPrefix(path, "/ofcm/v1/admin/mods/") && strings.HasSuffix(path, "/uninstall") && r.Method == http.MethodPost:
		h.handleAdminModUninstall(w, r)
	case strings.HasPrefix(path, "/ofcm/v1/admin/mods/") && strings.HasSuffix(path, "/enabled") && r.Method == http.MethodPost:
		h.handleAdminModToggle(w, r)
	default:
		writeOfcmJSON(w, http.StatusNotFound, map[string]any{"error": "not_found"})
	}
	return true
}

// markModsChanged records that the Mods directory changed (install, uninstall,
// restore, enable/disable). Server-side state is only reloaded when
// ofcm-gameserver restarts, so the admin UI must keep reporting restartRequired
// even when the change is no longer visible in the directory scan.
func (h *Handler) markModsChanged() {
	h.modChangeMu.Lock()
	h.modChangePending = true
	h.modChangeMu.Unlock()
	h.invalidatePolicyCache()
}

func (h *Handler) modsChangedPending() bool {
	h.modChangeMu.Lock()
	pending := h.modChangePending
	h.modChangeMu.Unlock()
	return pending
}

// modScanOptions carries the configured api/game version admission into Mod
// scans so incompatible packages are rejected at install time instead of
// failing the whole gameserver startup scan later. Package management scans
// (status/uninstall/toggle) intentionally stay structural-only so the admin can
// always inspect and remove packages that fail version admission.
func (h *Handler) modScanOptions() ofcmmod.ScanOptions {
	return ofcmmod.ScanOptions{
		OfcmAPIVersion: strings.TrimSpace(h.cfg.RequiredAPIVersion),
		GameVersion:    strings.TrimSpace(h.cfg.RequiredGameVersion),
	}
}

func (h *Handler) writeAdminStatus(w http.ResponseWriter, r *http.Request) {
	mods := []adminModView{}
	restartRequired := false
	warnings := []string{}
	if strings.TrimSpace(h.cfg.ModsDirectory) != "" {
		scan, err := ofcmmod.Scan(h.cfg.ModsDirectory, ofcmmod.ScanOptions{})
		if err != nil {
			writeOfcmJSON(w, http.StatusInternalServerError, map[string]any{"error": "scan_mods_failed", "detail": err.Error()})
			return
		}
		disabled, err := ofcmmod.LoadDisabledModIDs(h.cfg.ModsDirectory)
		if err != nil {
			writeOfcmJSON(w, http.StatusInternalServerError, map[string]any{"error": "read_mod_control_failed", "detail": err.Error()})
			return
		}
		trust, trustErr := ofcmsigning.LoadTrustStore(filepath.Join(h.cfg.ModsDirectory, ".ofcm-trust.json"))
		for _, pkg := range scan.Packages {
			manifest := pkg.Manifest
			clientSide := manifest.ClientEntryAsset != "" || len(manifest.ContentFiles) > 0
			serverSide := manifest.Server != nil && manifest.Server.Enabled
			sharedSide := manifest.Shared != nil
			capabilities := append([]string(nil), manifest.Capabilities...)
			serverEntry := ""
			clientRuntime := manifest.Runtime
			serverRuntime := "none"
			nativeEntry := manifest.NativeEntry
			hookCount := len(manifest.Hooks)
			if manifest.Client != nil {
				if manifest.Client.Runtime != "" && manifest.Client.Runtime != "auto" {
					clientRuntime = manifest.Client.Runtime
				}
				clientSide = clientSide || manifest.Client.Runtime != "none" || len(manifest.Client.ContentFiles) > 0
				capabilities = append(capabilities, manifest.Client.Capabilities...)
				if manifest.Client.NativeEntry != "" {
					nativeEntry = manifest.Client.NativeEntry
				}
				if len(manifest.Client.Hooks) > 0 {
					hookCount = len(manifest.Client.Hooks)
				}
			}
			if manifest.Server != nil {
				capabilities = append(capabilities, manifest.Server.Capabilities...)
				serverEntry = manifest.Server.Entry
				serverRuntime = manifest.Server.Runtime
			}
			capabilities = uniqueStrings(capabilities)
			signatureState, publisherID, signerKeyID := "trust-store-invalid", "", ""
			if trustErr == nil {
				signature, verifyErr := ofcmsigning.VerifyDirectory(manifest.Directory, trust)
				switch {
				case verifyErr != nil:
					signatureState = "invalid"
				case signature.State != "":
					signatureState = signature.State
				default:
					signatureState = "unsigned"
				}
				publisherID = signature.PublisherID
				signerKeyID = signature.KeyID
			}
			mods = append(mods, adminModView{
				ID: manifest.ID, Name: manifest.Name, Version: manifest.Version,
				APIVersion: manifest.APIVersion, GameVersion: manifest.GameVersion,
				Scope: manifest.Scope, Runtime: manifest.Runtime, ClientRuntime: clientRuntime,
				ServerRuntime: serverRuntime, NativeEntry: nativeEntry, HookCount: hookCount,
				Enabled: !disabled[manifest.ID], Client: clientSide, Server: serverSide, Shared: sharedSide,
				ClientEntry: manifest.ClientEntryAsset, ServerEntry: serverEntry,
				Capabilities: capabilities, Directory: manifest.Directory,
				SignatureState: signatureState, PublisherID: publisherID, SignerKeyID: signerKeyID,
			})
			if disabled[manifest.ID] && serverSide {
				restartRequired = true
			}
		}
	}

	bindings := []adminBindingView{}
	rows, err := h.db.db.SQL.QueryContext(r.Context(), `
		SELECT userid,content_hash,client_id,mods_json,capabilities_json,accepted,reason,expires_at
		  FROM gw_ofcm_binding ORDER BY updated_at DESC LIMIT 100`)
	if err != nil {
		warnings = append(warnings, fmt.Sprintf("bindings query failed: %v", err))
	} else {
		defer rows.Close()
		for rows.Next() {
			var value adminBindingView
			var modsJSON, capabilitiesJSON string
			var accepted int
			var expires float64
			if rows.Scan(&value.UserID, &value.ContentHash, &value.ClientID, &modsJSON, &capabilitiesJSON,
				&accepted, &value.Reason, &expires) != nil {
				continue
			}
			value.Accepted = accepted != 0
			value.ExpiresAt = time.Unix(int64(expires), 0).Format(time.RFC3339)
			_ = json.Unmarshal([]byte(modsJSON), &value.Mods)
			_ = json.Unmarshal([]byte(capabilitiesJSON), &value.Capabilities)
			bindings = append(bindings, value)
		}
	}

	hookStatuses := []adminHookStatusView{}
	if rows, err := h.db.db.SQL.QueryContext(r.Context(), `
		SELECT userid,mod_id,hook_id,state,detail,address,updated_at
		  FROM ofcm_hook_status ORDER BY updated_at DESC LIMIT 200`); err != nil {
		warnings = append(warnings, fmt.Sprintf("hook status query failed: %v", err))
	} else {
		defer rows.Close()
		for rows.Next() {
			var status adminHookStatusView
			var updated float64
			if rows.Scan(&status.UserID, &status.ModID, &status.HookID, &status.State,
				&status.Detail, &status.Address, &updated) == nil {
				status.UpdatedAt = time.Unix(int64(updated), 0).Format(time.RFC3339)
				hookStatuses = append(hookStatuses, status)
			}
		}
	}

	contentKinds := map[string]int{}
	if rows, err := h.db.db.SQL.QueryContext(r.Context(), `
		SELECT kind, COUNT(*) FROM ofcm_content_definition GROUP BY kind ORDER BY kind`); err != nil {
		warnings = append(warnings, fmt.Sprintf("content kinds query failed: %v", err))
	} else {
		defer rows.Close()
		for rows.Next() {
			var kind string
			var count int
			if rows.Scan(&kind, &count) == nil {
				contentKinds[kind] = count
			}
		}
	}
	countMetric := func(label, query string, target *int) {
		if err := h.db.db.SQL.QueryRowContext(r.Context(), query).Scan(target); err != nil {
			warnings = append(warnings, fmt.Sprintf("%s query failed: %v", label, err))
		}
	}
	var shops, pois, itemDefinitions, numericBindings, itemOrigins int
	countMetric("shops", `SELECT COUNT(*) FROM ofcm_shop`, &shops)
	countMetric("points of interest", `SELECT COUNT(*) FROM ofcm_map_poi`, &pois)
	countMetric("item definitions", `SELECT COUNT(*) FROM ofcm_item_definition`, &itemDefinitions)
	countMetric("numeric bindings", `SELECT COUNT(*) FROM ofcm_player_item_numeric`, &numericBindings)
	countMetric("item origins", `SELECT COUNT(*) FROM ofcm_item_origin`, &itemOrigins)

	if h.modsChangedPending() {
		restartRequired = true
	}

	writeOfcmJSON(w, http.StatusOK, map[string]any{
		"modsDirectory":    h.cfg.ModsDirectory,
		"mods":             mods,
		"bindings":         bindings,
		"contentKinds":     contentKinds,
		"shops":            shops,
		"pointsOfInterest": pois,
		"itemDefinitions":  itemDefinitions,
		"numericBindings":  numericBindings,
		"itemOrigins":      itemOrigins,
		"restartRequired":  restartRequired,
		"warnings":         warnings,
		"serverTime":       time.Now().Unix(),
	})
}

func (h *Handler) handleAdminModToggle(w http.ResponseWriter, r *http.Request) {
	idPath := strings.TrimSuffix(strings.TrimPrefix(r.URL.Path, "/ofcm/v1/admin/mods/"), "/enabled")
	modID := strings.Trim(strings.TrimSpace(idPath), "/")
	if !validAdminModID(modID) {
		writeOfcmJSON(w, http.StatusBadRequest, map[string]any{"error": "invalid_mod_id"})
		return
	}
	var request struct {
		Enabled bool `json:"enabled"`
	}
	if err := json.NewDecoder(http.MaxBytesReader(w, r.Body, 4096)).Decode(&request); err != nil {
		writeOfcmJSON(w, http.StatusBadRequest, map[string]any{"error": "invalid_json"})
		return
	}
	scan, err := ofcmmod.Scan(h.cfg.ModsDirectory, ofcmmod.ScanOptions{})
	if err != nil {
		writeOfcmJSON(w, http.StatusInternalServerError, map[string]any{"error": "scan_mods_failed"})
		return
	}
	found := false
	for _, pkg := range scan.Packages {
		if pkg.Manifest.ID == modID {
			found = true
			break
		}
	}
	if !found {
		writeOfcmJSON(w, http.StatusNotFound, map[string]any{"error": "mod_not_found"})
		return
	}
	if err := ofcmmod.SetModDisabled(h.cfg.ModsDirectory, modID, !request.Enabled); err != nil {
		writeOfcmJSON(w, http.StatusInternalServerError, map[string]any{"error": "write_mod_control_failed", "detail": err.Error()})
		return
	}
	h.markModsChanged()
	writeOfcmJSON(w, http.StatusOK, map[string]any{
		"ok": true, "modId": modID, "enabled": request.Enabled, "restartRequired": true,
	})
}

func uniqueStrings(values []string) []string {
	seen := map[string]bool{}
	out := make([]string, 0, len(values))
	for _, value := range values {
		value = strings.TrimSpace(value)
		if value == "" || seen[value] {
			continue
		}
		seen[value] = true
		out = append(out, value)
	}
	sort.Strings(out)
	return out
}
func isLoopbackRequest(r *http.Request) bool {
	host, _, err := net.SplitHostPort(r.RemoteAddr)
	if err != nil {
		return false
	}
	ip := net.ParseIP(host)
	return ip != nil && ip.IsLoopback()
}
