package config

import (
	"strings"
	"testing"
)

func TestOfcmEnvOverrides(t *testing.T) {
	t.Setenv("RF4_GATEWAY_OFCM_ENABLED", "true")
	t.Setenv("RF4_GATEWAY_OFCM_REQUIRED", "true")
	t.Setenv("RF4_GATEWAY_OFCM_MODS_DIR", "server_mods")
	t.Setenv("RF4_GATEWAY_OFCM_CONTENT_HASH", strings.Repeat("a", 64))
	t.Setenv("RF4_GATEWAY_OFCM_CAPABILITIES", "content.items, chat.commands")
	t.Setenv("RF4_GATEWAY_OFCM_API_VERSION", "0.8.0")
	t.Setenv("RF4_GATEWAY_OFCM_GAME_VERSION", "4.0.25034")
	t.Setenv("RF4_GATEWAY_OFCM_HANDSHAKE_TTL_HOURS", "12")
	t.Setenv("RF4_GATEWAY_OFCM_HANDSHAKE_GRACE_SEC", "7")
	t.Setenv("RF4_GATEWAY_OFCM_MAX_REQUEST_BYTES", "32768")
	t.Setenv("RF4_GATEWAY_OFCM_RPC_RATE_LIMIT", "77")
	t.Setenv("RF4_GATEWAY_OFCM_RPC_TIMEOUT_SEC", "3")
	cfg, err := Load("")
	if err != nil {
		t.Fatal(err)
	}
	ofcm := cfg.Gateway.OFCM
	if !ofcm.Enabled || !ofcm.Required || ofcm.RequiredContentHash != strings.Repeat("a", 64) {
		t.Fatalf("ofcm enabled/hash=%+v", ofcm)
	}
	if len(ofcm.RequiredCapabilities) != 2 || ofcm.RequiredCapabilities[1] != "chat.commands" {
		t.Fatalf("ofcm capabilities=%v", ofcm.RequiredCapabilities)
	}
	if ofcm.RequiredAPIVersion != "0.8.0" || ofcm.RequiredGameVersion != "4.0.25034" {
		t.Fatalf("ofcm version admission=%+v", ofcm)
	}
	if ofcm.HandshakeTTLHours != 12 || ofcm.HandshakeGraceSec != 7 || ofcm.MaxRequestBytes != 32768 {
		t.Fatalf("ofcm numeric config=%+v", ofcm)
	}
}
