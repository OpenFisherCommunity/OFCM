-- Keep the origin of each weight, including standalone fish packs.
ALTER TABLE ofcm_map_fish_roster ADD COLUMN source_mod_id TEXT NOT NULL DEFAULT '';
ALTER TABLE ofcm_map_fish_roster ADD COLUMN provider_mod_id TEXT NOT NULL DEFAULT '';
ALTER TABLE ofcm_map_fish_roster ADD COLUMN explicit_map INTEGER NOT NULL DEFAULT 0;

-- Existing rows have no imported-provider syntax. Recover their owner from
-- the matching map or fish, never an arbitrary map in a multi-mod handshake.
UPDATE ofcm_map_fish_roster AS r SET source_mod_id=COALESCE((
    SELECT d.mod_id FROM ofcm_content_definition d
    WHERE d.content_hash=r.content_hash AND lower(d.kind)='map'
      AND COALESCE(NULLIF(json_extract(d.data_json,'$.serverLocationKey'),''),
                   NULLIF(json_extract(d.properties_json,'$.serverLocationKey'),''),
                   NULLIF(json_extract(d.data_json,'$.mapKey'),''),
                   NULLIF(json_extract(d.properties_json,'$.mapKey'),''),
                   NULLIF(json_extract(d.data_json,'$.sceneName'),''),
                   NULLIF(json_extract(d.properties_json,'$.sceneName'),''),d.content_id)=r.map_key
    ORDER BY d.content_id LIMIT 1
), (SELECT f.mod_id FROM ofcm_fish_definition f
    WHERE f.content_hash=r.content_hash AND f.fish_key=r.fish_key), '');
