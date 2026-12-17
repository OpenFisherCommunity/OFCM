package ofcmgateway

import (
	"context"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"log/slog"
	"net/http"
	"os"
	"path/filepath"
	"strings"
	"sync"
	"time"

	"rf4server/internal/config"
	"rf4server/internal/gateway"
	"rf4server/internal/ofcmcontent"
	"rf4server/internal/ofcmmod"
)

const (
	defaultOfcmHandshakeTTL = 24 * time.Hour
	defaultOfcmMaxBody      = 4 << 20
	// Content packs can contain split Unity bundles far larger than the
	// installer ZIP. Files are streamed and advertised by SHA-256; clients use
	// Range requests and the gateway never buffers the whole file.
	maxOfcmIndexedContentFileBytes = 64 << 30
)

type TokenStore interface {
	LookupToken(context.Context, string) (gateway.TokenInfo, bool, error)
}

type Handler struct {
	cfg              config.OFCM
	db               *Persistence
	tokens           TokenStore
	log              *slog.Logger
	rpc              *RPCService
	contentFiles     map[string]string
	modChangeMu      sync.Mutex
	modChangePending bool
}

func New(cfg config.OFCM, db *Persistence, tokens TokenStore, log *slog.Logger) (*Handler, error) {
	contentFiles, err := indexOfcmContentFiles(cfg.ModsDirectory)
	if err != nil {
		return nil, fmt.Errorf("index OFCM content files: %w", err)
	}
	handler := &Handler{cfg: cfg, db: db, tokens: tokens, log: log, contentFiles: contentFiles}
	handler.rpc = newRPCService(cfg, db, tokens, log)
	if _, err := ofcmPolicy(cfg); err != nil {
		return nil, err
	}
	return handler, nil
}

func (h *Handler) HandleHTTP(w http.ResponseWriter, r *http.Request) bool {
	if !strings.HasPrefix(r.URL.Path, "/ofcm/") {
		return false
	}
	if r.TLS == nil {
		writeOfcmJSON(w, http.StatusNotFound, map[string]any{"error": "ofcm_https_required"})
		return true
	}
	if !h.cfg.Enabled {
		writeOfcmJSON(w, http.StatusNotFound, map[string]any{"error": "ofcm_disabled"})
		return true
	}
	// The RPC handler must use this request's server package set, never
	// definitions left behind by an uninstalled pack or a client handshake.
	var objects map[string]ofcmmod.Package
	if r.URL.Path == ofcmcontent.RPCPath {
		objects = make(map[string]ofcmmod.Package)
	}
	var policy ofcmcontent.Policy
	if objects != nil || r.URL.Path == ofcmcontent.HandshakePath || r.URL.Path == ofcmcontent.PolicyPath {
		var err error
		policy, err = scanOfcmPolicy(h.cfg, objects)
		if err != nil {
			h.log.Error("OFCM 策略配置无效", "err", err)
			writeOfcmJSON(w, http.StatusInternalServerError, map[string]any{"error": "invalid_server_policy"})
			return true
		}
	}
	if h.handleAdminHTTP(w, r) {
		return true
	}
	if strings.HasPrefix(r.URL.Path, "/ofcm/v1/content/") {
		h.handleContentFile(w, r)
		return true
	}
	switch r.URL.Path {
	case ofcmcontent.PolicyPath:
		h.handlePolicy(w, r, policy)
	case ofcmcontent.HandshakePath:
		h.handleHandshake(w, r, policy)
	case ofcmcontent.ItemBindingsPath:
		h.handleItemBindings(w, r)
	case ofcmcontent.RPCPath:
		h.rpc.dispatch(w, r, objects)
	case ofcmcontent.EventsPath:
		h.rpc.handleEvents(w, r)
	default:
		writeOfcmJSON(w, http.StatusNotFound, map[string]any{"error": "not_found"})
	}
	return true
}

// RegisterRPC registers a OFCM RPC method. The capability is checked against
// the authenticated client handshake binding.
func (h *Handler) RegisterRPC(method, capability string, handler RPCHandler) {
	h.rpc.Register(method, capability, handler)
}

func (h *Handler) SetRPCForwarder(forwarder RPCForwarder) {
	h.rpc.SetForwarder(forwarder)
}

// PublishEvent sends an event to all active SSE subscriptions for one user.
func (h *Handler) PublishEvent(userID int64, event ofcmcontent.RPCEvent) {
	h.rpc.Publish(userID, event)
}

func indexOfcmContentFiles(root string) (map[string]string, error) {
	files := map[string]string{}
	root = strings.TrimSpace(root)
	if root == "" {
		return files, nil
	}
	root, err := filepath.Abs(root)
	if err != nil {
		return nil, err
	}
	if _, err := os.Stat(root); errors.Is(err, os.ErrNotExist) {
		return files, nil
	}
	return files, filepath.WalkDir(root, func(path string, entry os.DirEntry, walkErr error) error {
		if walkErr != nil {
			return walkErr
		}
		if entry.IsDir() {
			return nil
		}
		info, err := entry.Info()
		if err != nil || !info.Mode().IsRegular() || info.Size() > maxOfcmIndexedContentFileBytes {
			return nil
		}
		file, err := os.Open(path)
		if err != nil {
			return nil
		}
		hash := sha256.New()
		_, copyErr := io.Copy(hash, file)
		_ = file.Close()
		if copyErr == nil {
			files[hex.EncodeToString(hash.Sum(nil))] = path
		}
		return nil
	})
}

func (h *Handler) handleContentFile(w http.ResponseWriter, r *http.Request) {
	if r.Method != http.MethodGet {
		w.Header().Set("Allow", http.MethodGet)
		writeOfcmJSON(w, http.StatusMethodNotAllowed, map[string]any{"error": "method_not_allowed"})
		return
	}
	token, ok := bearerToken(r.Header.Get("Authorization"))
	if !ok {
		writeOfcmJSON(w, http.StatusUnauthorized, map[string]any{"error": "missing_bearer_token"})
		return
	}
	info, found, err := h.tokens.LookupToken(r.Context(), token)
	if err != nil || !found || info.Userid <= 0 {
		writeOfcmJSON(w, http.StatusUnauthorized, map[string]any{"error": "invalid_token"})
		return
	}
	binding, found, err := h.db.LookupOfcmBinding(r.Context(), info.Userid)
	if err != nil || !found || !binding.Accepted {
		writeOfcmJSON(w, http.StatusForbidden, map[string]any{"error": "ofcm_handshake_required"})
		return
	}
	hash := strings.ToLower(strings.TrimSpace(strings.TrimPrefix(r.URL.Path, "/ofcm/v1/content/")))
	if len(hash) != 64 {
		writeOfcmJSON(w, http.StatusBadRequest, map[string]any{"error": "invalid_content_hash"})
		return
	}
	path, ok := h.contentFiles[hash]
	if !ok {
		writeOfcmJSON(w, http.StatusNotFound, map[string]any{"error": "content_not_found"})
		return
	}
	w.Header().Set("Content-Type", "application/octet-stream")
	w.Header().Set("Cache-Control", "private, max-age=86400")
	http.ServeFile(w, r, path)
}

func (h *Handler) handlePolicy(w http.ResponseWriter, r *http.Request, policy ofcmcontent.Policy) {
	if r.Method != http.MethodGet {
		w.Header().Set("Allow", http.MethodGet)
		writeOfcmJSON(w, http.StatusMethodNotAllowed, map[string]any{"error": "method_not_allowed"})
		return
	}
	writeOfcmJSON(w, http.StatusOK, ofcmcontent.PolicyResponse{
		APIVersion: ofcmcontent.APIVersion, RequiredContentHash: policy.RequiredContentHash,
		RequiredCapabilities: policy.RequiredCapabilities, RequiredMods: policy.RequiredMods,
	})
}

func ofcmPolicy(cfg config.OFCM) (ofcmcontent.Policy, error) {
	return scanOfcmPolicy(cfg, nil)
}

func scanOfcmPolicy(cfg config.OFCM, objects map[string]ofcmmod.Package) (ofcmcontent.Policy, error) {
	var requirements []ofcmcontent.ModRequirement
	if cfg.ModsDirectory != "" {
		scan, err := ofcmmod.Scan(cfg.ModsDirectory, ofcmmod.ScanOptions{})
		if err != nil {
			return ofcmcontent.Policy{}, fmt.Errorf("scan OFCM server mods: %w", err)
		}
		disabled, err := ofcmmod.LoadDisabledModIDs(cfg.ModsDirectory)
		if err != nil {
			return ofcmcontent.Policy{}, err
		}
		for _, pkg := range scan.Packages {
			if disabled[pkg.Manifest.ID] {
				continue
			}
			if pkg.Manifest.Server == nil || !pkg.Manifest.Server.Enabled {
				continue
			}
			if objects != nil {
				for _, cap := range pkg.Manifest.Server.Capabilities {
					if cap == objectCapability {
						objects[pkg.Manifest.ID] = pkg
						break
					}
				}
				// RPC needs the live package list, not every water and item descriptor.
				continue
			}
			client := pkg.Manifest.Client
			hasClientContent := len(pkg.Manifest.ContentFiles) > 0 || (client != nil && client.Enabled && len(client.ContentFiles) > 0)
			if pkg.Manifest.ClientEntryAsset == "" && !hasClientContent {
				continue
			}
			payload, err := ofcmmod.LoadContent(pkg.Manifest)
			if err != nil {
				return ofcmcontent.Policy{}, fmt.Errorf("OFCM mod %s: %w", pkg.Manifest.ID, err)
			}
			requirements = append(requirements, ofcmcontent.ModRequirement{
				RequiresRuntime: payload.RequiresRuntime,
				ID:              pkg.Manifest.ID, Version: pkg.Manifest.Version,
				ClientContentHash: pkg.Manifest.Server.ExpectedClientContentHash,
				ContractHash:      pkg.ContractHash, RequiredSides: []string{"client"},
				Required: pkg.Manifest.Server.Required,
			})
		}
	}
	return ofcmcontent.NewPolicyWithMods(cfg.RequiredContentHash, cfg.RequiredCapabilities, requirements)
}

func ofcmHandshakeTTL(cfg config.OFCM) time.Duration {
	if cfg.HandshakeTTLHours <= 0 {
		return defaultOfcmHandshakeTTL
	}
	return time.Duration(cfg.HandshakeTTLHours) * time.Hour
}

func ofcmMaxBody(cfg config.OFCM) int64 {
	if cfg.MaxRequestBytes <= 0 {
		return defaultOfcmMaxBody
	}
	return int64(cfg.MaxRequestBytes)
}

func (h *Handler) handleHandshake(w http.ResponseWriter, r *http.Request, policy ofcmcontent.Policy) {
	if r.Method != http.MethodPost {
		w.Header().Set("Allow", http.MethodPost)
		writeOfcmJSON(w, http.StatusMethodNotAllowed, map[string]any{"error": "method_not_allowed"})
		return
	}
	token, ok := bearerToken(r.Header.Get("Authorization"))
	if !ok {
		writeOfcmJSON(w, http.StatusUnauthorized, map[string]any{"error": "missing_bearer_token"})
		return
	}
	info, found, err := h.tokens.LookupToken(r.Context(), token)
	if err != nil || !found || info.Userid <= 0 {
		writeOfcmJSON(w, http.StatusUnauthorized, map[string]any{"error": "invalid_token"})
		return
	}
	r.Body = http.MaxBytesReader(w, r.Body, ofcmMaxBody(h.cfg))
	defer r.Body.Close()
	var request ofcmcontent.HandshakeRequest
	decoder := json.NewDecoder(r.Body)
	decoder.DisallowUnknownFields()
	if err := decoder.Decode(&request); err != nil {
		writeOfcmJSON(w, http.StatusBadRequest, map[string]any{"error": "invalid_json", "detail": err.Error()})
		return
	}
	if err := requireJSONEOF(decoder); err != nil {
		writeOfcmJSON(w, http.StatusBadRequest, map[string]any{"error": "invalid_json", "detail": err.Error()})
		return
	}
	normalized, reason := policy.Validate(request)
	if normalized.APIVersion == "" {
		writeOfcmJSON(w, http.StatusBadRequest, map[string]any{"error": reason})
		return
	}
	binding := ofcmcontent.Binding{
		UserID: info.Userid, APIVersion: normalized.APIVersion, ClientID: normalized.ClientID,
		ContentHash: normalized.ContentHash, Mods: normalized.Mods, Capabilities: normalized.Capabilities,
		Accepted: reason == "", Reason: reason,
	}
	if binding.Accepted {
		if err := h.db.SaveOfcmContentPack(r.Context(), binding.ContentHash, normalized); err != nil {
			h.log.Error("OFCM 内容包保存失败", "userid", info.Userid, "err", err)
			writeOfcmJSON(w, http.StatusInternalServerError, map[string]any{"error": "content_pack_save_failed"})
			return
		}
	}
	ttl := ofcmHandshakeTTL(h.cfg)
	if err := h.db.saveLoginBinding(r.Context(), binding, ttl, info.LoginEpoch, len(normalized.Items)); err != nil {
		h.log.Error("OFCM 握手保存失败", "userid", info.Userid, "err", err)
		writeOfcmJSON(w, http.StatusInternalServerError, map[string]any{"error": "binding_save_failed"})
		return
	}
	now := time.Now()
	writeOfcmJSON(w, http.StatusOK, ofcmcontent.HandshakeResponse{
		Accepted: binding.Accepted, APIVersion: ofcmcontent.APIVersion, Reason: reason,
		ContentHash: binding.ContentHash, RequiredContentHash: policy.RequiredContentHash,
		RequiredCapabilities: policy.RequiredCapabilities, RequiredMods: policy.RequiredMods,
		ExpiresAt: now.Add(ttl).Unix(), ServerTime: now.Unix(),
	})
	h.log.Info("OFCM 内容协商", "userid", info.Userid, "accepted", binding.Accepted,
		"reason", reason, "content_hash", binding.ContentHash,
		"capabilities", strings.Join(binding.Capabilities, ","))
}

func (h *Handler) handleItemBindings(w http.ResponseWriter, r *http.Request) {
	if r.Method != http.MethodPost {
		w.Header().Set("Allow", http.MethodPost)
		writeOfcmJSON(w, http.StatusMethodNotAllowed, map[string]any{"error": "method_not_allowed"})
		return
	}
	token, ok := bearerToken(r.Header.Get("Authorization"))
	if !ok {
		writeOfcmJSON(w, http.StatusUnauthorized, map[string]any{"error": "missing_bearer_token"})
		return
	}
	info, found, err := h.tokens.LookupToken(r.Context(), token)
	if err != nil || !found || info.Userid <= 0 {
		writeOfcmJSON(w, http.StatusUnauthorized, map[string]any{"error": "invalid_token"})
		return
	}
	r.Body = http.MaxBytesReader(w, r.Body, ofcmMaxBody(h.cfg))
	defer r.Body.Close()
	var request ofcmcontent.ItemBindingRequest
	decoder := json.NewDecoder(r.Body)
	decoder.DisallowUnknownFields()
	if err := decoder.Decode(&request); err != nil {
		writeOfcmJSON(w, http.StatusBadRequest, map[string]any{"error": "invalid_json", "detail": err.Error()})
		return
	}
	if err := requireJSONEOF(decoder); err != nil {
		writeOfcmJSON(w, http.StatusBadRequest, map[string]any{"error": "invalid_json", "detail": err.Error()})
		return
	}
	normalized, err := ofcmcontent.NormalizeItemBindings(request)
	if err != nil {
		writeOfcmJSON(w, http.StatusBadRequest, map[string]any{"error": err.Error()})
		return
	}
	binding, found, err := h.db.LookupOfcmBinding(r.Context(), info.Userid)
	if err != nil || !found || !binding.Accepted || binding.ContentHash != normalized.ContentHash {
		writeOfcmJSON(w, http.StatusConflict, map[string]any{"error": "ofcm_binding_mismatch"})
		return
	}
	if err := h.db.bindLoginItems(r.Context(), info.Userid, normalized.ContentHash, normalized.Items, info.LoginEpoch); err != nil {
		writeOfcmJSON(w, http.StatusConflict, map[string]any{"error": "item_binding_failed", "detail": err.Error()})
		return
	}
	writeOfcmJSON(w, http.StatusOK, map[string]any{"ok": true, "bound": len(normalized.Items)})
}

func bearerToken(header string) (string, bool) {
	const prefix = "Bearer "
	if len(header) <= len(prefix) || !strings.EqualFold(header[:len(prefix)], prefix) {
		return "", false
	}
	token := strings.TrimSpace(header[len(prefix):])
	return token, token != ""
}

func requireJSONEOF(decoder *json.Decoder) error {
	var extra any
	err := decoder.Decode(&extra)
	if errors.Is(err, io.EOF) {
		return nil
	}
	if err == nil {
		return errors.New("multiple_json_values")
	}
	return err
}

func writeOfcmJSON(w http.ResponseWriter, status int, value any) {
	w.Header().Set("Content-Type", "application/json; charset=utf-8")
	w.Header().Set("Cache-Control", "no-store")
	w.WriteHeader(status)
	_ = json.NewEncoder(w).Encode(value)
}
