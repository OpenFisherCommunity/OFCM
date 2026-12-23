# 社区 Mod 名录

欢迎为 RF4 单机模拟生态贡献 Mod！本目录收录社区发布的 OFCM Mod 索引：每个条目
指向 Mod 的仓库或发布地址，供玩家与服务器管理员浏览和安装。

> **定位说明**：本名录只做展示与索引。收录不代表 OFCM 维护者对 Mod 的安全性
> 或质量背书——Mod 是任意代码，安装前请自行审查来源与内容。

## 已收录 Mod

| Mod | 作者 | 类型 | 说明 | 地址 |
|---|---|---|---|---|
| [多人可见](../client/samples/Rf4.Ofcm.VisibleAnglers) | Quu | 联机 | 在同一水域自动显示附近玩家、装备及动作，纯客户端组播 | 本仓库 `client/samples/` |
| [community.ofcm.remote-shop](../client/samples/Rf4.Ofcm.RemoteShopSample) | OFCM Team | 商店 | 远程商店：任意场景 `!shop` 打开面板，服务端权威购买 | 本仓库 `client/samples/` |
| [community.ofcm.map-teleport](../client/samples/Rf4.Ofcm.MapTeleportSample) | OFCM Team | 工具 | 地图传送：纸图右键任意位置传送（确认弹窗 + 落地校准） | 本仓库 `client/samples/` |
| [community.ofcm.skip-intro](../client/samples/Rf4.Ofcm.SkipIntro) | OFCM Team | 工具 | 启动后直进指定界面（默认登录页）：加载目标场景并卸载开场场景，无光敏提示 / Logo 视频；首帧前深色占位替代白屏（显示即不透明） | 本仓库 `client/samples/` |
| [RF4 Lens](https://github.com/PrivateLiang/rf4-lens-mod) | PrivateLiang | 工具 | 离线场景对象与类型查看；F8 打开独立工作台，只读显示场景组件和本机程序集类型声明 | [作者仓库](https://github.com/PrivateLiang/rf4-lens-mod) |
| [威海 · 青屿湾](https://github.com/PrivateLiang/rf4-qingyu-bay) | PrivateLiang | 地图、内容、商店 | 单机独立海钓水域：13 处钓区、18 种新鱼、8 种原有鱼及港口商店、车船；需 RF4 4.0.25034 和 OFCM 0.9.0 双端。 | [作者仓库](https://github.com/PrivateLiang/rf4-qingyu-bay) |

机器可读索引见 [`mods.json`](mods.json)。

## 如何提交你的 Mod

1. Fork 本仓库，在 [`mods.json`](mods.json) 的 `mods` 数组里追加一个条目
   （字段见下文），并在上方表格加一行同信息的 Markdown。
2. 提交 PR，标题形如 `mod: 收录 community.yourmod`。
3. 维护者核对通过后合并，Mod 即出现在本名录与 Web Manager 的社区列表中。

### 收录要求

- `mod.json` 通过 `client/tools/Rf4.Ofcm.Cli` 的 `validate` 校验；
  Mod ID 使用你控制的命名空间（如 `community.yourname.yourmod`）。
- 内容合法：不包含未经授权的第三方资源（美术/音频/数据表），不修改或分发
  `GameAssembly.dll`。
- 描述真实：功能、客户端/服务端两侧需求、已知限制如实填写。
- 不含恶意行为：不窃取凭据、不留后门、不在官方服务器环境生效
  （OFCM 本身即有单机安全门，但请作者自觉声明）。
- 可选：提供 Ed25519 公钥并签名发布包（见 [SIGNING](../docs/SIGNING.md)），
  签名 Mod 在服务端 Trust Store 体系下可被标记为已验证发布者。

### mods.json 字段说明

| 字段 | 必填 | 说明 |
|---|---|---|
| `id` | ✅ | Mod ID，须与包内 `mod.json` 一致 |
| `name` | ✅ | 显示名称 |
| `author` | ✅ | 作者或团队名 |
| `repo` | ✅ | 仓库/发布页地址 |
| `path` | ❌ | Mod 在本仓库内的相对路径（仓库内示例填写此项） |
| `version` | ✅ | 当前版本 |
| `apiVersion` | ✅ | 编译时使用的 OFCM API 版本 |
| `sides` | ✅ | `client` / `server-content` / `server-sidecar` / `native` |
| `categories` | ❌ | 分类标签，如 `shop`、`tool`、`map`、`content` |
| `description` | ✅ | 一句话说明 |
