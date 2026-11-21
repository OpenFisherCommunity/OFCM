package gateway

import (
	"context"
	"net/http"

	"rf4server/internal/tunnel"
)

// HTTPExtension handles optional HTTP endpoints owned by an overlay.
type HTTPExtension interface {
	HandleHTTP(http.ResponseWriter, *http.Request) bool
}

// AdmissionHook decides whether a realtime session may open. It returns
// overlay metadata that is carried to gameserver through the tunnel OPEN record.
type AdmissionHook interface {
	Admit(context.Context, int64, bool) (metadata *tunnel.SessionMetadata, reason string, ok bool)
}
