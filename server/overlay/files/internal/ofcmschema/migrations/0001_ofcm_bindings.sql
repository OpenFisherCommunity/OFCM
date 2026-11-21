CREATE TABLE IF NOT EXISTS gw_ofcm_binding(
    userid INTEGER PRIMARY KEY,
    api_version TEXT NOT NULL,
    client_id TEXT NOT NULL,
    content_hash TEXT NOT NULL,
    mods_json TEXT NOT NULL DEFAULT '[]',
    capabilities_json TEXT NOT NULL DEFAULT '[]',
    accepted INTEGER NOT NULL DEFAULT 0,
    reason TEXT NOT NULL DEFAULT '',
    updated_at REAL NOT NULL,
    expires_at REAL NOT NULL
);
CREATE INDEX IF NOT EXISTS idx_gw_ofcm_binding_expires ON gw_ofcm_binding(expires_at);
