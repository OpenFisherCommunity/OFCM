-- One sale per physical ticket. The timestamp is set once, on first boarding.
CREATE TABLE IF NOT EXISTS ofcm_water_ticket (
    guid TEXT PRIMARY KEY REFERENCES item(guid) ON DELETE CASCADE,
    userid INTEGER NOT NULL,
    office TEXT NOT NULL,
    kind TEXT NOT NULL CHECK (kind IN ('skiff','atv')),
    item_id TEXT NOT NULL,
    expires_at INTEGER NOT NULL DEFAULT 0
);
CREATE INDEX IF NOT EXISTS idx_ofcm_water_ticket_owner
    ON ofcm_water_ticket(userid, office, kind, item_id, expires_at);
