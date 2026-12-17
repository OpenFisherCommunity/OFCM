package tunnel

import "encoding/json"

// RPCRequest and RPCResponse are overlay-neutral internal tunnel messages.
type RPCRequest struct {
	ID      string          `json:"id"`
	UserID  int64           `json:"userId"`
	ModID   string          `json:"modId"`
	Method  string          `json:"method"`
	Payload json.RawMessage `json:"payload,omitempty"`
}

type RPCResponse struct {
	ID     string          `json:"id"`
	OK     bool            `json:"ok"`
	Result json.RawMessage `json:"result,omitempty"`
	Error  string          `json:"error,omitempty"`
}

// ServerEvent carries an overlay-neutral push event from gameserver to gateway.
type ServerEvent struct {
	EventID    string          `json:"eventId,omitempty"`
	UserID     int64           `json:"userId"`
	ModID      string          `json:"modId,omitempty"`
	Event      string          `json:"event"`
	Payload    json.RawMessage `json:"payload,omitempty"`
	ServerTime int64           `json:"serverTime,omitempty"`
}
