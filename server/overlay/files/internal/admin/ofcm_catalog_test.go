package admin

import (
	"encoding/json"
	"net/http"
	"net/http/httptest"
	"net/url"
	"slices"
	"strconv"
	"testing"

	"rf4server/internal/ofcmschema"
)

func TestOFCMCatalogSearch(t *testing.T) {
	db := testDB(t)
	s := &Server{db: db}
	exec := func(query string, args ...any) {
		t.Helper()
		if _, err := db.SQL.Exec(query, args...); err != nil {
			t.Fatal(err)
		}
	}
	search := func(q, group string) []string {
		t.Helper()
		params := url.Values{"q": {q}, "group": {group}, "lang": {"zh"}}
		r := httptest.NewRequest(http.MethodGet, "/api/catalog/items?"+params.Encode(), nil)
		w := httptest.NewRecorder()
		s.handleCatalogItems(w, r)
		if w.Code != http.StatusOK {
			t.Fatalf("q=%q status=%d: %s", q, w.Code, w.Body.String())
		}
		var rows []catalogItem
		if err := json.Unmarshal(w.Body.Bytes(), &rows); err != nil {
			t.Fatal(err)
		}
		var names []string
		for _, row := range rows {
			names = append(names, row.Name)
		}
		slices.Sort(names)
		return names
	}

	// Use stock names as the oracle on both the legacy and literal-LIKE hosts.
	labels := []string{"probeXbait", "probe_bait", "probe%bait", `probe\bait`}
	for i, label := range labels {
		id := "stock" + strconv.Itoa(i)
		exec("INSERT INTO item_def(numeric_id,item_id,category,kind,brand,attrs_json) VALUES(?,?,27,'bait','','{}')", 900+i, id)
		exec("INSERT INTO item_catalog(item_id,name_zh) VALUES(?,?)", id, label)
	}
	if got := search("probe", "bait"); len(got) != len(labels) {
		t.Fatalf("before OFCM migration: %v", got)
	}
	if err := ofcmschema.Apply(t.Context(), db.SQL); err != nil {
		t.Fatal(err)
	}
	exec(`INSERT INTO ofcm_content_pack(content_hash,api_version,created_at,updated_at) VALUES('pack','ofcm.v1',0,0)`)
	for i, label := range labels {
		exec(`INSERT INTO ofcm_item_definition(content_hash,item_id,numeric_hint,display_name,category,created_at,updated_at)
			VALUES('pack',?,?,?,26,0,0)`, "mod"+strconv.Itoa(i), 1000+i, label)
	}
	for _, q := range []string{"", "probe", "probeX", "probe_", "probe%", `probe\`, "missing"} {
		stock, mod := search(q, "bait"), search(q, "food")
		if !slices.Equal(stock, mod) {
			t.Errorf("q=%q stock=%v mod=%v", q, stock, mod)
		}
	}
	if got := search("probeX", "food"); !slices.Equal(got, []string{labels[0]}) {
		t.Errorf("display name with group filter: %v", got)
	}
	if got := search("mod0", "food"); !slices.Equal(got, []string{labels[0]}) {
		t.Errorf("Mod ID lookup: %v", got)
	}
	// A catalog name wins for display, but the Mod name must still match.
	exec("INSERT INTO item_catalog(item_id,name_zh) VALUES('mod0','本地名称')")
	if got := search("probeX", "food"); !slices.Equal(got, []string{"本地名称"}) {
		t.Errorf("display name with localized catalog entry: %v", got)
	}
}
