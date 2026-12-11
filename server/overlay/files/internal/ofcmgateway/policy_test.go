package ofcmgateway

import (
	"os"
	"path/filepath"
	"testing"

	"rf4server/internal/config"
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
}

func TestDefaultHandshakeBodyLimitSupportsContentManifests(t *testing.T) {
	if got := ofcmMaxBody(config.OFCM{}); got != 4<<20 {
		t.Fatalf("default OFCM body limit = %d, want %d", got, 4<<20)
	}
}
