# OFCM

**OpenFisherCommunityMods（OFCM）** 是面向 **RF4 单机模拟器 / rf4mock / 离线研究环境** 的 Mod 宿主、治理层和双端内容扩展平台。

OFCM 不把 RF4 的混淆内部结构伪装成一套永久稳定的游戏 API。它提供的是可重复的接入与治理手段：Mod 可以走托管代码、Native Hook、声明式内容或服务端 sidecar，OFCM 负责发现、排序、启停、失败隔离、内容哈希、签名、玩家级隔离、RPC/SSE 和服务端准入。

> OFCM 只能用于单机模拟器或离线环境。项目不连接官方服务器，不修改或分发 `GameAssembly.dll`，也不承诺 Mod 代码是安全的沙箱。

## 能力

- 四种运行方式：`managed`、`native`、`declarative`、`sidecar`。
- `mod.json` 清单、依赖排序、循环检测、作用域日志、内容回滚和生命周期。
- 玩家级内容隔离：`contentHash + contentId` 寻址，numeric ID 按玩家绑定。
- 物品、钓具、地图、鱼种/地图名册、POI、商店、AssetBundle、原生客户端场景补丁、聊天命令和 RPC 扩展。
- 客户端与服务端的 HTTPS 握手、内容哈希、能力校验和 realtime 会话准入。
- 带 Bearer 鉴权、超时和限速的 RPC，以及 SSE 服务端事件。仅使用声明式内容包时也可调用内置的商店购买和地图传送 RPC。
- 服务端 Web Manager：流式安装单个 [MOD ZIP](docs/MOD_MANAGER.md)（最大 1 GiB）、启停、隔离卸载、恢复、永久删除、Trust Store 和 Hook 状态。
- 原生客户端补丁 CLI：`plan` / `apply` / `verify` / `restore`，带基础哈希、事务备份和跨 Mod 目标冲突检测。
- Ed25519 包签名、密钥 ID、信任库和撤销。
- 服务端以 Overlay 形式叠加到用户自己的 `rf4_server_simulator` 上，不复制上游本体。

## 仓库结构

```text
client/                 C# API、Core、BepInEx 适配器、CLI、测试和打包脚本
server/overlay/         固定上游提交的补丁、独立 Go 模块和应用工具
sdk/native/             Native ABI 头文件
samples/                Native 示例；client/samples/ 内含托管示例（远程商店、地图传送）
community-mods/         社区 Mod 名录：已收录 Mod 列表与提交指引
docs/                   最终态架构、构建、作者和安全文档
scripts/                仓库级验证脚本
```

## 兼容基线

| 项目 | 版本 |
|---|---|
| RF4 客户端 | `4.0.25034` |
| BepInEx | `6.0.0-be.793+dbc82f0` |
| Unity | `2022.3.62f3` |
| OFCM API | `0.9.0`，兼容 0.8 清单 |
| rf4_server_simulator | `main@97d95121be2724dc0bca185eca5158e42c9a9227` |
| 钓组装配 | 换客户端后按物品原定义识别竿型和鱼饵，见[钓组与拆分](docs/SERVER_OVERLAY.md#钓组与拆分) |
| 双端内容包 | 握手支持顶层 `contentFiles` 和 `client.contentFiles`，见[版本检查](docs/SERVER_OVERLAY.md#双端内容包的版本检查) |
| 背包物品 | 更换客户端后，已购物品按玩家当前目录显示，见[物品编号](docs/SERVER_OVERLAY.md#背包物品编号)；[同类物品合并](docs/SERVER_OVERLAY.md#可堆叠物品)保留原来源 |
| 独立地图与跨包投放 | [独立水域](docs/INDEPENDENT_WATERS.md)支持 0.9.0 运行能力协商，按世界、钓区和柜台管理[对象投放](docs/PLACEMENTS.md) |
| 存档兼容 | 支持首次初始化与已完成 OFCM 迁移的数据库，见[表归属检查](docs/SERVER_OVERLAY.md#表归属检查) |
| 稳定发布基线 | `v0.1.13` |
| Go | `1.27.3` |

上游移动后，必须重新生成 Overlay patch 并经干净 checkout 全量测试，不能只改锁文件版本号。

## 按角色开始

从 [GitHub Releases](https://github.com/OpenFisherCommunity/OFCM/releases) 下载已构建的文件。玩家选 `OFCM-Client-win-x64.zip`，作者选 `OFCM-Sdk-win-x64.zip`，服主选 `OFCM-ServerOverlay.zip`。标记为 Pre-release 的版本用于离线测试，仅保留最近一版。下载后可用同页的 `SHA256SUMS.txt` 校验。GitHub 自动生成的 Source code 为源码快照。

| 我想做什么 | 当前入口 | 日常操作范围 |
|---|---|---|
| 在客户端加载 Mod | [安装与运行](docs/INSTALL.md) | 将成品解压到 `Mods/OFCM/<id>/`，确保该目录直接包含 `mod.json`。按需应用启动前补丁，查看 `BepInEx/LogOutput.log` |
| 制作 Mod | [SDK 快速开始](docs/SDK.md) · [Mod 开发](docs/MOD_AUTHORING.md) · [清单](docs/MOD_MANIFEST.md) · [示例](client/samples/README.md) | 解压 Sdk，使用 `bin/ofcm-dev.exe new` 创建项目。托管项目用 `build` 生成 ZIP，纯内容目录用 `check` 和 `pack` |
| 管理模拟器上的 Mod | [服务端部署](docs/INSTALL.md#服务端) · [Web Manager](docs/MOD_MANAGER.md) | 使用已集成 OFCM 的服务端、`gateway.ofcm` 和本机管理页 |
| 构建或维护 OFCM | [构建](docs/BUILD.md) · [服务端 Overlay](docs/SERVER_OVERLAY.md) | 宿主、工具、上游集成和发布脚本 |

分发时选择 **Client**（玩家）或 **Sdk**（作者），**Staging** 仅供本机联调。客户端包不含游戏文件及本地 interop。构建与验收见[打包](docs/BUILD.md#打包)，组件归属与后续工作见[分层规划](plans/RUNTIME_TOOLCHAIN.md)。

## 从源码构建与测试

### 客户端测试

需要 .NET 10 SDK。API 和 Core 多目标 `net6.0;net10.0`；BepInEx 插件保持 `net6.0` 以匹配宿主运行时；测试和 CLI 统一为 `net10.0`。

```powershell
dotnet build .\client\tests\Rf4.Ofcm.Tests\Rf4.Ofcm.Tests.csproj -c Debug
dotnet run --project .\client\tests\Rf4.Ofcm.Tests\Rf4.Ofcm.Tests.csproj -c Debug --no-build
```

完整 BepInEx 构建还需要 BepInEx 和从自有客户端生成的 interop：

```powershell
.\client\scripts\fetch-bepinex.ps1
$env:UnityInteropRoot = 'D:\path\to\interop-rf4-4.0.25034'
dotnet build .\client\OFCM.sln -c Debug
```

### 服务端 Overlay

OFCM 不包含上游源码。先准备自己的 checkout，再应用锁定补丁：

```powershell
git clone https://github.com/OpenFisherCommunity/rf4_server_simulator.git D:\Code\rf4_server_simulator
git -C D:\Code\rf4_server_simulator checkout 97d95121be2724dc0bca185eca5158e42c9a9227
.\server\overlay\apply.ps1 -Target D:\Code\rf4_server_simulator
```

独立验证：

```powershell
.\server\overlay\verify.ps1
```

### 构建发行包（PowerShell 7.2+）

```powershell
.\client\scripts\package.ps1 -Target Client -Python C:\Python311\python.exe
.\client\scripts\package.ps1 -Target Sdk
```

产物写入仓库根目录的 `artifacts/`，不会进入 Git。

## Mod 包模型

一个包可以同时有客户端、服务端和共享契约：

```text
community.example.lake/
  mod.json
  client/
  server/
  shared/
```

- `client-only`：只有客户端表现或本地内容。
- `server-only`：只注册服务端规则或后台任务。
- `both`：最高优先级；两端 contract 必须匹配。

客户端不是权威数据源。库存、鱼获、价格、结算和奖励必须由模拟器确认；客户端 Mod 提交请求，服务端 Mod 返回动作意图，由 OFCM host 校验并执行。

## 示例与社区 Mod

**示例 Mod**（可直接安装、可当模板 fork）：

- [`client/samples/`](client/samples/README.md) — 托管示例：综合入门
  （SampleMod）、远程商店（RemoteShopSample）、地图传送（MapTeleportSample）
- [`samples/native-basic/`](samples/native-basic) — Native Mod 示例

每个示例都附带独立的 README，说明功能、安装步骤与用到的 OFCM 能力。

**社区 Mod 名录**：[`community-mods/`](community-mods/README.md) 收录社区发布的
Mod 列表与仓库地址。欢迎 Mod 作者提交 PR 收录你的作品——收录要求与条目格式见
名录 README。名录只做展示与索引，不代表维护者对安全性的背书。

## 文档

- [文档索引](docs/README.md)
- [架构](docs/ARCHITECTURE.md)
- [构建](docs/BUILD.md)
- [安装与运行](docs/INSTALL.md)
- [Mod 开发](docs/MOD_AUTHORING.md)
- [清单规范](docs/MOD_MANIFEST.md)
- [内容与聊天 API](docs/CONTENT_API.md)
- [Native ABI](docs/NATIVE_MOD_ABI.md)
- [客户端/服务端协议](docs/CONTENT_NEGOTIATION.md)
- [服务端 Overlay](docs/SERVER_OVERLAY.md)
- [Mod Manager](docs/MOD_MANAGER.md)
- [签名](docs/SIGNING.md)
- [安全边界](docs/SECURITY.md)

## 许可证

MIT。见 [LICENSE](LICENSE)。
