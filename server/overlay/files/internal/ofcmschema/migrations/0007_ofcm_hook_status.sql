CREATE TABLE IF NOT EXISTS ofcm_hook_status(
    userid INTEGER NOT NULL,
    mod_id TEXT NOT NULL,
    hook_id TEXT NOT NULL,
    state TEXT NOT NULL,
    detail TEXT NOT NULL DEFAULT '',
    address TEXT NOT NULL DEFAULT '',
    updated_at REAL NOT NULL,
    PRIMARY KEY(userid, mod_id, hook_id)
);
CREATE INDEX IF NOT EXISTS idx_ofcm_hook_status_updated ON ofcm_hook_status(updated_at);
CREATE INDEX IF NOT EXISTS idx_ofcm_hook_status_mod ON ofcm_hook_status(mod_id, updated_at);
