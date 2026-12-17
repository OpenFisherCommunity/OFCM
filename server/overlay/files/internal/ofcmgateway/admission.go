package ofcmgateway

import (
	"context"
	"fmt"
	"time"

	"rf4server/internal/config"
	"rf4server/internal/ofcmcontent"
	"rf4server/internal/tunnel"
)

type Admission struct {
	cfg    config.OFCM
	db     *Persistence
	policy ofcmcontent.Policy
}

func NewAdmission(cfg config.OFCM, db *Persistence) (*Admission, error) {
	policy, err := ofcmPolicy(cfg)
	if err != nil {
		return nil, err
	}
	return &Admission{cfg: cfg, db: db, policy: policy}, nil
}

func (a *Admission) Admit(ctx context.Context, userID int64, reconnect bool) (*tunnel.SessionMetadata, string, bool) {
	if a == nil || !a.cfg.Enabled {
		return nil, "", true
	}
	grace := time.Duration(a.cfg.HandshakeGraceSec) * time.Second
	deadline := time.Now().Add(grace)
	for {
		binding, found, err := a.db.LookupOfcmBinding(ctx, userID)
		if err != nil {
			return nil, "ofcm_binding_lookup_failed", false
		}
		reason := "ofcm_handshake_required"
		if found {
			reason = a.policy.ValidateBinding(binding)
			if reason == "" {
				summary := binding.Summary()
				return &tunnel.SessionMetadata{
					APIVersion: summary.APIVersion, ClientID: summary.ClientID,
					ContentHash: summary.ContentHash, ModIDs: summary.ModIDs,
					Capabilities: summary.Capabilities,
				}, "", true
			}
		}
		if !a.cfg.Required {
			return &tunnel.SessionMetadata{}, "", true
		}
		if !time.Now().Before(deadline) {
			return nil, reason, false
		}
		select {
		case <-ctx.Done():
			return nil, fmt.Sprintf("ofcm_wait_cancelled:%v", ctx.Err()), false
		case <-time.After(100 * time.Millisecond):
		}
	}
}
