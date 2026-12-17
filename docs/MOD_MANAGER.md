# Mod Manager

服务端 Mod Manager 是内嵌在 gateway 中的本机 Web 页面。它不是公网管理后台。

## 访问

应用 Overlay 并启用 OFCM 后，从服务器主机访问：

```text
https://127.0.0.1:<gateway-https-port>/ofcm/admin
```

页面要求 `RemoteAddr` 为 loopback；通过反向代理或远程主机访问会被拒绝。

## 功能

- 查看已扫描 Mod 的 ID、版本、runtime、client/server/shared 和签名状态。
- 通过 ZIP 上传安装 Mod 包。
- 启用/禁用 Mod；服务端部分变更需要重启。
- 隔离卸载 Mod。
- 从隔离区恢复或永久删除。
- 编辑 Trust Store。
- 查看 Hook `resolved/installed/removed/failed` 状态。
- 查看玩家 content binding、numeric ID 绑定和 item origin 数量。

## 安装约束

ZIP 必须：

- 大小不超过 256 MiB，解压后不超过 512 MiB；
- 最多 8192 个条目；
- 只包含一个 Mod 包；
- 包根目录有合法 `mod.json`；
- 不包含路径逃逸、符号链接或重复文件覆盖；
- 在启用签名策略时通过 Ed25519 校验。
- 配置了 `required_api_version` / `required_game_version` 时，安装前校验包的 apiVersion/gameVersion（`*` 跳过）；`required_api_version` 可用逗号列出精确版本，例如 `"0.8.0,0.9.0"` 允许两代包共存，单版本仍只接受该版本；不匹配的包在安装入口即被拒绝，避免污染 Mods 目录导致 gameserver 启动扫描整体失败。

安装使用 staging 目录和重命名，不会直接覆盖正在使用的目录。

大型 Unity Bundle 不应塞进一个超大 ZIP。可以把拆分后的 Bundle 直接放到
Mod 包目录，gateway 会按 SHA-256 索引最大 64 GiB 的内容文件，并通过
`GET /ofcm/v1/content/<sha256>` 支持 HTTP Range 分段下载；客户端缓存也使用
`.part` 文件断点续传并在完成后复核 SHA-256。ZIP 安装上限仍是 256 MiB。

## 隔离卸载

卸载不是立即删除：

```text
<mods>/.ofcm-uninstalled/<timestamp>-<mod-id>/
```

恢复要求目标 Mod ID 不存在；永久删除需要显式确认。这样可以先验证玩家物品和 origin 记录是否还能正确解码，再决定是否清理。

## 状态接口

本机页面调用：

```text
GET  /ofcm/v1/admin/status
POST /ofcm/v1/admin/mods/install
POST /ofcm/v1/admin/mods/<id>/enabled
POST /ofcm/v1/admin/mods/<id>/uninstall
GET  /ofcm/v1/admin/quarantine
POST /ofcm/v1/admin/quarantine/<name>/restore
DELETE /ofcm/v1/admin/quarantine/<name>?confirm=purge
GET  /ofcm/v1/admin/trust
POST /ofcm/v1/admin/trust
```

这些接口只在本机 loopback 被 handler 接受。
