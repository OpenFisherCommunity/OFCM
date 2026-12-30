# OFCM · OpenFisherCommunityMods

OFCM 是 RF4 本地模拟器的 Mod 框架。你可以做一张有独立钓区和港口商店的地图，也可以只发布一种鱼、一根钓竿或一个客户端工具。不同作者的内容可以在同一个世界里组合，由服主决定投放位置。

**[下载预览包](https://github.com/OpenFisherCommunity/OFCM/releases)** · [社区 Mod 名录](community-mods/README.md) · [安装指南](docs/INSTALL.md) · [SDK 快速开始](docs/SDK.md) · [文档索引](docs/README.md) · [Discord 与 QQ 群](https://github.com/OpenFisherCommunity/.github/blob/main/profile/README.md#交流与贡献)

> 仅用于自备的 RF4 **4.0.25034** 离线副本、本地模拟器或 `rf4mock`。请勿连接官方服务器。OFCM 不分发游戏文件，不修改或分发 `GameAssembly.dll`。代码型 Mod 可以执行任意代码，安装前请核实来源。[安全说明](docs/SECURITY.md)

## 怎么开始

**想直接玩社区 Mod？** 下载 [RF4 Hub 最新预览版](https://github.com/OpenFisherCommunity/RF4_HUB/releases)，选择自己的 RF4 `4.0.25034`，添加 Mod，再确认安装。支持自动获取组件的 Hub 会准备 BepInEx 和互操作程序集。需要手动安装时，请取用 [4.0.25034 固定 interop](https://github.com/OpenFisherCommunity/OFCM/releases/tag/interop-4.0.25034)。[Hub 增强组件指南](https://github.com/OpenFisherCommunity/RF4_HUB/blob/main/docs/guide.md#首次准备增强组件)

手动安装或开发时，在同一次 [Release](https://github.com/OpenFisherCommunity/OFCM/releases) 的 Assets 中按需选择，用 `SHA256SUMS.txt` 核对下载。标有 **Pre-release** 的构建供离线测试。

| 用途 | 下载文件 | 下一步 |
| --- | --- | --- |
| 给离线客户端加载 Mod | `OFCM-Client-win-x64.zip` | [安装 Client](docs/INSTALL.md#客户端)，让 `Mods/OFCM/<id>/` 直接包含 `mod.json`，启动前依次运行 `doctor` 和 `prepare`。 |
| 手动补充客户端运行组件 | `ofcm-interop-win-x64-4.0.25034.zip` | 正式版和预览版都提供同一份[固定资源](docs/INTEROP_RESOURCES.md)，搭配 Client 使用。仅开服或纯净游玩无需下载。 |
| 制作和检查 Mod | `OFCM-Sdk-win-x64.zip` | [创建项目](docs/SDK.md)。纯内容包无需编译器，托管 C# 项目需要 .NET 10 SDK。 |
| 给服务端增加 Mod 支持 | `OFCM-Server-win-x64.zip` | 在新版 RF4 Hub 选择增强版。Hub 自动搭配服务端资源，服主无需安装 Go 或 Git。 |
| 从源码构建服务端 | `OFCM-ServerOverlay.zip` | 在干净的 [rf4_server_simulator](https://github.com/OpenFisherCommunity/rf4_server_simulator) 检出上[验证并应用补丁](docs/SERVER_OVERLAY.md)。 |

## 独立水域与跨包投放

[社区名录](community-mods/README.md)已收录「威海 · 青屿湾」这样的独立海钓地图，也有远程商店、地图传送和跳过开场等工具。名录只提供索引，收录不代表安全审查。

- **地图作者**可定义场景、出生点、地图预览、陆地和岛屿、钓区水深、鱼种权重及服务点。独立水域要求客户端、网关和游戏服务端都支持 OFCM **0.9.0**。[独立水域规范](docs/INDEPENDENT_WATERS.md) · [资源规范](docs/ASSET_RESOURCE_SPEC.md)
- **鱼种与物品作者**可以单独发布内容。地图和商店可以引用其他包提供的对象，请在[清单](docs/MOD_MANIFEST.md)中声明依赖和所需能力。[内容 API](docs/CONTENT_API.md)
- **服主**在 [Web Manager](docs/MOD_MANAGER.md) 安装并启用相关包，按提示重启后进入[投放管理中心](docs/PLACEMENTS.md)。例如，把一种鱼投放到指定钓区并设定相对权重，或只在港口渔具店上架一根新竿并定价。规则随当前世界保存，可暂停或撤回。

仅安装额外内容包不会让每片水域都出现新鱼，也不会让所有商店自动上架新装备。跨包投放需要明确选择目标。

## 做第一个内容包

解压 SDK，在 PowerShell 7 中将 `$dev` 改成实际路径，在空工作目录中执行以下命令。

```powershell
$dev = 'D:\Tools\OFCM-SDK\bin\ofcm-dev.exe'
& $dev new community.example.catalog .\Catalog --template declarative
if ($LASTEXITCODE) { throw '创建失败' }
& $dev check .\Catalog --json
if ($LASTEXITCODE) { throw '请先修正检查报告中的错误' }
& $dev pack .\Catalog .\Catalog.zip
```

生成的 `Catalog.zip` 用于验证双端内容注册和哈希。编辑 `Catalog/shared/content.json` 后重新检查，用新的文件名打包。模板本身不会生成可购买的商品。

| 要扩展的内容 | 开发入口 |
| --- | --- |
| 地图、鱼种、商品等数据（`declarative`） | [声明式内容与清单](docs/MOD_MANIFEST.md) · [Mod 开发指南](docs/MOD_AUTHORING.md) |
| C# 交互和工具（`managed`） | [托管示例](client/samples/README.md) · [集成方式](docs/INTEGRATION_PATTERNS.md) |
| 原生插件（`native`） | [Native ABI](docs/NATIVE_MOD_ABI.md) · [最小示例](samples/native-basic/) |
| 服务端独立进程（`sidecar`）与双端通信 | [架构](docs/ARCHITECTURE.md) · [内容协商、RPC 与 SSE](docs/CONTENT_NEGOTIATION.md) |

发布前请检查依赖、游戏版本和双端要求。可使用 [Ed25519 签名](docs/SIGNING.md)，再按[收录说明](community-mods/README.md#如何提交你的-mod)提交作品。

## 兼容性与运行方式

| 组件 | 当前基线 |
| --- | --- |
| RF4 / Unity / BepInEx | `4.0.25034` / `2022.3.62f3` / `6.0.0-be.793+dbc82f0` |
| OFCM API | `0.9.0`，兼容满足能力要求的 0.8 清单。独立水域需 0.9 双端支持。 |
| [自动分配内容 ID](docs/CONTENT_API.md#自动分配内容-id) | 新包可在各自的 Mod 命名空间中复用局部名。共享声明省略内容 ID 时，请同时更新客户端和服务端。 |
| 服务端增强 | 按[接口范围、游戏版本和能力](server/overlay/compatibility.json)选择 RF4SS，源码复现使用[锁定的提交](server/overlay/upstream.lock.json)和 Go `1.27.3`。[后台商品搜索](docs/SERVER_OVERLAY.md#物品扩展接口)沿用所选 RF4SS 的匹配规则。[模拟器与 OFCM 分开报告版本](docs/SERVER_OVERLAY.md#版本锁定)。 |
| 独立水域后台 | 与游戏服配套构建，参见[地图安装与联动验收](docs/INDEPENDENT_WATERS.md#地图安装与联动验收)。 |
| 工具链 | .NET 10 SDK x64 · PowerShell 7.2+。BepInEx 适配器目标为 `net6.0`。 |

宿主根据 `mod.json` 解析依赖并确定加载顺序。某个 Mod 加载失败时，宿主会隔离故障并记录日志。包可以只在一端运行，也可以在两端共享契约。双端连接时会核对内容哈希和能力，物品按玩家和内容来源匹配，库存、价格、鱼获及结算由模拟器确认。切换内容组合前请备份存档，详见[版本检查](docs/SERVER_OVERLAY.md#双端内容包的版本检查)与[背包物品编号](docs/SERVER_OVERLAY.md#背包物品编号)。

Web Manager 支持安装单个最大 1 GiB 的 Mod ZIP、启停、隔离卸载、恢复和管理信任库。原生补丁支持计划、应用、校验和还原，升级前请按[安装指南](docs/INSTALL.md)恢复旧补丁。

## 参与框架开发

下列客户端测试可在仓库根目录运行，无需游戏文件。

```powershell
dotnet build .\client\tests\Rf4.Ofcm.Tests\Rf4.Ofcm.Tests.csproj -c Debug
dotnet run --project .\client\tests\Rf4.Ofcm.Tests\Rf4.Ofcm.Tests.csproj -c Debug --no-build
```

用 `.\server\overlay\verify.ps1` 在独立副本中验证当前 RF4SS 主线和补丁。传入 `-Commit` 可复现指定构建。完整插件编译、interop 前提和发行包制作见[构建说明](docs/BUILD.md)。

[贡献指南](CONTRIBUTING.md) · [报告问题](https://github.com/OpenFisherCommunity/OFCM/issues) · [安全问题](SECURITY.md) · [MIT 许可证](LICENSE)
