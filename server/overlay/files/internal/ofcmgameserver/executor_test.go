package ofcmgameserver

import (
	"context"
	"path/filepath"
	"testing"
	"time"

	"rf4server/internal/gameserver"
	"rf4server/internal/ofcmschema"
	"rf4server/internal/store"
)

func TestPlayerScopedActionsRequireBinding(t *testing.T) {
	db, err := store.Open(filepath.Join(t.TempDir(), "ofcm-player-scope.db"))
	if err != nil {
		t.Fatal(err)
	}
	defer db.Close()
	if err := db.Migrate(); err != nil {
		t.Fatal(err)
	}
	ctx := context.Background()
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	now := float64(time.Now().Unix())
	_, err = db.SQL.ExecContext(ctx, `
		INSERT INTO ofcm_mod_install(mod_id,version,protocol,manifest_json,enabled,installed_at,updated_at)
		VALUES(?,?,?,?,1,?,?)`,
		"community.example", "1.0.0", "ofcm.mod.v1", `{"scope":"player"}`, now, now)
	if err != nil {
		t.Fatal(err)
	}
	_, err = db.SQL.ExecContext(ctx, `
		INSERT INTO gw_ofcm_binding(userid,api_version,client_id,content_hash,mods_json,capabilities_json,accepted,updated_at,expires_at)
		VALUES(?,?,?,?,?,?,1,?,?)`,
		1000001, "ofcm.v1", "test", "hash",
		`[{"id":"community.example","version":"1.0.0"}]`, `[]`, now, now+3600)
	if err != nil {
		t.Fatal(err)
	}
	executor := &Executor{server: &gameserver.Server{DB: db}}
	if err := executor.requirePlayerBound(ctx, "community.example", 1000001); err != nil {
		t.Fatalf("bound player rejected: %v", err)
	}
	if err := executor.requirePlayerBound(ctx, "community.example", 1000002); err == nil {
		t.Fatal("unbound player was accepted")
	}
}
