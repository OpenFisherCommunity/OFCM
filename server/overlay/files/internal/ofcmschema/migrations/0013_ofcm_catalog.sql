-- One login may use both login and realtime credentials. The epoch is
-- shared by that pair and survives a tunnel reconnect, never a new login.
CREATE TABLE IF NOT EXISTS ofcm_login_catalog (
    userid INTEGER PRIMARY KEY,
    login_epoch INTEGER NOT NULL,
    content_hash TEXT NOT NULL,
    item_count INTEGER NOT NULL CHECK(item_count >= 0),
    ready INTEGER NOT NULL CHECK(ready IN (0,1))
);
