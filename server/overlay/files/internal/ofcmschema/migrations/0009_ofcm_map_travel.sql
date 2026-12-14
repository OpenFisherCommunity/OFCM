-- Only the server package installer writes travel routes. Client handshakes
-- can advertise content, but cannot supply a destination or weather template.
CREATE TABLE IF NOT EXISTS ofcm_map_travel(
    mod_id TEXT NOT NULL,
    map_id TEXT NOT NULL,
    level_key TEXT NOT NULL COLLATE NOCASE,
    scene_name TEXT NOT NULL COLLATE NOCASE,
    template_key TEXT NOT NULL,
    default_spot INTEGER NOT NULL CHECK(default_spot >= 0),
    PRIMARY KEY(mod_id, map_id)
);
CREATE INDEX IF NOT EXISTS idx_ofcm_map_travel_level ON ofcm_map_travel(level_key);
