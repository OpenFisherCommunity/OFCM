CREATE TABLE IF NOT EXISTS ofcm_content_pack(
    content_hash TEXT PRIMARY KEY,
    api_version TEXT NOT NULL,
    client_id TEXT NOT NULL DEFAULT '',
    mods_json TEXT NOT NULL DEFAULT '[]',
    capabilities_json TEXT NOT NULL DEFAULT '[]',
    manifest_json TEXT NOT NULL DEFAULT '{}',
    created_at REAL NOT NULL,
    updated_at REAL NOT NULL
);

-- OFCM 物品定义运行期覆盖层。静态 item_def 仍保持只读；核心物品创建和
-- 定义查询在静态表无命中时回退到这里。numeric_id 必须与客户端注入目录一致。
CREATE TABLE IF NOT EXISTS ofcm_item_def(
    item_id TEXT PRIMARY KEY,
    numeric_id INTEGER NOT NULL UNIQUE,
    content_hash TEXT NOT NULL,
    display_name TEXT NOT NULL DEFAULT '',
    category INTEGER NOT NULL,
    kind TEXT NOT NULL DEFAULT '',
    brand TEXT NOT NULL DEFAULT '',
    config_type TEXT NOT NULL DEFAULT '',
    attrs_json TEXT NOT NULL DEFAULT '{}',
    config_json TEXT NOT NULL DEFAULT '{}',
    asset_ids_json TEXT NOT NULL DEFAULT '[]',
    created_at REAL NOT NULL,
    updated_at REAL NOT NULL,
    FOREIGN KEY(content_hash) REFERENCES ofcm_content_pack(content_hash) ON DELETE CASCADE
);
CREATE INDEX IF NOT EXISTS idx_ofcm_item_def_content ON ofcm_item_def(content_hash);
