package tunnel

// SessionMetadata is the upstream-safe session extension payload. Core tunnel
// and gameserver code intentionally do not know which overlay produced it.
type SessionMetadata struct {
	LoginEpoch   int64    `json:"loginEpoch,omitempty"`
	APIVersion   string   `json:"apiVersion,omitempty"`
	ClientID     string   `json:"clientId,omitempty"`
	ContentHash  string   `json:"contentHash,omitempty"`
	ModIDs       []string `json:"modIds,omitempty"`
	Capabilities []string `json:"capabilities,omitempty"`
}
