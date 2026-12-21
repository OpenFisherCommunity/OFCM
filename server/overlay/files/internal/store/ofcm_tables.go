package store

import "slices"

// seed.Ensure 可以先于 OFCM 迁移运行。仅下列已登记的运行表允许暂缺。
var ofcmRuntimeTables = []string{
	"gw_ofcm_binding",
	"ofcm_schema_migrations", "ofcm_content_pack",
	"ofcm_mod_install", "ofcm_mod_state", "ofcm_player_mod_state",
	"ofcm_item_definition", "ofcm_player_item_numeric", "ofcm_item_origin",
	"ofcm_content_definition", "ofcm_map_poi", "ofcm_shop", "ofcm_hook_status",
	"ofcm_fish_definition", "ofcm_map_fish_roster", "ofcm_map_travel", "ofcm_shop_receipt", "ofcm_placement", "ofcm_login_catalog", "ofcm_water_ticket",
}

func isOptionalOfcmTable(name string) bool {
	return slices.Contains(ofcmRuntimeTables, name)
}
