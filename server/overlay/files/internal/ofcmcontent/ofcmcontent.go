// Package ofcmcontent 定义 OFCM 客户端与模拟器之间的独立内容协商契约。
//
// 本包只处理纯数据与策略校验，不依赖网关、SQLite 或 RF4 Hermes 协议。
package ofcmcontent

import (
	"bytes"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"fmt"
	"sort"
	"strings"
)

const (
	// APIVersion 是当前 OFCM 协商协议版本。破坏性字段变化必须递增版本。
	APIVersion = "ofcm.v1"
	// HandshakePath 是客户端提交内容清单的 HTTPS 路径。
	HandshakePath = "/ofcm/v1/handshake"
	// PolicyPath 是只读查询服务器内容策略的 HTTPS 路径。
	PolicyPath = "/ofcm/v1/policy"
	// ItemBindingsPath 是客户端目录注入完成后回传实际数字 ID 的路径。
	ItemBindingsPath = "/ofcm/v1/item-bindings"
	// RPCPath 是 OFCM 客户端/服务端 Mod 的通用 RPC 入口。
	RPCPath = "/ofcm/v1/rpc"
	// EventsPath 是已协商客户端订阅服务端 Mod 事件的 SSE 入口。
	EventsPath = "/ofcm/v1/events"

	MaxClientIDLen  = 128
	MaxMods         = 256
	MaxCapabilities = 64

	// Map data can contain dense water masks and points of interest. Keep a
	// larger, still bounded payload for maps while ordinary content remains small.
	maxContentDataBytes = 64 * 1024
	// MaxMapContentDataBytes bounds the same map JSON at handshake, visit and admin discovery.
	MaxMapContentDataBytes  = 1024 * 1024
	maxShopContentDataBytes = 8 * 1024 * 1024
)

// Mod 描述客户端加载的一个 Mod。ContentHash 可为空；总内容哈希仍必须提交。
type Mod struct {
	RequiresRuntime *RuntimeRequirements `json:"requiresRuntime,omitempty"`
	ID              string               `json:"id"`
	Version         string               `json:"version"`
	ContentHash     string               `json:"contentHash,omitempty"`
	ContractHash    string               `json:"contractHash,omitempty"`
	Sides           []string             `json:"sides,omitempty"`
}

// ModRequirement describes the client-side contract expected for an installed
// server-side Mod. The server never trusts a client-supplied serverHash.
type ModRequirement struct {
	RequiresRuntime   *RuntimeRequirements `json:"requiresRuntime,omitempty"`
	ID                string               `json:"id"`
	Version           string               `json:"version,omitempty"`
	ClientContentHash string               `json:"clientContentHash,omitempty"`
	ContractHash      string               `json:"contractHash,omitempty"`
	RequiredSides     []string             `json:"requiredSides,omitempty"`
	Required          bool                 `json:"required"`
}

// HandshakeRequest 是 OFCM 客户端提交给模拟器的内容声明。
type HandshakeRequest struct {
	APIVersion   string              `json:"apiVersion"`
	ClientID     string              `json:"clientId"`
	ContentHash  string              `json:"contentHash"`
	Mods         []Mod               `json:"mods,omitempty"`
	Capabilities []string            `json:"capabilities,omitempty"`
	Content      []ContentDefinition `json:"content,omitempty"`
	Items        []ItemDefinition    `json:"items,omitempty"`
}

// ContentDefinition 是任意创意内容的通用服务端描述。未知 kind 允许持久化，
// 由对应的 OFCM 内容模块在后续版本解释，服务端不需要提前理解全部玩法。
type ContentDefinition struct {
	ID          string            `json:"id"`
	OwnerModID  string            `json:"ownerModId,omitempty"`
	Kind        string            `json:"kind"`
	DisplayName string            `json:"displayName,omitempty"`
	Properties  map[string]string `json:"properties,omitempty"`
	Data        json.RawMessage   `json:"data,omitempty"`
}

// ItemDefinition 是服务端可创建实例的最小物品定义。NumericID 必须与客户端
// 注入到物品目录的定义一致，并位于 OFCM 保留区间。
type ItemDefinition struct {
	ID               string            `json:"id"`
	SystemID         string            `json:"systemId"`
	DisplayName      string            `json:"displayName"`
	Kind             string            `json:"kind,omitempty"`
	Brand            string            `json:"brand,omitempty"`
	CategoryID       int64             `json:"categoryId"`
	NumericID        int64             `json:"numericId"`
	ConfigType       string            `json:"configType,omitempty"`
	ConfigFields     map[string]string `json:"configFields,omitempty"`
	ServerAttributes json.RawMessage   `json:"serverAttributes,omitempty"`
	AssetIDs         []string          `json:"assetIds,omitempty"`
	TemplateSystemID string            `json:"templateSystemId,omitempty"`
}

const MaxAuthoritativeNumericID int64 = 2_147_483_647

// ItemBindingRequest 在客户端完成物品目录注入后提交实际 numericId。
type ItemBindingRequest struct {
	ContentHash string        `json:"contentHash"`
	Items       []ItemBinding `json:"items"`
}

type ItemBinding struct {
	SystemID  string `json:"systemId"`
	NumericID int64  `json:"numericId"`
}

// NormalizeItemBindings 校验绑定请求并返回稳定排序后的副本。
func NormalizeItemBindings(request ItemBindingRequest) (ItemBindingRequest, error) {
	hash, err := NormalizeContentHash(request.ContentHash)
	if err != nil {
		return ItemBindingRequest{}, err
	}
	if len(request.Items) == 0 || len(request.Items) > 1024 {
		return ItemBindingRequest{}, fmt.Errorf("invalid_item_binding_count")
	}
	seenSystem := make(map[string]struct{}, len(request.Items))
	seenNumeric := make(map[int64]struct{}, len(request.Items))
	items := make([]ItemBinding, 0, len(request.Items))
	for _, item := range request.Items {
		systemID := strings.TrimSpace(item.SystemID)
		if systemID == "" || !validContentToken(systemID) || item.NumericID <= 0 || item.NumericID > MaxAuthoritativeNumericID {
			return ItemBindingRequest{}, fmt.Errorf("invalid_item_binding")
		}
		if _, exists := seenSystem[systemID]; exists {
			return ItemBindingRequest{}, fmt.Errorf("duplicate_item_binding:%s", systemID)
		}
		if _, exists := seenNumeric[item.NumericID]; exists {
			return ItemBindingRequest{}, fmt.Errorf("duplicate_item_numeric_id:%d", item.NumericID)
		}
		seenSystem[systemID] = struct{}{}
		seenNumeric[item.NumericID] = struct{}{}
		items = append(items, ItemBinding{SystemID: systemID, NumericID: item.NumericID})
	}
	sort.Slice(items, func(i, j int) bool { return items[i].SystemID < items[j].SystemID })
	return ItemBindingRequest{ContentHash: hash, Items: items}, nil
}

// RPCRequest is the versioned OFCM client/server Mod RPC request.
type RPCRequest struct {
	APIVersion string          `json:"apiVersion"`
	RequestID  string          `json:"requestId,omitempty"`
	ModID      string          `json:"modId,omitempty"`
	Method     string          `json:"method"`
	Payload    json.RawMessage `json:"payload,omitempty"`
}

// RPCEvent is pushed to a client over the authenticated OFCM SSE channel.
type RPCEvent struct {
	EventID    string          `json:"eventId,omitempty"`
	ModID      string          `json:"modId,omitempty"`
	Event      string          `json:"event"`
	Payload    json.RawMessage `json:"payload,omitempty"`
	ServerTime int64           `json:"serverTime"`
}

// RPCResponse is returned for both successful and business-level RPC results.
type RPCResponse struct {
	RequestID string          `json:"requestId,omitempty"`
	OK        bool            `json:"ok"`
	Result    json.RawMessage `json:"result,omitempty"`
	Error     string          `json:"error,omitempty"`
}

// HandshakeResponse 是服务端对本次协商的明确结论。
type HandshakeResponse struct {
	Accepted             bool             `json:"accepted"`
	APIVersion           string           `json:"apiVersion"`
	Reason               string           `json:"reason,omitempty"`
	ContentHash          string           `json:"contentHash,omitempty"`
	RequiredContentHash  string           `json:"requiredContentHash,omitempty"`
	RequiredCapabilities []string         `json:"requiredCapabilities"`
	RequiredMods         []ModRequirement `json:"requiredMods,omitempty"`
	ExpiresAt            int64            `json:"expiresAt,omitempty"`
	ServerTime           int64            `json:"serverTime"`
}

// Policy 是管理员配置的内容准入策略。
type Policy struct {
	RequiredContentHash  string
	RequiredCapabilities []string
	RequiredMods         []ModRequirement
}

// PolicyResponse 是无身份依赖的只读策略响应。
type PolicyResponse struct {
	APIVersion           string           `json:"apiVersion"`
	RequiredContentHash  string           `json:"requiredContentHash,omitempty"`
	RequiredCapabilities []string         `json:"requiredCapabilities"`
	RequiredMods         []ModRequirement `json:"requiredMods,omitempty"`
}

// Binding 是某个已认证玩家最近一次 OFCM 协商结果。
type Binding struct {
	UserID       int64    `json:"userId"`
	APIVersion   string   `json:"apiVersion"`
	ClientID     string   `json:"clientId"`
	ContentHash  string   `json:"contentHash"`
	Mods         []Mod    `json:"mods"`
	Capabilities []string `json:"capabilities"`
	Accepted     bool     `json:"accepted"`
	Reason       string   `json:"reason,omitempty"`
	UpdatedAt    int64    `json:"updatedAt"`
	ExpiresAt    int64    `json:"expiresAt"`
}

// SessionSummary 是传给 gameserver 的最小已校验内容摘要。
type SessionSummary struct {
	APIVersion   string   `json:"apiVersion"`
	ClientID     string   `json:"clientId"`
	ContentHash  string   `json:"contentHash"`
	ModIDs       []string `json:"modIds"`
	Capabilities []string `json:"capabilities"`
}

// NewPolicy 规范化并校验管理员策略。空内容哈希表示只要求完成协商，不锁定具体内容。
func NewPolicy(requiredContentHash string, requiredCapabilities []string) (Policy, error) {
	return NewPolicyWithMods(requiredContentHash, requiredCapabilities, nil)
}

// NewPolicyWithMods extends the base policy with per-Mod client contract checks.
func NewPolicyWithMods(
	requiredContentHash string,
	requiredCapabilities []string,
	requiredMods []ModRequirement,
) (Policy, error) {
	hash, err := normalizeOptionalHash(requiredContentHash)
	if err != nil {
		return Policy{}, fmt.Errorf("required_content_hash: %w", err)
	}
	caps, err := NormalizeCapabilities(requiredCapabilities)
	if err != nil {
		return Policy{}, fmt.Errorf("required_capabilities: %w", err)
	}
	mods, err := normalizeModRequirements(requiredMods)
	if err != nil {
		return Policy{}, fmt.Errorf("required_mods: %w", err)
	}
	return Policy{RequiredContentHash: hash, RequiredCapabilities: caps, RequiredMods: mods}, nil
}

// Validate 校验并规范化请求；返回空 reason 表示通过。
func (p Policy) Validate(req HandshakeRequest) (HandshakeRequest, string) {
	normalized, err := NormalizeRequest(req)
	if err != nil {
		return HandshakeRequest{}, err.Error()
	}
	if p.RequiredContentHash != "" && normalized.ContentHash != p.RequiredContentHash {
		return normalized, "content_hash_mismatch"
	}
	have := make(map[string]struct{}, len(normalized.Capabilities))
	for _, capability := range normalized.Capabilities {
		have[capability] = struct{}{}
	}
	for _, required := range p.RequiredCapabilities {
		if _, ok := have[required]; !ok {
			return normalized, "missing_capability:" + required
		}
	}
	if reason := p.ValidateMods(normalized.Mods); reason != "" {
		return normalized, reason
	}
	return normalized, ""
}

// ValidateBinding 重新按当前策略检查历史绑定，供 realtime 在建会话前使用。
func (p Policy) ValidateBinding(binding Binding) string {
	if !binding.Accepted {
		if binding.Reason != "" {
			return "handshake_rejected:" + binding.Reason
		}
		return "handshake_rejected"
	}
	if binding.APIVersion != APIVersion {
		return "api_version_mismatch"
	}
	if p.RequiredContentHash != "" && binding.ContentHash != p.RequiredContentHash {
		return "content_hash_mismatch"
	}
	have := make(map[string]struct{}, len(binding.Capabilities))
	for _, capability := range binding.Capabilities {
		have[capability] = struct{}{}
	}
	for _, required := range p.RequiredCapabilities {
		if _, ok := have[required]; !ok {
			return "missing_capability:" + required
		}
	}
	if reason := p.ValidateMods(binding.Mods); reason != "" {
		return reason
	}
	return ""
}

// ValidateMods checks client Mod entries against server-side package requirements.
func (p Policy) ValidateMods(mods []Mod) string {
	have := make(map[string]Mod, len(mods))
	for _, mod := range mods {
		have[strings.ToLower(mod.ID)] = mod
	}
	for _, required := range p.RequiredMods {
		mod, ok := have[strings.ToLower(required.ID)]
		if !ok {
			if required.Required {
				return "missing_client_mod:" + required.ID
			}
			continue
		}
		if !matchesRuntime(mod.RequiresRuntime, required.RequiresRuntime) {
			return "mod_runtime_mismatch:" + required.ID
		}
		delete(have, strings.ToLower(required.ID))
		if required.Version != "" && mod.Version != required.Version {
			return "mod_version_mismatch:" + required.ID
		}
		if required.ClientContentHash != "" && mod.ContentHash != required.ClientContentHash {
			return "mod_content_hash_mismatch:" + required.ID
		}
		if required.ContractHash != "" && mod.ContractHash != required.ContractHash {
			return "mod_contract_hash_mismatch:" + required.ID
		}
		for _, side := range required.RequiredSides {
			found := false
			for _, actual := range mod.Sides {
				if actual == side {
					found = true
					break
				}
			}
			if !found {
				return "mod_side_mismatch:" + required.ID + ":" + side
			}
		}
	}
	for _, mod := range mods {
		if _, extra := have[strings.ToLower(mod.ID)]; extra && mod.RequiresRuntime != nil {
			return "missing_server_mod:" + mod.ID
		}
	}
	return ""
}

// NormalizeRequest 校验长度、版本、哈希和能力，并返回稳定排序后的副本。
func NormalizeRequest(req HandshakeRequest) (HandshakeRequest, error) {
	if req.APIVersion != APIVersion {
		return HandshakeRequest{}, fmt.Errorf("unsupported_api_version")
	}
	clientID := strings.TrimSpace(req.ClientID)
	if clientID == "" {
		return HandshakeRequest{}, fmt.Errorf("client_id_required")
	}
	if len(clientID) > MaxClientIDLen {
		return HandshakeRequest{}, fmt.Errorf("client_id_too_long")
	}
	hash, err := NormalizeContentHash(req.ContentHash)
	if err != nil {
		return HandshakeRequest{}, err
	}
	if len(req.Mods) > MaxMods {
		return HandshakeRequest{}, fmt.Errorf("too_many_mods")
	}
	mods := make([]Mod, 0, len(req.Mods))
	seenMods := make(map[string]struct{}, len(req.Mods))
	for _, mod := range req.Mods {
		id := strings.TrimSpace(mod.ID)
		version := strings.TrimSpace(mod.Version)
		if id == "" || len(id) > 128 {
			return HandshakeRequest{}, fmt.Errorf("invalid_mod_id")
		}
		if len(version) > 64 {
			return HandshakeRequest{}, fmt.Errorf("mod_version_too_long")
		}
		modHash, err := normalizeOptionalHash(mod.ContentHash)
		if err != nil {
			return HandshakeRequest{}, fmt.Errorf("mod_content_hash: %w", err)
		}
		contractHash, err := normalizeOptionalHash(mod.ContractHash)
		if err != nil {
			return HandshakeRequest{}, fmt.Errorf("mod_contract_hash: %w", err)
		}
		sides, err := normalizeModSides(mod.Sides)
		if err != nil {
			return HandshakeRequest{}, fmt.Errorf("mod_sides: %w", err)
		}
		key := strings.ToLower(id)
		if _, exists := seenMods[key]; exists {
			return HandshakeRequest{}, fmt.Errorf("duplicate_mod_id:%s", id)
		}
		seenMods[key] = struct{}{}
		runtime, err := sharedRuntime(mod.RequiresRuntime)
		if err != nil {
			return HandshakeRequest{}, fmt.Errorf("mod_runtime:%s:%w", id, err)
		}
		mods = append(mods, Mod{
			RequiresRuntime: runtime,
			ID:              id, Version: version, ContentHash: modHash, ContractHash: contractHash, Sides: sides,
		})
	}
	sort.Slice(mods, func(i, j int) bool {
		if strings.EqualFold(mods[i].ID, mods[j].ID) {
			return mods[i].ID < mods[j].ID
		}
		return strings.ToLower(mods[i].ID) < strings.ToLower(mods[j].ID)
	})
	caps, err := NormalizeCapabilities(req.Capabilities)
	if err != nil {
		return HandshakeRequest{}, err
	}
	// Handshakes can carry a subset of a package. Resolve service links only on full loads.
	content, err := normalizeContent(req.Content, false)
	if err != nil {
		return HandshakeRequest{}, err
	}
	items, err := normalizeItems(req.Items)
	if err != nil {
		return HandshakeRequest{}, err
	}
	modIDs := make(map[string]struct{}, len(mods))
	for _, mod := range mods {
		modIDs[strings.ToLower(strings.TrimSpace(mod.ID))] = struct{}{}
	}
	for index := range content {
		owner := strings.TrimSpace(content[index].OwnerModID)
		if owner == "" && len(mods) == 1 {
			owner = mods[0].ID
			content[index].OwnerModID = owner
		}
		if owner == "" {
			return HandshakeRequest{}, fmt.Errorf("content_owner_required:%s", content[index].ID)
		}
		if _, ok := modIDs[strings.ToLower(owner)]; !ok {
			return HandshakeRequest{}, fmt.Errorf("content_owner_not_declared:%s", content[index].ID)
		}
	}
	return HandshakeRequest{
		APIVersion:   APIVersion,
		ClientID:     clientID,
		ContentHash:  hash,
		Mods:         mods,
		Capabilities: caps,
		Content:      content,
		Items:        items,
	}, nil
}

// NormalizeContent validates a complete server package, including cross-file service links.
func NormalizeContent(values []ContentDefinition) ([]ContentDefinition, error) {
	return normalizeContent(values, true)
}

// NormalizeItems validates and canonicalizes item definition lists.
func NormalizeItems(values []ItemDefinition) ([]ItemDefinition, error) {
	return normalizeItems(values)
}

func normalizeContent(values []ContentDefinition, completePackage bool) ([]ContentDefinition, error) {
	if len(values) > 4096 {
		return nil, fmt.Errorf("too_many_content_definitions")
	}
	out := make([]ContentDefinition, 0, len(values))
	mapAliases := make(map[string]string)
	travel := make(map[string]bool)
	seen := make(map[string]struct{}, len(values))
	for _, value := range values {
		id := strings.TrimSpace(value.ID)
		kind := strings.TrimSpace(value.Kind)
		if id == "" || len(id) > 256 || kind == "" || len(kind) > 96 {
			return nil, fmt.Errorf("invalid_content_definition")
		}
		if _, exists := seen[id]; exists {
			return nil, fmt.Errorf("duplicate_content_id:%s", id)
		}
		seen[id] = struct{}{}
		if len(value.Properties) > 128 {
			return nil, fmt.Errorf("too_many_content_properties")
		}
		dataLimit := maxContentDataBytes
		switch {
		case strings.EqualFold(kind, "map"):
			dataLimit = MaxMapContentDataBytes
		case strings.EqualFold(kind, "shop"):
			dataLimit = maxShopContentDataBytes
		}
		data, err := normalizeObjectJSON(value.Data, dataLimit)
		if err != nil {
			return nil, fmt.Errorf("invalid_content_data:%s", id)
		}
		properties := make(map[string]string, len(value.Properties))
		for key, val := range value.Properties {
			if len(key) > 128 || len(val) > 16384 {
				return nil, fmt.Errorf("content_property_too_large")
			}
			properties[key] = val
		}
		if strings.EqualFold(kind, "map") {
			dest, err := ParseMapTravel(properties, data)
			if err != nil {
				return nil, fmt.Errorf("map %s: %w", id, err)
			}
			if dest != nil && dest.Mode == "independent" {
				properties["travelMode"] = dest.Mode
			}
			if completePackage {
				travel[id] = dest != nil
			} else if _, err := ParseMapPoints(id, data); err != nil {
				return nil, err
			}
			if err := validateMapDefinition(mapAliases, id, properties, data, completePackage); err != nil {
				return nil, err
			}
		}
		out = append(out, ContentDefinition{
			ID:          id,
			OwnerModID:  strings.TrimSpace(value.OwnerModID),
			Kind:        kind,
			DisplayName: truncateString(strings.TrimSpace(value.DisplayName), 256),
			Properties:  properties,
			Data:        data,
		})
	}
	if len(travel) > 0 {
		shops := make(map[string]ContentDefinition)
		for _, d := range out {
			if strings.EqualFold(d.Kind, "shop") {
				shops[d.ID] = d
			}
		}
		for _, d := range out {
			if registered, isMap := travel[d.ID]; isMap {
				if err := validateMapServices(d, registered, shops); err != nil {
					return nil, err
				}
			}
		}
	}
	sort.Slice(out, func(i, j int) bool { return out[i].ID < out[j].ID })
	return out, nil
}

// Keep one map per alias in the active content set, including legacy data fields.
func validateMapDefinition(owners map[string]string, id string, properties map[string]string, raw json.RawMessage, completePackage bool) error {
	var data map[string]any
	if err := json.Unmarshal(raw, &data); err != nil {
		return err
	}
	aliases := []string{id}
	// Grouped water uses the same key precedence as store.MapLocationKey.
	var location string
	for _, field := range []struct{ name, legacy string }{
		{"serverLocationKey", "server_location_key"}, {"mapKey", "map_key"},
		{"sceneName", "scene_name"}, {"sceneAssetPath", "scene_asset_path"},
	} {
		var chosen string
		for _, key := range []string{field.name, field.legacy} {
			for _, candidate := range []any{properties[key], data[key]} {
				if candidate == nil {
					continue
				}
				value, ok := candidate.(string)
				if !ok {
					return fmt.Errorf("invalid_map_field:%s:%s", id, key)
				}
				value = strings.TrimSpace(value)
				if value == "" {
					continue
				}
				if chosen != "" && chosen != value {
					return fmt.Errorf("conflicting_map_field:%s:%s", id, field.name)
				}
				chosen = value
			}
		}
		if chosen != "" {
			aliases = append(aliases, chosen)
			if location == "" && field.name != "sceneAssetPath" {
				location = chosen
			}
		}
	}
	if completePackage {
		if err := validateMapWater(data, location); err != nil {
			return fmt.Errorf("map %s: %w", id, err)
		}
	}
	for _, alias := range aliases {
		key := strings.ToLower(strings.ReplaceAll(alias, "\\", "/"))
		if previous := owners[key]; previous != "" && previous != id {
			return fmt.Errorf("map_alias_conflict:%s:%s:%s", alias, previous, id)
		}
		owners[key] = id
	}
	return nil
}

func normalizeItems(values []ItemDefinition) ([]ItemDefinition, error) {
	if len(values) > 1024 {
		return nil, fmt.Errorf("too_many_item_definitions")
	}
	out := make([]ItemDefinition, 0, len(values))
	seenIDs := make(map[string]struct{}, len(values))
	seenSystemIDs := make(map[string]struct{}, len(values))
	seenNumericIDs := make(map[int64]struct{}, len(values))
	for _, value := range values {
		id := strings.TrimSpace(value.ID)
		systemID := strings.TrimSpace(value.SystemID)
		if id == "" || len(id) > 256 || systemID == "" || len(systemID) > 96 {
			return nil, fmt.Errorf("invalid_item_definition")
		}
		if !validContentToken(systemID) {
			return nil, fmt.Errorf("invalid_item_system_id:%s", systemID)
		}
		if value.CategoryID <= 0 || value.CategoryID > 256 {
			return nil, fmt.Errorf("invalid_item_category:%s", systemID)
		}
		if value.NumericID < 0 || value.NumericID > MaxAuthoritativeNumericID {
			return nil, fmt.Errorf("invalid_item_numeric_id:%s", systemID)
		}
		if _, exists := seenIDs[id]; exists {
			return nil, fmt.Errorf("duplicate_item_id:%s", id)
		}
		if _, exists := seenSystemIDs[systemID]; exists {
			return nil, fmt.Errorf("duplicate_item_system_id:%s", systemID)
		}
		if value.NumericID > 0 {
			if _, exists := seenNumericIDs[value.NumericID]; exists {
				return nil, fmt.Errorf("duplicate_item_numeric_id:%d", value.NumericID)
			}
			seenNumericIDs[value.NumericID] = struct{}{}
		}
		seenIDs[id] = struct{}{}
		seenSystemIDs[systemID] = struct{}{}
		attrs, err := normalizeItemAttributes(value.ServerAttributes)
		if err != nil {
			return nil, fmt.Errorf("invalid_item_server_attributes:%s", systemID)
		}
		fields := make(map[string]string, len(value.ConfigFields))
		for key, val := range value.ConfigFields {
			if len(key) > 128 || len(val) > 4096 {
				return nil, fmt.Errorf("item_config_field_too_large:%s", systemID)
			}
			fields[key] = val
		}
		assets := make([]string, 0, len(value.AssetIDs))
		for _, assetID := range value.AssetIDs {
			assetID = strings.TrimSpace(assetID)
			if assetID != "" && len(assetID) <= 256 {
				assets = append(assets, assetID)
			}
		}
		out = append(out, ItemDefinition{
			ID:               id,
			SystemID:         systemID,
			DisplayName:      truncateString(strings.TrimSpace(value.DisplayName), 256),
			Kind:             truncateString(strings.TrimSpace(value.Kind), 96),
			Brand:            truncateString(strings.TrimSpace(value.Brand), 256),
			CategoryID:       value.CategoryID,
			NumericID:        value.NumericID,
			ConfigType:       truncateString(strings.TrimSpace(value.ConfigType), 128),
			ConfigFields:     fields,
			ServerAttributes: attrs,
			AssetIDs:         assets,
			TemplateSystemID: truncateString(strings.TrimSpace(value.TemplateSystemID), 96),
		})
	}
	sort.Slice(out, func(i, j int) bool { return out[i].SystemID < out[j].SystemID })
	return out, nil
}

// normalizeItemAttributes sorts object keys, including nested ones, without
// rounding integer identifiers or masks through float64.
func normalizeItemAttributes(value json.RawMessage) (json.RawMessage, error) {
	if len(value) == 0 {
		return json.RawMessage("{}"), nil
	}
	if len(value) > 32768 {
		return nil, fmt.Errorf("json_too_large")
	}
	decoder := json.NewDecoder(bytes.NewReader(value))
	decoder.UseNumber()
	var object map[string]any
	// Decode alone would accept the first of several concatenated objects.
	if !json.Valid(value) || decoder.Decode(&object) != nil || object == nil {
		return nil, fmt.Errorf("json_object_required")
	}
	return json.Marshal(object)
}

func normalizeObjectJSON(value json.RawMessage, maxBytes int) (json.RawMessage, error) {
	if len(value) == 0 {
		return json.RawMessage("{}"), nil
	}
	if len(value) > maxBytes {
		return nil, fmt.Errorf("json_too_large")
	}
	var object map[string]any
	if err := json.Unmarshal(value, &object); err != nil || object == nil {
		return nil, fmt.Errorf("json_object_required")
	}
	normalized, err := json.Marshal(object)
	if err != nil {
		return nil, err
	}
	return normalized, nil
}

// LocalSystemPrefix scopes short names to the mod that declared them.
func LocalSystemPrefix(owner string) string {
	hash := sha256.Sum256([]byte(owner))
	return fmt.Sprintf("ofcm_%x_", hash[:8])
}

// ResolveSystemID expands @local names consistently in definitions and native shops.
func ResolveSystemID(owner, value string) (string, error) {
	value = strings.TrimSpace(value)
	if !strings.HasPrefix(value, "@") {
		return value, nil
	}
	local := value[1:]
	if len(local) < 1 || len(local) > 74 || strings.Trim(local, "abcdefghijklmnopqrstuvwxyz0123456789_") != "" {
		return "", fmt.Errorf("invalid local content name %q", value)
	}
	return LocalSystemPrefix(owner) + local, nil
}

func validContentToken(value string) bool {
	for _, ch := range value {
		if (ch < 'a' || ch > 'z') && (ch < 'A' || ch > 'Z') &&
			(ch < '0' || ch > '9') && ch != '_' && ch != '-' && ch != '.' {
			return false
		}
	}
	return true
}

func truncateString(value string, maxLen int) string {
	if len(value) <= maxLen {
		return value
	}
	return value[:maxLen]
}

// NormalizeCapabilities 去空白、转小写、去重并排序。
func NormalizeCapabilities(values []string) ([]string, error) {
	if len(values) > MaxCapabilities {
		return nil, fmt.Errorf("too_many_capabilities")
	}
	seen := make(map[string]struct{}, len(values))
	out := make([]string, 0, len(values))
	for _, value := range values {
		capability := strings.ToLower(strings.TrimSpace(value))
		if capability == "" {
			continue
		}
		if len(capability) > 96 {
			return nil, fmt.Errorf("capability_too_long")
		}
		for _, ch := range capability {
			if (ch < 'a' || ch > 'z') && (ch < '0' || ch > '9') && ch != '.' && ch != '_' && ch != '-' {
				return nil, fmt.Errorf("invalid_capability:%s", capability)
			}
		}
		if _, exists := seen[capability]; exists {
			continue
		}
		seen[capability] = struct{}{}
		out = append(out, capability)
	}
	sort.Strings(out)
	return out, nil
}

func normalizeModSides(values []string) ([]string, error) {
	if len(values) == 0 {
		return []string{"client"}, nil
	}
	seen := make(map[string]struct{}, len(values))
	out := make([]string, 0, len(values))
	for _, value := range values {
		value = strings.ToLower(strings.TrimSpace(value))
		switch value {
		case "client", "server":
		default:
			return nil, fmt.Errorf("invalid_mod_side:%s", value)
		}
		if _, ok := seen[value]; ok {
			continue
		}
		seen[value] = struct{}{}
		out = append(out, value)
	}
	sort.Strings(out)
	return out, nil
}

func normalizeModRequirements(values []ModRequirement) ([]ModRequirement, error) {
	if len(values) > MaxMods {
		return nil, fmt.Errorf("too_many_required_mods")
	}
	out := make([]ModRequirement, 0, len(values))
	seen := make(map[string]struct{}, len(values))
	for _, value := range values {
		id := strings.TrimSpace(value.ID)
		if id == "" || len(id) > 128 {
			return nil, fmt.Errorf("invalid_mod_requirement")
		}
		clientHash, err := normalizeOptionalHash(value.ClientContentHash)
		if err != nil {
			return nil, fmt.Errorf("invalid_client_content_hash:%s", id)
		}
		contractHash, err := normalizeOptionalHash(value.ContractHash)
		if err != nil {
			return nil, fmt.Errorf("invalid_contract_hash:%s", id)
		}
		sides, err := normalizeModSides(value.RequiredSides)
		if err != nil {
			return nil, fmt.Errorf("invalid_required_sides:%s", id)
		}
		key := strings.ToLower(id)
		if _, ok := seen[key]; ok {
			return nil, fmt.Errorf("duplicate_required_mod:%s", id)
		}
		seen[key] = struct{}{}
		runtime, err := sharedRuntime(value.RequiresRuntime)
		if err != nil {
			return nil, fmt.Errorf("mod_runtime:%s:%w", id, err)
		}
		out = append(out, ModRequirement{
			RequiresRuntime: runtime,
			ID:              id, Version: strings.TrimSpace(value.Version), ClientContentHash: clientHash,
			ContractHash: contractHash, RequiredSides: sides, Required: value.Required,
		})
	}
	sort.Slice(out, func(i, j int) bool { return strings.ToLower(out[i].ID) < strings.ToLower(out[j].ID) })
	return out, nil
}

// NormalizeContentHash 校验 SHA-256 十六进制格式并统一为小写。
func NormalizeContentHash(value string) (string, error) {
	hash := strings.ToLower(strings.TrimSpace(value))
	if len(hash) != sha256.Size*2 {
		return "", fmt.Errorf("invalid_content_hash")
	}
	if _, err := hex.DecodeString(hash); err != nil {
		return "", fmt.Errorf("invalid_content_hash")
	}
	return hash, nil
}

func normalizeOptionalHash(value string) (string, error) {
	if strings.TrimSpace(value) == "" {
		return "", nil
	}
	return NormalizeContentHash(value)
}

// Summary 把已验证绑定压缩成 gameserver 会话所需的摘要。
func (b Binding) Summary() SessionSummary {
	modIDs := make([]string, 0, len(b.Mods))
	for _, mod := range b.Mods {
		modIDs = append(modIDs, mod.ID)
	}
	return SessionSummary{
		APIVersion:   b.APIVersion,
		ClientID:     b.ClientID,
		ContentHash:  b.ContentHash,
		ModIDs:       modIDs,
		Capabilities: append([]string(nil), b.Capabilities...),
	}
}
