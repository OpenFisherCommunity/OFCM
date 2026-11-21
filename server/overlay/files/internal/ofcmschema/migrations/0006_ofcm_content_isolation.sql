-- Content definitions are scoped by their immutable content pack. Two players
-- may bind packs with the same map/shop/content ID without overwriting each
-- other. Visibility is resolved through gw_ofcm_binding and global Mod scope.
CREATE TABLE ofcm_content_definition_v2(
    content_hash TEXT NOT NULL,
    content_id TEXT NOT NULL,
    mod_id TEXT NOT NULL,
    kind TEXT NOT NULL,
    display_name TEXT NOT NULL DEFAULT '',
    properties_json TEXT NOT NULL DEFAULT '{}',
    data_json TEXT NOT NULL DEFAULT '{}',
    updated_at REAL NOT NULL,
    PRIMARY KEY(content_hash, content_id)
);

INSERT INTO ofcm_content_definition_v2(
    content_hash, content_id, mod_id, kind, display_name, properties_json, data_json, updated_at)
SELECT COALESCE(NULLIF(content_hash,''),'legacy:' || mod_id), content_id, mod_id, kind,
       display_name, properties_json, data_json, updated_at
  FROM ofcm_content_definition;

DROP TABLE ofcm_content_definition;
ALTER TABLE ofcm_content_definition_v2 RENAME TO ofcm_content_definition;
CREATE INDEX IF NOT EXISTS idx_ofcm_content_definition_mod ON ofcm_content_definition(mod_id);
CREATE INDEX IF NOT EXISTS idx_ofcm_content_definition_kind ON ofcm_content_definition(kind);
CREATE INDEX IF NOT EXISTS idx_ofcm_content_definition_id ON ofcm_content_definition(content_id);

CREATE TABLE ofcm_map_poi_v2(
    content_hash TEXT NOT NULL,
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
    PRIMARY KEY(content_hash, map_content_id, poi_id)
);

INSERT INTO ofcm_map_poi_v2(
    content_hash, map_content_id, poi_id, kind, position_x, position_y, position_z,
    rotation_x, rotation_y, rotation_z, rotation_w, interaction, properties_json)
SELECT COALESCE((SELECT d.content_hash FROM ofcm_content_definition d
                  WHERE d.content_id=p.map_content_id AND d.kind='map' LIMIT 1), ''),
       p.map_content_id, p.poi_id, p.kind, p.position_x, p.position_y, p.position_z,
       p.rotation_x, p.rotation_y, p.rotation_z, p.rotation_w, p.interaction, p.properties_json
  FROM ofcm_map_poi p;

DROP TABLE ofcm_map_poi;
ALTER TABLE ofcm_map_poi_v2 RENAME TO ofcm_map_poi;
CREATE INDEX IF NOT EXISTS idx_ofcm_map_poi_lookup ON ofcm_map_poi(content_hash, map_content_id);

CREATE TABLE ofcm_shop_v2(
    content_hash TEXT NOT NULL,
    shop_id TEXT NOT NULL,
    mod_id TEXT NOT NULL,
    display_name TEXT NOT NULL DEFAULT '',
    data_json TEXT NOT NULL DEFAULT '{}',
    updated_at REAL NOT NULL,
    PRIMARY KEY(content_hash, shop_id)
);

INSERT INTO ofcm_shop_v2(content_hash, shop_id, mod_id, display_name, data_json, updated_at)
SELECT COALESCE((SELECT d.content_hash FROM ofcm_content_definition d
                  WHERE d.content_id=s.shop_id AND d.kind='shop' LIMIT 1), ''),
       s.shop_id, s.mod_id, s.display_name, s.data_json, s.updated_at
  FROM ofcm_shop s;

DROP TABLE ofcm_shop;
ALTER TABLE ofcm_shop_v2 RENAME TO ofcm_shop;
CREATE INDEX IF NOT EXISTS idx_ofcm_shop_mod ON ofcm_shop(mod_id);
CREATE INDEX IF NOT EXISTS idx_ofcm_shop_lookup ON ofcm_shop(shop_id);
