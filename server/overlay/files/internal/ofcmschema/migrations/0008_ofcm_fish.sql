-- Fish definitions and map rosters are content-addressed OFCM overlays. The
-- upstream static SQLite database remains read-only; runtime lookups merge
-- these tables only for a player with an active binding.
CREATE TABLE IF NOT EXISTS ofcm_fish_definition(
    content_hash TEXT NOT NULL,
    content_id TEXT NOT NULL,
    mod_id TEXT NOT NULL,
    fish_key TEXT NOT NULL,
    display_name TEXT NOT NULL DEFAULT '',
    min_weight_g INTEGER NOT NULL DEFAULT 0,
    max_weight_g INTEGER NOT NULL DEFAULT 0,
    trophy_weight_g INTEGER NOT NULL DEFAULT 0,
    trophy_line_g INTEGER NOT NULL DEFAULT 0,
    super_trophy_line_g INTEGER NOT NULL DEFAULT 0,
    rarity INTEGER NOT NULL DEFAULT 0,
    length_k REAL NOT NULL DEFAULT 0.0355,
    length_p REAL NOT NULL DEFAULT 0.3333333333333333,
    model_asset_ids_json TEXT NOT NULL DEFAULT '[]',
    properties_json TEXT NOT NULL DEFAULT '{}',
    data_json TEXT NOT NULL DEFAULT '{}',
    updated_at REAL NOT NULL,
    PRIMARY KEY(content_hash, fish_key)
);
CREATE INDEX IF NOT EXISTS idx_ofcm_fish_definition_key
  ON ofcm_fish_definition(fish_key, content_hash);

CREATE TABLE IF NOT EXISTS ofcm_map_fish_roster(
    content_hash TEXT NOT NULL,
    map_key TEXT NOT NULL,
    fish_key TEXT NOT NULL,
    weight REAL NOT NULL DEFAULT 1,
    updated_at REAL NOT NULL,
    PRIMARY KEY(content_hash, map_key, fish_key)
);
CREATE INDEX IF NOT EXISTS idx_ofcm_map_fish_roster_lookup
  ON ofcm_map_fish_roster(map_key, content_hash);
