package gameserver

import "rf4server/internal/tunnel"

func sessionMetadataHash(metadata *tunnel.SessionMetadata) string {
	if metadata == nil {
		return ""
	}
	return metadata.ContentHash
}
