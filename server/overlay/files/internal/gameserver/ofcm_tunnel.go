package gameserver

import (
	"context"
	"encoding/json"
	"time"

	"rf4server/internal/tunnel"
)

func (s *Server) handleTunnelRPC(c *tunnel.Conn, attempt uint64, payload []byte) {
	var request tunnel.RPCRequest
	response := tunnel.RPCResponse{}
	if err := json.Unmarshal(payload, &request); err != nil {
		response.ID, response.Error = "", "invalid_rpc_request"
	} else {
		response.ID = request.ID
		s.ofcmMu.RLock()
		executor := s.rpcExecutor
		s.ofcmMu.RUnlock()
		if executor == nil {
			response.Error = "rpc_executor_unavailable"
		} else {
			ctx, cancel := context.WithTimeout(context.Background(), 15*time.Second)
			result, err := executor.ExecuteServerRPC(ctx, request)
			cancel()
			if err != nil {
				response.Error = err.Error()
			} else {
				response.OK = true
				response.Result = result
				if len(response.Result) == 0 {
					response.Result = json.RawMessage("{}")
				}
			}
		}
	}
	encoded, err := json.Marshal(response)
	if err != nil {
		return
	}
	_ = c.WriteRecord(tunnel.TypeRPCResponse, attempt, encoded)
}

func sessionMetadataHash(metadata *tunnel.SessionMetadata) string {
	if metadata == nil {
		return ""
	}
	return metadata.ContentHash
}
