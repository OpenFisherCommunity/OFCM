package ofcmgateway

import (
	"context"
	"encoding/json"
	"net/http/httptest"
	"os"
	"path/filepath"
	"rf4server/internal/config"
	"rf4server/internal/logging"
	"rf4server/internal/ofcmcontent"
	"rf4server/internal/ofcmmod"
	"rf4server/internal/ofcmschema"
	"rf4server/internal/store"
	"strings"
	"testing"
	"time"
)

func TestObjectsUseServerCatalogAndPlayerScopedState(t *testing.T) {
	ctx := context.Background()
	check := func(e error) {
		t.Helper()
		if e != nil {
			t.Fatal(e)
		}
	}
	root := t.TempDir()
	dir := filepath.Join(root, "journal")
	check(os.Mkdir(dir, 0755))
	write := func(name, s string) { t.Helper(); check(os.WriteFile(filepath.Join(dir, name), []byte(s), 0600)) }
	write("mod.json", `{"id":"journal","version":"1.0.0","server":{"runtime":"none","enabled":true,"contentFiles":["items.json"],"capabilities":["content.objects"]}}`)
	write("items.json", `{"content":[
        {"id":"journal.first","kind":"foundation.object","properties":{"behavior":"catch.journal.v1","access":"pack"}},
        {"id":"journal.second","kind":"foundation.object","properties":{"behavior":"catch.journal.v1","access":"pack"}},
        {"id":"journal.total","kind":"foundation.object","properties":{"behavior":"catch.summary.v1","access":"pack"}},
        {"id":"journal.third","kind":"foundation.object","properties":{"behavior":"unknown","access":"pack"}}]}`)
	db, e := store.Open(filepath.Join(t.TempDir(), "objects.db"))
	check(e)
	defer db.Close()
	check(db.Migrate())
	check(ofcmschema.Apply(ctx, db.SQL))
	_, e = db.SQL.Exec(`INSERT INTO catch_log(uid,ts,source,fish_key,name_zh,weight_g,length_m) VALUES
        (7,1,'keep','test','A',1715,.44),(7,2,'keep','test','B',200,.21),
        (7,3,'release','test','C',3000,.51),(8,4,'keep','test','D',5555,.80)`)
	check(e)
	p := NewPersistence(db)
	call := func(uid int64, version, payload string) ofcmcontent.RPCResponse {
		t.Helper()
		check(p.SaveOfcmBinding(ctx, ofcmcontent.Binding{UserID: uid, APIVersion: ofcmcontent.APIVersion, ClientID: "test", ContentHash: "test", Accepted: true,
			Mods: []ofcmcontent.Mod{{ID: "journal", Version: version}}, Capabilities: []string{"content.objects"}}, time.Hour))
		h, e := New(config.OFCM{Enabled: true, ModsDirectory: root, MaxRequestBytes: 4096, RPCRequestsPerMinute: 20, RPCTimeoutSeconds: 3}, p, fakeTokenStore{userID: uid}, logging.Discard())
		check(e)
		body := `{"apiVersion":"ofcm.v1","requestId":"1","modId":"journal","method":"ofcm.object.act","payload":` + payload + `}`
		r := httptest.NewRequest("POST", "https://localhost/ofcm/v1/rpc", strings.NewReader(body))
		r.Header.Set("Authorization", "Bearer test")
		w := httptest.NewRecorder()
		if !h.HandleHTTP(w, r) {
			t.Fatal("missing route")
		}
		var response ofcmcontent.RPCResponse
		check(json.Unmarshal(w.Body.Bytes(), &response))
		return response
	}

	const mark = `{"objectId":"journal.first","action":"mark"}`
	expect := func(uid int64, payload, want string) {
		t.Helper()
		r := call(uid, "1.0.0", payload)
		if !r.OK || !strings.Contains(string(r.Result), want) {
			t.Fatalf("%s: %+v %s", payload, r, string(r.Result))
		}
	}
	expect(7, `{"objectId":"journal.first","action":"best"}`, `"weightG":1715`)
	expect(7, mark, `"weightG":200`)
	expect(7, mark, `"weightG":200`)
	expect(7, `{"objectId":"journal.first","action":"inspect"}`, `"weightG":200`)
	expect(7, `{"objectId":"journal.second","action":"inspect"}`, `"entry":null`)
	expect(8, `{"objectId":"journal.first","action":"inspect"}`, `"entry":null`)
	const total = `{"objectId":"journal.total","action":"inspect"}`
	expect(7, total, `"count":2,"speciesCount":1,"weightG":1915`)
	expect(8, total, `"count":1,"speciesCount":1,"weightG":5555`)
	expect(9, total, `"count":0,"speciesCount":0,"weightG":0`)
	for _, bad := range []string{
		`{"objectId":"journal.total","action":"mark"}`,
		`{"objectId":"journal.first","action":"mark","weightG":123}`,
		`{"objectId":"journal.third","action":"mark"}`, `{"objectId":"journal.first","action":"grant"}`,
		`{"objectId":"other.first","action":"mark"}`, `{"objectId":"journal.ghost","action":"mark"}`} {
		if call(7, "1.0.0", bad).OK {
			t.Fatal(bad)
		}
	}
	if call(7, "1.0.1", mark).OK {
		t.Fatal("version drift")
	}
	check(os.WriteFile(filepath.Join(root, ofcmmod.ControlFileName), []byte("journal\n"), 0600))
	if call(7, "1.0.0", mark).OK {
		t.Fatal("disabled pack")
	}
	var changes int
	check(db.SQL.QueryRow("select coalesce(sum(revision),0) from ofcm_player_mod_state").Scan(&changes))
	if changes != 1 {
		t.Fatal("duplicate writes", changes)
	}
}
