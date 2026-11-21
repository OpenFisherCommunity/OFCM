CREATE TABLE IF NOT EXISTS ofcm_mod_install(
    mod_id TEXT PRIMARY KEY,
    version TEXT NOT NULL,
    protocol TEXT NOT NULL,
    contract_hash TEXT NOT NULL DEFAULT '',
    server_hash TEXT NOT NULL DEFAULT '',
    expected_client_hash TEXT NOT NULL DEFAULT '',
    capabilities_json TEXT NOT NULL DEFAULT '[]',
    manifest_json TEXT NOT NULL DEFAULT '{}',
    enabled INTEGER NOT NULL DEFAULT 1,
    installed_at REAL NOT NULL,
    updated_at REAL NOT NULL
);

CREATE TABLE IF NOT EXISTS ofcm_content_definition(
    content_id TEXT PRIMARY KEY,
    mod_id TEXT NOT NULL,
    kind TEXT NOT NULL,
    display_name TEXT NOT NULL DEFAULT '',
    properties_json TEXT NOT NULL DEFAULT '{}',
    data_json TEXT NOT NULL DEFAULT '{}',
    content_hash TEXT NOT NULL DEFAULT '',
    updated_at REAL NOT NULL
);
CREATE INDEX IF NOT EXISTS idx_ofcm_content_definition_mod ON ofcm_content_definition(mod_id);
CREATE INDEX IF NOT EXISTS idx_ofcm_content_definition_kind ON ofcm_content_definition(kind);

CREATE TABLE IF NOT EXISTS ofcm_map_poi(
    map_content_id TEXT NOT NULL,
    poi_id TEXT NOT NULL,
    kind TEXT NOT NULL DEFAULT '',
    position_x REAL NOT NULL DEFAULT 0,
    position_y REAL NOT NULL DEFAULT 0,
    position_z REAL NOT NULL DEFAULT 0,
    rotation_x REAL NOT NULL DEFAULT 0,
    rotation_y REAL NOT NULL DEFAULT 0,
    rotation_z REAL NOT NULL DEFAULT 0,
    rotation_w REAL NOT NULL DEFAULT 1,
    interaction TEXT NOT NULL DEFAULT '',
    properties_json TEXT NOT NULL DEFAULT '{}',
    PRIMARY KEY(map_content_id, poi_id)
);

CREATE TABLE IF NOT EXISTS ofcm_shop(
    shop_id TEXT PRIMARY KEY,
    mod_id TEXT NOT NULL,
    display_name TEXT NOT NULL DEFAULT '',
    data_json TEXT NOT NULL DEFAULT '{}',
    updated_at REAL NOT NULL
);
CREATE INDEX IF NOT EXISTS idx_ofcm_shop_mod ON ofcm_shop(mod_id);

CREATE TABLE IF NOT EXISTS ofcm_mod_state(
    mod_id TEXT NOT NULL,
    namespace TEXT NOT NULL,
    state_key TEXT NOT NULL,
    value_json TEXT NOT NULL DEFAULT '{}',
    updated_at REAL NOT NULL,
    PRIMARY KEY(mod_id, namespace, state_key)
);
