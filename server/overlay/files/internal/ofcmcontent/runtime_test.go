package ofcmcontent

import (
	"encoding/json"
	"strings"
	"testing"
)

func TestRuntimePolicyChecksSharedFeaturesAndRebinding(t *testing.T) {
	r := RuntimeRequirements{Client: []string{"map.primary@1"}, Server: []string{"map.primary@1", "water.habitat@1"}}
	p, err := NewPolicyWithMods("", nil, []ModRequirement{{ID: "islands.bay", Version: "1.0", RequiresRuntime: &r}})
	if err != nil {
		t.Fatal(err)
	}
	q := HandshakeRequest{APIVersion: APIVersion, ClientID: "client", ContentHash: testHash}
	check := func(reason string) {
		t.Helper()
		if _, got := p.Validate(q); got != reason {
			t.Fatalf("reason=%q, want %q", got, reason)
		}
	}
	q.Mods = []Mod{{ID: "islands.bay", Version: "1.0"}}
	check("mod_runtime_mismatch:islands.bay")
	q.Mods[0].RequiresRuntime = &RuntimeRequirements{Client: r.Client, Server: []string{"water.habitat@1", "map.primary@1", "map.primary@1"}}
	got, reason := p.Validate(q)
	if reason != "" {
		t.Fatal(reason)
	}
	data, _ := json.Marshal(got.Mods)
	var restored []Mod
	if err := json.Unmarshal(data, &restored); err != nil {
		t.Fatal(err)
	}
	if p.ValidateMods(restored) != "" {
		t.Fatal("stored features failed validation")
	}
	q.Mods[0].RequiresRuntime.Server = []string{"map.primary@1"}
	check("mod_runtime_mismatch:islands.bay")
	q.Mods[0].ID = "other.map"
	check("missing_server_mod:other.map")
	q.Mods[0].RequiresRuntime = &RuntimeRequirements{Client: []string{"content.registry@1"}}
	check("") // client-only helper
	q.Mods[0].RequiresRuntime.Server = []string{"unknown@1"}
	if _, err := NormalizeRequest(q); err == nil || !strings.Contains(err.Error(), "unknown@1") {
		t.Fatal(err)
	}
}
