-- OFCM item definitions are content-addressed, not globally numbered.
-- numeric_id belongs to a player's active client content pack. A GUID-level
-- origin row keeps already-created items resolvable after a pack update.
CREATE TABLE IF NOT EXISTS ofcm_item_definition(
    content_hash TEXT NOT NULL,
    item_id TEXT NOT NULL,
    numeric_hint INTEGER NOT NULL DEFAULT 0,
    display_name TEXT NOT NULL DEFAULT '',
    category INTEGER NOT NULL,
    kind TEXT NOT NULL DEFAULT '',
    brand TEXT NOT NULL DEFAULT '',
    config_type TEXT NOT NULL DEFAULT '',
    attrs_json TEXT NOT NULL DEFAULT '{}',
    config_json TEXT NOT NULL DEFAULT '{}',
    asset_ids_json TEXT NOT NULL DEFAULT '[]',
    created_at REAL NOT NULL,
    updated_at REAL NOT NULL,
    PRIMARY KEY(content_hash, item_id),
    FOREIGN KEY(content_hash) REFERENCES ofcm_content_pack(content_hash) ON DELETE CASCADE
);

INSERT OR IGNORE INTO ofcm_item_definition(
    content_hash,item_id,numeric_hint,display_name,category,kind,brand,config_type,
    attrs_json,config_json,asset_ids_json,created_at,updated_at)
SELECT content_hash,item_id,numeric_id,display_name,category,kind,brand,config_type,
       attrs_json,config_json,asset_ids_json,created_at,updated_at
  FROM ofcm_item_def;

DROP TABLE IF EXISTS ofcm_item_def;

CREATE INDEX IF NOT EXISTS idx_ofcm_item_definition_item ON ofcm_item_definition(item_id);
CREATE INDEX IF NOT EXISTS idx_ofcm_item_definition_content ON ofcm_item_definition(content_hash);

CREATE TABLE IF NOT EXISTS ofcm_player_item_numeric(
    userid INTEGER NOT NULL,
    content_hash TEXT NOT NULL,
    item_id TEXT NOT NULL,
    numeric_id INTEGER NOT NULL,
    updated_at REAL NOT NULL,
    PRIMARY KEY(userid, content_hash, item_id),
    UNIQUE(userid, content_hash, numeric_id),
    FOREIGN KEY(content_hash, item_id)
      REFERENCES ofcm_item_definition(content_hash, item_id) ON DELETE CASCADE
);
CREATE INDEX IF NOT EXISTS idx_ofcm_player_item_numeric_item
  ON ofcm_player_item_numeric(userid, item_id, numeric_id);

CREATE TABLE IF NOT EXISTS ofcm_item_origin(
    guid TEXT PRIMARY KEY,
    content_hash TEXT NOT NULL,
    item_id TEXT NOT NULL,
    created_at REAL NOT NULL,
    FOREIGN KEY(content_hash, item_id)
      REFERENCES ofcm_item_definition(content_hash, item_id)
);
CREATE INDEX IF NOT EXISTS idx_ofcm_item_origin_definition
  ON ofcm_item_origin(content_hash, item_id);
