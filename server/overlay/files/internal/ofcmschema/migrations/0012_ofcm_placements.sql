CREATE TABLE IF NOT EXISTS ofcm_placement (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    kind TEXT NOT NULL CHECK(kind IN ('fish','item')),
    provider TEXT NOT NULL,
    source_id TEXT NOT NULL,
    source_hash TEXT NOT NULL,
    owner TEXT NOT NULL,
    map_id TEXT NOT NULL,
    map_hash TEXT NOT NULL,
    target TEXT NOT NULL,
    symbol TEXT NOT NULL,
    amount INTEGER NOT NULL CHECK(amount>0),
    enabled INTEGER NOT NULL CHECK(enabled IN (0,1)),
    UNIQUE(owner,map_id,kind,target,symbol)
);
CREATE INDEX IF NOT EXISTS ofcm_placement_target ON ofcm_placement(kind,map_id,target,enabled);
