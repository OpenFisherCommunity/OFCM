package ofcmgateway

import (
	"fmt"
	"os"
	"path/filepath"
	"testing"

	"rf4server/internal/config"
	"rf4server/internal/ofcmcontent"
	"rf4server/internal/ofcmmod"
)

func TestPolicyBuildsModRequirements(t *testing.T) {
	root := t.TempDir()
	mod := filepath.Join(root, "community.example.dual")
	for _, dir := range []string{"client", "server", "shared"} {
		if err := os.MkdirAll(filepath.Join(mod, dir), 0o755); err != nil {
			t.Fatal(err)
		}
	}
	write := func(relative, body string) {
		t.Helper()
		if err := os.WriteFile(filepath.Join(mod, filepath.FromSlash(relative)), []byte(body), 0o600); err != nil {
			t.Fatal(err)
		}
	}
	write("mod.json", `{
	  "id":"community.example.dual",
	  "version":"1.0.0",
	  "entryAssembly":"client/mod.dll",
	  "contentFiles":["shared/items.json"],
	  "server":{"contentFiles":["server/content.json"]},
	  "shared":{"contractFile":"shared/contract.json","files":["shared/items.json"]}
	}`)
	write("client/mod.dll", "client")
	write("shared/items.json", `{"content":[]}`)
	write("shared/contract.json", `{"schema":1}`)
	write("server/content.json", `{"content":[]}`)

	policy, err := ofcmPolicy(config.OFCM{ModsDirectory: root})
	if err != nil {
		t.Fatal(err)
	}
	if len(policy.RequiredMods) != 1 || policy.RequiredMods[0].ID != "community.example.dual" ||
		policy.RequiredMods[0].ContractHash == "" {
		t.Fatalf("policy=%+v", policy)
	}
	if err := ofcmmod.SetModDisabled(root, "community.example.dual", true); err != nil {
		t.Fatal(err)
	}
	policy, err = ofcmPolicy(config.OFCM{ModsDirectory: root})
	if err != nil || len(policy.RequiredMods) != 0 {
		t.Fatalf("disabled mod required: %+v %v", policy, err)
	}
}

func TestPolicyDeclarativeClientContent(t *testing.T) {
	for _, tc := range []struct {
		name, client     string
		required, listed bool
	}{
		{"nested", `"client":{"enabled":true,"runtime":"declarative","contentFiles":["data.json"]},`, true, true},
		{"optional", `"client":{"contentFiles":["data.json"]},`, false, true},
		{"disabled", `"client":{"enabled":false,"contentFiles":["data.json"]},`, true, false},
		{"empty", `"client":{"runtime":"none"},`, true, false},
		{"server only", "", true, false},
		{"legacy", `"contentFiles":["data.json"],`, true, true},
		{"both", `"contentFiles":["data.json"],"client":{"contentFiles":["data.json"]},`, true, true},
	} {
		t.Run(tc.name, func(t *testing.T) {
			root := t.TempDir()
			manifest := fmt.Sprintf(`{"id":"example.dual","version":"1.0",%s"server":{"required":%t,"contentFiles":["data.json"]}}`, tc.client, tc.required)
			for name, body := range map[string]string{"mod.json": manifest, "data.json": `{"content":[]}`} {
				if err := os.WriteFile(filepath.Join(root, name), []byte(body), 0o600); err != nil {
					t.Fatal(err)
				}
			}
			p, err := ofcmPolicy(config.OFCM{ModsDirectory: root})
			if err != nil {
				t.Fatal(err)
			}
			if !tc.listed {
				if len(p.RequiredMods) != 0 {
					t.Fatalf("unexpected client requirement: %+v", p.RequiredMods)
				}
				return
			}
			if len(p.RequiredMods) != 1 || p.RequiredMods[0].Required != tc.required {
				t.Fatalf("requirements: %+v", p.RequiredMods)
			}
			missing := ""
			if tc.required {
				missing = "missing_client_mod:example.dual"
			}
			if got := p.ValidateMods(nil); got != missing {
				t.Fatalf("absent: %q, want %q", got, missing)
			}
			mods := []ofcmcontent.Mod{{ID: "example.dual", Version: "1.0", Sides: []string{"client"}}}
			if got := p.ValidateMods(mods); got != "" {
				t.Fatalf("matching client: %s", got)
			}
			mods[0].Version = "0.9"
			if got := p.ValidateMods(mods); got != "mod_version_mismatch:example.dual" {
				t.Fatalf("old client: %q", got)
			}
		})
	}
}

func TestDefaultHandshakeBodyLimitSupportsContentManifests(t *testing.T) {
	if got := ofcmMaxBody(config.OFCM{}); got != 4<<20 {
		t.Fatalf("default OFCM body limit = %d, want %d", got, 4<<20)
	}
}
