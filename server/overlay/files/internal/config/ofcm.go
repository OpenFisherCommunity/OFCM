package config

import "fmt"

// OFCM 是独立于 RF4 客户端协议的 HTTPS 内容协商策略。
// Enabled 只控制端点是否开放；Required 才控制 realtime 是否拒绝未协商会话。
type OFCM struct {
	Enabled              bool     `yaml:"enabled"`
	Required             bool     `yaml:"required"`
	ModsDirectory        string   `yaml:"mods_directory"`
	RequiredContentHash  string   `yaml:"required_content_hash"`
	RequiredCapabilities []string `yaml:"required_capabilities"`
	RequiredAPIVersion   string   `yaml:"required_api_version"`  // Mod 包 apiVersion 准入；留空不校验
	RequiredGameVersion  string   `yaml:"required_game_version"` // Mod 包 gameVersion 准入；留空不校验
	HandshakeTTLHours    int      `yaml:"handshake_ttl_hours"`
	HandshakeGraceSec    int      `yaml:"handshake_grace_sec"`
	MaxRequestBytes      int      `yaml:"max_request_bytes"`
	RPCRequestsPerMinute int      `yaml:"rpc_requests_per_minute"`
	RPCTimeoutSeconds    int      `yaml:"rpc_timeout_seconds"`
}

func defaultOFCM() OFCM {
	return OFCM{
		HandshakeTTLHours:    24,
		HandshakeGraceSec:    10,
		MaxRequestBytes:      4 << 20,
		RPCRequestsPerMinute: 120,
		RPCTimeoutSeconds:    5,
	}
}

func (o OFCM) validate() error {
	if o.Required && !o.Enabled {
		return fmt.Errorf("gateway.ofcm.required 需要同时启用 gateway.ofcm.enabled")
	}
	if o.HandshakeTTLHours < 0 {
		return fmt.Errorf("gateway.ofcm.handshake_ttl_hours 不能为负数")
	}
	if o.HandshakeGraceSec < 0 || o.HandshakeGraceSec > 30 {
		return fmt.Errorf("gateway.ofcm.handshake_grace_sec 必须在 0..30")
	}
	if o.MaxRequestBytes < 0 {
		return fmt.Errorf("gateway.ofcm.max_request_bytes 不能为负数")
	}
	if o.RPCRequestsPerMinute <= 0 || o.RPCRequestsPerMinute > 10000 {
		return fmt.Errorf("gateway.ofcm.rpc_requests_per_minute 必须在 1..10000")
	}
	if o.RPCTimeoutSeconds <= 0 || o.RPCTimeoutSeconds > 60 {
		return fmt.Errorf("gateway.ofcm.rpc_timeout_seconds 必须在 1..60")
	}
	return nil
}
