package gateway

import (
	"context"

	"rf4server/internal/tunnel"
)

// AdmissionHook decides whether a realtime session may open. It returns
// overlay metadata that is carried to gameserver through the tunnel OPEN record.
type AdmissionHook interface {
	Admit(context.Context, int64, bool) (metadata *tunnel.SessionMetadata, reason string, ok bool)
}
