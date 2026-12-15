package store

import (
	"context"
	"testing"
	"time"

	"rf4server/internal/ofcmschema"
)

// Login writes the player database from the game server while the gateway
// installs definitions through an independent SQLite connection.
func TestOfcmHandshakeWaitsForConcurrentWriter(t *testing.T) {
	db := openIntegrityTestDB(t)
	ctx, cancel := context.WithTimeout(context.Background(), 5*time.Second)
	defer cancel()
	if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
		t.Fatal(err)
	}
	other, err := Open(db.Path)
	if err != nil {
		t.Fatal(err)
	}
	defer other.Close()
	writer, err := other.SQL.BeginTx(ctx, nil)
	if err != nil {
		t.Fatal(err)
	}
	defer writer.Rollback()
	if _, err := writer.ExecContext(ctx, `INSERT INTO ofcm_content_definition
		(content_hash,content_id,mod_id,kind,updated_at) VALUES('other','first','example','asset',1)`); err != nil {
		t.Fatal(err)
	}
	done := make(chan error, 1)
	go func() {
		done <- db.SaveOfcmContentDefinitions(ctx, "new", []OfcmContentDefinition{
			{ContentID: "example.lake", ModID: "example", Kind: "map", DataJSON: `{"fishRoster":[{"fishKey":"perch","weight":1}]}`, PropertiesJSON: `{"mapKey":"lake"}`},
		})
	}()
	select {
	case err := <-done:
		t.Fatalf("save finished before the competing writer released the lock: %v", err)
	case <-time.After(100 * time.Millisecond):
	}
	if err := writer.Commit(); err != nil {
		t.Fatal(err)
	}
	if err := <-done; err != nil {
		t.Fatal(err)
	}
	if err := db.SaveOfcmContentDefinitions(ctx, "new", []OfcmContentDefinition{
		{ContentID: "example.replacement", ModID: "example", Kind: "asset"},
	}); err != nil {
		t.Fatal(err)
	}
	assertCount(t, db, "SELECT count(*) FROM ofcm_content_definition WHERE content_hash='new'", 1)
	assertCount(t, db, "SELECT count(*) FROM ofcm_content_definition WHERE content_id='example.lake'", 1)
	assertCount(t, db, "SELECT count(*) FROM ofcm_map_fish_roster WHERE content_hash='new' AND fish_key='perch'", 1)
}
