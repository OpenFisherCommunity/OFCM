-- OFCM RPC IDs are opaque strings, independent of native numeric call IDs.
CREATE TABLE IF NOT EXISTS ofcm_shop_receipt(
    userid INTEGER NOT NULL,
    request_id TEXT NOT NULL,
    mod_id TEXT NOT NULL,
    shop_id TEXT NOT NULL,
    row_key TEXT NOT NULL,
    result_json TEXT NOT NULL,
    created_at INTEGER NOT NULL,
    PRIMARY KEY(userid, request_id)
);
CREATE INDEX IF NOT EXISTS idx_ofcm_shop_receipt_created ON ofcm_shop_receipt(created_at);
