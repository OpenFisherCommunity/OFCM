package ofcmgateway

import (
	"encoding/json"
	"fmt"
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"

	"rf4server/internal/store"
)

func TestAdminPlacementLifecycle(t *testing.T) {
	h := newAdminInstallTestHandler(t, t.TempDir())
	for _, q := range []string{
		`INSERT INTO loc_alias(alias,loc) VALUES ('level_901_demo','coast'),('level_902_demo','lake')`,
		`INSERT INTO species_weight(fish_key,min_g,max_g) VALUES ('sample_a',23,565),('sample_b',34,567)`,
		`INSERT INTO map_fish_roster(loc,fish_key) VALUES ('level_901_demo','sample_a'),('level_902_demo','sample_b')`,
	} {
		if _, err := h.db.db.SQL.Exec(q); err != nil {
			t.Fatal(err)
		}
	}
	srv := httptest.NewTLSServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if !h.HandleHTTP(w, r) {
			http.NotFound(w, r)
		}
	}))
	defer srv.Close()
	call := func(method, origin, body string, status int) store.PlacementCatalog {
		t.Helper()
		req, err := http.NewRequest(method, srv.URL+"/ofcm/v1/admin/placements", strings.NewReader(body))
		if err != nil {
			t.Fatal(err)
		}
		req.Header.Set("Origin", origin)
		req.Header.Set("Content-Type", "application/json")
		res, err := srv.Client().Do(req)
		if err != nil {
			t.Fatal(err)
		}
		defer res.Body.Close()
		if res.StatusCode != status {
			t.Fatalf("%s: %s", method, res.Status)
		}
		var catalog store.PlacementCatalog
		if err := json.NewDecoder(res.Body).Decode(&catalog); err != nil {
			t.Fatal(err)
		}
		return catalog
	}
	catalog := func() store.PlacementCatalog { return call("GET", srv.URL, "", 200) }
	first := catalog()
	if len(first.Sources) != 2 || len(first.Targets) != 2 || len(first.Links) != 0 {
		t.Fatal(first)
	}
	a, b := first.Sources[0], first.Targets[1]
	payload, err := json.Marshal(store.Placement{Provider: a.Owner, SourceID: a.ID, SourceHash: a.Hash, Kind: a.Kind, Owner: b.Owner, MapID: b.MapID, MapHash: b.Hash, Target: b.ID, Amount: 5, Enabled: true})
	if err != nil {
		t.Fatal(err)
	}
	call("POST", "https://example.invalid", string(payload), 403)
	call("POST", srv.URL, string(payload)+"{}", 400)
	call("POST", srv.URL, string(payload), 200)
	call("POST", srv.URL, string(payload), 409)
	links := catalog().Links
	if len(links) != 1 || links[0].Amount != 5 || !links[0].Enabled {
		t.Fatal(links)
	}
	id := links[0].ID
	call("POST", srv.URL, fmt.Sprintf(`{"id":%d,"amount":101,"enabled":true}`, id), 409)
	call("POST", srv.URL, fmt.Sprintf(`{"id":%d,"amount":22,"enabled":true}`, id), 200)
	call("POST", srv.URL, fmt.Sprintf(`{"id":%d,"enabled":false}`, id), 200)
	if actual := catalog().Links[0]; actual.Enabled || actual.Amount != 22 {
		t.Fatal(actual)
	}
	call("POST", srv.URL, fmt.Sprintf(`{"id":%d,"enabled":true}`, id), 200)
	if actual := catalog().Links[0]; !actual.Enabled || actual.Amount != 22 {
		t.Fatal(actual)
	}
	call("DELETE", srv.URL, fmt.Sprintf(`{"id":%d}`, id), 200)
	if len(catalog().Links) != 0 {
		t.Fatal("rule still present after removal")
	}
}
