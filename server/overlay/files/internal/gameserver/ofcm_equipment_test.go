package gameserver

import (
	"context"
	"encoding/json"
	"math"
	"strings"
	"testing"

	"rf4server/internal/config"
	"rf4server/internal/logging"
	"rf4server/internal/ofcmschema"
	"rf4server/internal/store"
)

func TestOfcmReelPredicates(t *testing.T) {
	for _, tc := range []struct {
		rod, reel string
		want      bool
	}{
		{`{"fopbhlmkcpe":3}`, `{"fopbhlmkcpe":1,"gkfbafmbpam":1}`, false},
		{`{"fopbhlmkcpe":2,"ndpfblpkagj":3}`, `{"fopbhlmkcpe":4,"gkfbafmbpam":1}`, false},
		{`{"fopbhlmkcpe":2,"ndpfblpkagj":4}`, `{"fopbhlmkcpe":4,"gkfbafmbpam":1}`, true},
		{`{"fopbhlmkcpe":15,"omilihjoenk":[4,5]}`, `{"fopbhlmkcpe":3,"gkfbafmbpam":0}`, false},
		{`{"fopbhlmkcpe":15,"omilihjoenk":[4,5]}`, `{"fopbhlmkcpe":3,"gkfbafmbpam":5}`, true},
		{`{"fopbhlmkcpe":7,"omilihjoenk":[]}`, `{"fopbhlmkcpe":5,"gkfbafmbpam":0}`, true},
		{`{"fopbhlmkcpe":7}`, `{"fopbhlmkcpe":5}`, false},
	} {
		if got := ofcmReelFits(&store.ItemDef{Category: 3, AttrsJSON: tc.rod}, &store.ItemDef{Category: 6, AttrsJSON: tc.reel}); got != tc.want {
			t.Errorf("rod=%s reel=%s: got %t", tc.rod, tc.reel, got)
		}
	}
}

// Exercise stock and extension instances with distinct IDs through the same
// factory, rod setup, wire serializer and durability calculations.
func TestOfcmEquipmentUsesTemplateMechanics(t *testing.T) {
	const uid int64 = 1000001
	db := openStaticTestDB(t)
	ctx := store.WithItemOwner(context.Background(), uid)
	must := func(err error) {
		t.Helper()
		if err != nil {
			t.Fatal(err)
		}
	}
	must(ofcmschema.Apply(ctx, db.SQL))
	s := NewServer(config.Game{}, logging.Discard(), nil)
	s.SetDB(db)
	s.EnableOfcmEquipmentRules()
	reels := []string{"spin_5820", "bclp_5004", "bcr_5007", "conv_5142", "fly_5426", "elcon_5999"}
	models := append([]string{"boatr_10213_012", "mono_15065", "br_leader_40123", "lc_40200", "snap_n_swivel_40057", "snap_n_swivel_40048"}, reels...)
	models = append(models, "rengine_1")
	defs := []store.OfcmItemDef{}
	binds := []store.OfcmItemBinding{}
	for i, k := range models {
		original, err := db.GetItemDefByItemID(ctx, k)
		must(err)
		if k == "elcon_5999" {
			original.AttrsJSON = strings.ReplaceAll(original.AttrsJSON, `"rengine_1"`, `"test.gear.rengine_1"`)
		}
		id := "test.gear." + k
		hint := int64(52001 + i)
		defs = append(defs, store.OfcmItemDef{ItemID: id, NumericID: hint, Category: original.Category, Kind: "item", DisplayName: id, Brand: original.Brand, ConfigJSON: `{"templateSystemId":"` + k + `"}`, AttrsJSON: original.AttrsJSON, AssetIDsJSON: "[]"})
		binds = append(binds, store.OfcmItemBinding{SystemID: id, NumericID: hint})
	}
	activate := func(hash string) {
		must(db.SaveOfcmContentPack(ctx, store.OfcmContentPack{ContentHash: hash, APIVersion: "ofcm.v1", ClientID: "test", ModsJSON: "[]", CapabilitiesJSON: "[]", ManifestJSON: "{}"}, defs))
		activateGameserverOfcmBinding(t, db, uid, hash)
		must(db.BindOfcmItemNumericIDs(ctx, uid, hash, binds))
	}
	activate("gear-v1")
	create := func(key string) *store.Item {
		t.Helper()
		saved, err := s.CreateItem(ctx, uid, key, "backpack", 1)
		must(err)
		row, err := db.GetItemByGUID(ctx, saved.GUID)
		must(err)
		return row
	}
	for _, k := range reels {
		factory, mod := create(k), create("test.gear."+k)
		inspect := func(row *store.Item, wear float64) [9]float64 {
			t.Helper()
			fields, e := FieldsFromJSON(row.FieldsJSON)
			must(e)
			for _, slot := range []int64{reelPartCatBearing, reelPartCatGear, reelPartCatMotor} {
				part, _, _, ok := s.selectedReelPart(ctx, fields, slot)
				if ok {
					if k != "elcon_5999" || slot == reelPartCatMotor {
						setReelChildDurability(part, wear)
					}
				} else if k == "elcon_5999" && slot == reelPartCatMotor {
					t.Fatal("missing motor", row.ItemID)
				}
			}
			row.FieldsJSON, e = FieldsToJSON(fields)
			must(e)
			tree, e := s.ItemToTree(ctx, row)
			must(e)
			if k == "elcon_5999" {
				part, spec, _, found := s.selectedReelPart(ctx, tree.Fields, reelPartCatMotor)
				if !found || math.Abs(reelChildDurability(part)-wear) > 1e-5 {
					t.Fatalf("%s motor durability: sent %v, expected %v", row.ItemID, reelChildDurability(part), wear)
				}
				for field, attr := range map[string]string{"npnlhobgfen": electricMotorPowerAttr, "mbbdpnidheg": "fgkfkgimfgo"} {
					if v, ok := wireFloatAt(part, field); !ok || v <= 0 || v != itemDefF32(spec, attr) {
						t.Fatalf("%s motor %s: sent %v expected %v", row.ItemID, field, v, itemDefF32(spec, attr))
					}
				}
			}
			if k == "fly_5426" {
				_, guide, _, found := s.selectedReelPart(ctx, tree.Fields, 48)
				if !found || guide.ItemID != "reellineguide_1" {
					t.Fatalf("%s missing line guide: %+v", row.ItemID, guide)
				}
			}
			transmitted, _ := wireFloatAt(tree, csStrength)
			perf, e := s.buildReelPerformance(context.Background(), row)
			must(e)
			def, e := s.itemDefForRow(ctx, row)
			must(e)
			typ, size, cap := s.castReelSpoolStats(ctx, row, "mono_15065")
			return [9]float64{transmitted, perf.BaseDragKg, perf.LockedDragKg, perf.CastEfficiency, perf.BearingFactor, reelGearRatio(def), float64(typ), float64(size), cap}
		}
		for _, wear := range []float64{1, 0.45, 0} {
			want, got := inspect(factory, wear), inspect(mod, wear)
			if k == "elcon_5999" {
				t.Logf("motor %.2f: sent %.3f drag %.3f lock %.3f ratio %.3f", wear, got[0], got[1], got[2], got[5])
			}
			if got != want || got[6] == 0 || (k == "elcon_5999" && wear == 1 && (got[2] <= 0 || got[5] <= 0)) {
				t.Fatalf("%s wear=%v got=%v want=%v", k, wear, got, want)
			}
		}
	}
	gear := func(prefix string) rigGearIDs {
		rod, line, leader, lc, conn := create(prefix+models[0]), create(prefix+models[1]), create(prefix+models[2]), create(prefix+models[3]), create(prefix+models[4])
		if s.defaultRigForInstance(context.Background(), db.SQL, rod) != 55 {
			t.Fatalf("%s: wrong default rig", rod.ItemID)
		}
		return rigGearIDs{Rod: rod.ItemID, RodGUID: rod.GUID, RodHandleDurability: 1, Line: line.ItemID, LineGUID: line.GUID, LineDurability: 0.7, Leader: leader.ItemID, LeaderGUID: leader.GUID, LeaderDurability: 0.8, Leadcore: lc.ItemID, LeadcoreGUID: lc.GUID, LeadcoreDurability: 0.9, Connector: conn.ItemID, ConnectorGUID: conn.GUID, ConnectorDurability: 0.6}
	}
	stock, ext := gear(""), gear("test.gear.")
	zero := create("test.gear.snap_n_swivel_40048")
	if z := s.ofcmGearDef(ctx, zero.ItemID, zero.GUID); z == nil || itemDefF32(z, gearAttrMaxLoad) != 0 {
		t.Fatal("zero load must be preserved")
	}
	want := s.loadGearSpec(ctx, stock)
	if want.RodPowerKg <= 0 || want.LineStrengthKg <= 0 || want.LeaderStrengthKg <= 0 || want.LeadcoreStrengthKg <= 0 || want.ConnectorStrengthKg <= 0 {
		t.Fatalf("invalid fixtures %+v", want)
	}
	var line map[string]any
	must(json.Unmarshal([]byte(defs[1].AttrsJSON), &line))
	line[gearAttrMaxLoad] = 0
	attrs, e := json.Marshal(line)
	must(e)
	defs[1].AttrsJSON = string(attrs)
	motor := create("test.gear.elcon_5999")
	parts, err := FieldsFromJSON(motor.FieldsJSON)
	must(err)
	defs[len(defs)-1].AttrsJSON = "{}"
	activate("gear-v2")
	if _, installed, _, found := s.selectedReelPart(ctx, parts, reelPartCatMotor); !found || installed.OfcmHash() != "gear-v1" || itemDefF32(installed, electricMotorPowerAttr) <= 0 {
		t.Fatalf("old reel must retain the purchased motor: %+v", installed)
	}
	if _, _, _, found := s.selectedReelPart(store.WithItemOwner(ctx, uid+1), parts, reelPartCatMotor); found {
		t.Fatal("another player must not borrow the purchased motor")
	}
	_, err = db.SQL.ExecContext(ctx, "UPDATE gw_ofcm_binding SET expires_at=0 WHERE userid=?", uid)
	must(err)
	if _, installed, _, found := s.selectedReelPart(ctx, parts, reelPartCatMotor); !found || installed.OfcmHash() != "gear-v1" {
		t.Fatalf("offline motor: %+v", installed)
	}
	if got := s.loadGearSpec(ctx, ext); got != want {
		t.Fatalf("purchase revision: got %+v want %+v", got, want)
	}
	if got := s.loadGearSpec(context.Background(), ext); got != want {
		t.Fatalf("offline wear: got %+v want %+v", got, want)
	}
}
