CREATE TABLE IF NOT EXISTS ofcm_player_mod_state(
    userid INTEGER NOT NULL,
    mod_id TEXT NOT NULL,
    revision INTEGER NOT NULL,
    state_json TEXT NOT NULL DEFAULT '{}',
    updated_at REAL NOT NULL,
    PRIMARY KEY(userid, mod_id)
);
CREATE INDEX IF NOT EXISTS idx_ofcm_player_mod_state_mod ON ofcm_player_mod_state(mod_id);