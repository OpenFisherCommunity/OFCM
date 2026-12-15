package ofcmcontent

import (
	"encoding/json"
	"strings"
	"testing"
)

const testHash = "3211c7f4a109ab41ac2b9884adea1a140f770e979d38ed697da2972c0abd3de5"

func TestMapAliases(t *testing.T) {
	first := ContentDefinition{ID: "a.map", Kind: "map", Properties: map[string]string{
		"mapKey": "lake", "sceneName": "lake", "sceneAssetPath": "Assets/North.unity",
	}, Data: json.RawMessage(`{"serverLocationKey":"level_north"}`)}
	second := ContentDefinition{ID: "b.map", Kind: "map", Properties: map[string]string{"mapKey": "south"}}
	if _, err := NormalizeContent([]ContentDefinition{first, second}); err != nil {
		t.Fatal(err)
	}
	for _, alias := range []string{"A.MAP", "LAKE", "level_north", `assets\North.unity`} {
		second.Properties["mapKey"] = alias
		if _, err := NormalizeContent([]ContentDefinition{first, second}); err == nil ||
			!strings.Contains(err.Error(), "a.map:b.map") {
			t.Fatalf("expected conflict for %s, got %v", alias, err)
		}
	}
	first.Properties["serverLocationKey"] = "wrong"
	if _, err := NormalizeContent([]ContentDefinition{first}); err == nil || !strings.Contains(err.Error(), "conflicting_map_field") {
		t.Fatalf("accepted inconsistent map fields: %v", err)
	}
}

func TestNormalizeRequestSortsAndDeduplicates(t *testing.T) {
	req, err := NormalizeRequest(HandshakeRequest{
		APIVersion:   APIVersion,
		ClientID:     "  test-client  ",
		ContentHash:  strings.ToUpper(testHash),
		Capabilities: []string{" Chat.Commands ", "content.items", "content.items"},
		Mods: []Mod{
			{ID: "z.mod", Version: "2.0.0"},
			{ID: "a.mod", Version: "1.0.0", ContentHash: strings.ToUpper(testHash)},
		},
	})
	if err != nil {
		t.Fatal(err)
	}
	if req.ClientID != "test-client" || req.ContentHash != testHash {
		t.Fatalf("normalization mismatch: %+v", req)
	}
	if len(req.Capabilities) != 2 || req.Capabilities[0] != "chat.commands" || req.Capabilities[1] != "content.items" {
		t.Fatalf("capabilities=%v", req.Capabilities)
	}
	if len(req.Mods) != 2 || req.Mods[0].ID != "a.mod" || req.Mods[1].ID != "z.mod" {
		t.Fatalf("mods=%+v", req.Mods)
	}
}

func TestPolicyValidation(t *testing.T) {
	policy, err := NewPolicy(strings.ToUpper(testHash), []string{"Content.Items", "chat.commands"})
	if err != nil {
		t.Fatal(err)
	}
	if policy.RequiredContentHash != testHash || len(policy.RequiredCapabilities) != 2 {
		t.Fatalf("policy=%+v", policy)
	}
	req := HandshakeRequest{
		APIVersion:   APIVersion,
		ClientID:     "client",
		ContentHash:  testHash,
		Capabilities: []string{"content.items", "chat.commands"},
	}
	if _, reason := policy.Validate(req); reason != "" {
		t.Fatalf("expected accepted, reason=%q", reason)
	}
	req.ContentHash = strings.Repeat("0", 64)
	if _, reason := policy.Validate(req); reason != "content_hash_mismatch" {
		t.Fatalf("reason=%q", reason)
	}
	req.ContentHash = testHash
	req.Capabilities = []string{"content.items"}
	if _, reason := policy.Validate(req); reason != "missing_capability:chat.commands" {
		t.Fatalf("reason=%q", reason)
	}
}

func TestValidateBindingChecksCurrentPolicy(t *testing.T) {
	policy, err := NewPolicy(testHash, []string{"content.items"})
	if err != nil {
		t.Fatal(err)
	}
	binding := Binding{
		APIVersion:   APIVersion,
		ContentHash:  testHash,
		Capabilities: []string{"content.items"},
		Accepted:     true,
	}
	if reason := policy.ValidateBinding(binding); reason != "" {
		t.Fatalf("reason=%q", reason)
	}
	binding.APIVersion = "ofcm.v0"
	if reason := policy.ValidateBinding(binding); reason != "api_version_mismatch" {
		t.Fatalf("reason=%q", reason)
	}
	binding.APIVersion = APIVersion
	binding.Accepted = false
	binding.Reason = "content_hash_mismatch"
	if reason := policy.ValidateBinding(binding); reason != "handshake_rejected:content_hash_mismatch" {
		t.Fatalf("reason=%q", reason)
	}
}

func TestRejectsMalformedHashAndCapability(t *testing.T) {
	base := HandshakeRequest{APIVersion: APIVersion, ClientID: "client", ContentHash: testHash}
	badHash := base
	badHash.ContentHash = "abc"
	if _, err := NormalizeRequest(badHash); err == nil {
		t.Fatal("expected malformed hash rejection")
	}
	badCapability := base
	badCapability.Capabilities = []string{"content items"}
	if _, err := NormalizeRequest(badCapability); err == nil {
		t.Fatal("expected invalid capability rejection")
	}
}

func TestNormalizeItemDefinitions(t *testing.T) {
	req := HandshakeRequest{
		APIVersion:  APIVersion,
		ClientID:    "client",
		ContentHash: testHash,
	}
	req.Items = []ItemDefinition{{
		ID: "mod.float", SystemID: "ofcm_float", DisplayName: "OFCM Float",
		CategoryID: 28, NumericID: 16434,
		ConfigType: "jjpfbijlcgl", ServerAttributes: []byte(`{"hgaijieklek":20992}`),
	}}
	normalized, err := NormalizeRequest(req)
	if err != nil {
		t.Fatal(err)
	}
	if len(normalized.Items) != 1 || normalized.Items[0].SystemID != "ofcm_float" {
		t.Fatalf("items=%+v", normalized.Items)
	}
	req.Items[0].NumericID = -1
	if _, err := NormalizeRequest(req); err == nil {
		t.Fatal("expected negative numeric id rejection")
	}
	req.Items[0].NumericID = 16434
	req.Items[0].ServerAttributes = []byte(`[]`)
	if _, err := NormalizeRequest(req); err == nil {
		t.Fatal("expected non-object serverAttributes rejection")
	}
}

func TestItemAttributePrecision(t *testing.T) {
	raw := []byte(`{"z":{"n":9007199254740993,"a":1},"a":[-9007199254740993,0.25]}`)
	got, err := normalizeItemAttributes(raw)
	if err != nil || string(got) != `{"a":[-9007199254740993,0.25],"z":{"a":1,"n":9007199254740993}}` {
		t.Fatalf("normalized: %s, err: %v", got, err)
	}
	for _, invalid := range []string{"{}{}", "[]", "null", "{} extra", `{"k":"` + strings.Repeat("x", 32768) + `"}`} {
		if _, err := normalizeItemAttributes([]byte(invalid)); err == nil {
			t.Fatalf("accepted invalid attributes: %.40s", invalid)
		}
	}
}

func TestNormalizeMapContentData(t *testing.T) {
	req := HandshakeRequest{
		APIVersion:  APIVersion,
		ClientID:    "client",
		ContentHash: testHash,
		Mods:        []Mod{{ID: "example.mod", Version: "1.0.0"}},
		Content: []ContentDefinition{{
			ID:          "example.mod.lake_map",
			OwnerModID:  "example.mod",
			Kind:        "map",
			DisplayName: "Community Lake",
			Properties: map[string]string{
				"sha256":       strings.Repeat("a", 64),
				"unityVersion": "2022.3.62f3",
			},
			Data: json.RawMessage(`{"pointsOfInterest":[{"id":"bait_shop","kind":"shop","position":[18,1.1,-6.5]}]}`),
		}},
	}
	normalized, err := NormalizeRequest(req)
	if err != nil {
		t.Fatal(err)
	}
	if len(normalized.Content) != 1 || !strings.Contains(string(normalized.Content[0].Data), "bait_shop") {
		t.Fatalf("content=%+v", normalized.Content)
	}
	req.Content[0].Data = json.RawMessage(`{"waterRects":"` + strings.Repeat("x", 300*1024) + `"}`)
	if _, err := NormalizeRequest(req); err != nil {
		t.Fatalf("map payload up to 1 MiB should be accepted: %v", err)
	}

	req.Content[0].Data = json.RawMessage(`{"waterRects":"` + strings.Repeat("x", 1024*1024+1024) + `"}`)
	if _, err := NormalizeRequest(req); err == nil {
		t.Fatal("expected oversized map content data rejection")
	}

	req.Content[0].Kind = "shop"
	req.Content[0].Data = json.RawMessage(`{"items":"` + strings.Repeat("x", 300*1024) + `"}`)
	if _, err := NormalizeRequest(req); err != nil {
		t.Fatalf("shop payload up to 8 MiB should be accepted: %v", err)
	}
	req.Content[0].Data = json.RawMessage(`{"items":"` + strings.Repeat("x", 8*1024*1024+1024) + `"}`)
	if _, err := NormalizeRequest(req); err == nil {
		t.Fatal("expected oversized shop content data rejection")
	}

	req.Content[0].Kind = "fish"
	req.Content[0].Data = json.RawMessage(`{"body":"` + strings.Repeat("x", 65536) + `"}`)
	if _, err := NormalizeRequest(req); err == nil {
		t.Fatal("expected oversized non-map content data rejection")
	}
}

func TestNormalizeContentRequiresDeclaredOwner(t *testing.T) {
	req := HandshakeRequest{
		APIVersion: APIVersion, ClientID: "client", ContentHash: testHash,
		Mods: []Mod{{ID: "example.mod", Version: "1.0.0"}},
		Content: []ContentDefinition{{
			ID: "example.foreign", OwnerModID: "other.mod", Kind: "map",
		}},
	}
	if _, err := NormalizeRequest(req); err == nil {
		t.Fatal("expected undeclared content owner rejection")
	}
	req.Content[0].OwnerModID = "example.mod"
	if normalized, err := NormalizeRequest(req); err != nil || normalized.Content[0].OwnerModID != "example.mod" {
		t.Fatalf("normalized=%+v err=%v", normalized, err)
	}
}

func TestPolicyValidatesPerModContract(t *testing.T) {
	clientHash := strings.Repeat("a", 64)
	contractHash := strings.Repeat("b", 64)
	policy, err := NewPolicyWithMods(testHash, nil, []ModRequirement{{
		ID: "community.example.lake", Version: "1.2.0",
		ClientContentHash: clientHash, ContractHash: contractHash,
		RequiredSides: []string{"client", "server"}, Required: true,
	}})
	if err != nil {
		t.Fatal(err)
	}
	req := HandshakeRequest{
		APIVersion: APIVersion, ClientID: "client", ContentHash: testHash,
		Mods: []Mod{{
			ID: "community.example.lake", Version: "1.2.0",
			ContentHash: clientHash, ContractHash: contractHash,
			Sides: []string{"server", "client"},
		}},
	}
	normalized, reason := policy.Validate(req)
	if reason != "" {
		t.Fatalf("reason=%q", reason)
	}
	if len(normalized.Mods) != 1 || strings.Join(normalized.Mods[0].Sides, ",") != "client,server" {
		t.Fatalf("normalized mods=%+v", normalized.Mods)
	}
	req.Mods[0].ContentHash = strings.Repeat("c", 64)
	if _, reason := policy.Validate(req); reason != "mod_content_hash_mismatch:community.example.lake" {
		t.Fatalf("reason=%q", reason)
	}
	req.Mods[0].ContentHash = clientHash
	req.Mods[0].ContractHash = strings.Repeat("d", 64)
	if _, reason := policy.Validate(req); reason != "mod_contract_hash_mismatch:community.example.lake" {
		t.Fatalf("reason=%q", reason)
	}
	req.Mods[0].ContractHash = contractHash
	req.Mods[0].Sides = []string{"client"}
	if _, reason := policy.Validate(req); reason != "mod_side_mismatch:community.example.lake:server" {
		t.Fatalf("reason=%q", reason)
	}
}
