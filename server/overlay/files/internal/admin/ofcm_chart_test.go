package admin

import (
	"encoding/json"
	"image/png"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"rf4server/internal/ofcmhost"
	"rf4server/internal/ofcmmod"
	"rf4server/internal/ofcmschema"
	"rf4server/internal/store"
	"testing"
)

func TestOFCMInstalledMapAdmin(t *testing.T) {
	db := testDB(t)
	ctx := t.Context()
	must := func(err error) {
		t.Helper()
		if err != nil {
			t.Fatal(err)
		}
	}
	load := func() []fishAreaRow {
		s := &Server{db: db}
		rec := httptest.NewRecorder()
		s.handleFishAreas(rec, httptest.NewRequest(http.MethodGet, "/api/fish/areas", nil))
		if rec.Code != 200 {
			t.Fatal(rec.Body.String())
		}
		var list []fishAreaRow
		must(json.Unmarshal(rec.Body.Bytes(), &list))
		return list
	}
	base := len(load())
	must(ofcmschema.Apply(ctx, db.SQL))
	dir := t.TempDir()
	sub := filepath.Join(dir, "shore")
	must(os.Mkdir(sub, 0755))
	const id = "test.quay"
	const loc = "level_test_quay"
	must(os.WriteFile(filepath.Join(sub, "mod.json"), []byte(`{"id":"test.quay","version":"1.0.0","apiVersion":"0.9.0","gameVersion":"4.0.25034","server":{"enabled":true,"runtime":"none","protocol":"ofcm.mod.v1","contentFiles":["content.json"],"capabilities":["content.maps"]}}`), 0644))
	install := func() { _, err := ofcmhost.InstallServerMods(ctx, db, dir, ofcmmod.ScanOptions{}); must(err) }
	publish := func(name string) {
		must(os.WriteFile(filepath.Join(sub, "content.json"), []byte(`{"content":[{"id":"test.quay.map","kind":"map","displayName":"`+name+`","mapKey":"level_test_quay","serverLocationKey":"level_test_quay","sceneName":"level_test_quay","properties":{"travelMode":"independent"},"data":{"waterRuntime":{"version":1,"grid":{"x":10,"z":12,"step":5,"width":2,"height":2,"depthCM":"AAAKABQAHgA="}},"fishRoster":[{"fishKey":"perch","weight":14}]}}]}`), 0644))
		install()
		list := load()
		if len(list) != base+1 || list[0].Loc != loc || list[0].DisplayName != name || list[0].FishCount != 1 || list[0].MapKind != "grid" {
			t.Fatalf("areas: %+v", list)
		}
		cfg, err := db.GetAdminFishConfig(ctx, loc)
		must(err)
		if len(cfg.Fish) != 1 || cfg.Fish[0].BaseWeight != 14 {
			t.Fatal(cfg)
		}
		s := &Server{db: db}
		rec := httptest.NewRecorder()
		s.handleOFCMChart(rec, httptest.NewRequest("GET", "/"+list[0].Texture, nil))
		img, err := png.Decode(rec.Body)
		must(err)
		if img.Bounds().Dx() != 3 || img.Bounds().Dy() != 3 {
			t.Fatal(img.Bounds())
		}
	}
	publish("测试湖")
	publish("新湖名")
	_, err := db.SQL.ExecContext(ctx, `INSERT INTO species_weight(fish_key,min_g,max_g,trophy_g,length_k,length_p) VALUES('n.pike',50,30000,10000,0.0355,0.3333)`)
	must(err)
	cfg, err := db.GetAdminFishConfig(ctx, loc)
	must(err)
	must(db.SaveAdminFishConfig(ctx, store.FishConfigSave{Area: loc, Setting: cfg.Setting, Fish: []store.FishConfigRow{{FishKey: "n.pike", Enabled: true, Weight: 9}}}, "test"))
	cfg, err = db.GetAdminFishConfig(ctx, loc)
	must(err)
	if len(cfg.Fish) != 2 || cfg.Fish[1].FishKey != "n.pike" || cfg.Fish[1].Weight != 9 || load()[0].FishCount != 2 {
		t.Fatal("native addition missing", cfg)
	}
	if value, ok := db.FishPaintPresetWeight(ctx, loc, "n.pike"); !ok || value != 9 {
		t.Fatalf("native addition lost preset: %v, %v", value, ok)
	}
	must(db.SaveAdminFishConfig(ctx, store.FishConfigSave{Area: loc, Setting: cfg.Setting,
		Fish: []store.FishConfigRow{{FishKey: "n.pike", Enabled: false, Weight: 9}}}, "test"))
	if _, ok := db.FishPaintPresetWeight(ctx, loc, "n.pike"); ok {
		t.Error("disabled addition has a paint preset without a base weight")
	}
	presets := db.FishPaintPresets(ctx, loc)
	if _, ok := presets["n.pike"]; ok || presets["perch"] != 14 {
		t.Errorf("unexpected paint presets: %v", presets)
	}
	must(db.ResetAdminFishConfig(ctx, loc))
	if load()[0].FishCount != 1 {
		t.Fatal("reset did not remove native addition")
	}
	must(ofcmmod.SetModDisabled(dir, id, true))
	install()
	if len(load()) != base {
		t.Fatal("disabled water visible")
	}
	must(ofcmmod.SetModDisabled(dir, id, false))
	install()
	if len(load()) != base+1 {
		t.Fatal("water not restored")
	}
	must(os.Rename(sub, filepath.Join(dir, ".removed")))
	install()
	if len(load()) != base {
		t.Fatal("removed water visible")
	}
}
