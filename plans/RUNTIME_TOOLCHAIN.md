# OFCM 运行时与工具链分层提案

**第一阶段已实现。** Client、Sdk、Staging 可独立构建，玩家 prepare 和作者 new、check、pack 已接入。外部项目可以逐步迁移到 SDK。调研基线为 OFCM `82389e5`、API `0.8.0`、RF4 `4.0.25034`。当前操作见[安装文档](../docs/INSTALL.md)和[作者文档](../docs/MOD_AUTHORING.md)。当前实现以[构建文档](../docs/BUILD.md)和 [SDK 说明](../docs/SDK.md)为准。下文保留目标与验收范围。

建议保留一个 OFCM 仓库，先把**安装、开发和发布**分开。玩家拿一个客户端包和选定的 Mod 成品。作者在自己的仓库使用版本化 SDK。服主使用集成了 OFCM 的模拟器和管理页。只有维护平台的人需要构建整个 OFCM。

## 与其他工具的分工

- OFCM 提供 Mod 运行、双端内容规则、补丁事务和作者 SDK。单包检查输出版本化 JSON，供外部工具和 CI 消费。
- 环境管理工具负责下载、版本选择、资料库、存档迁移、备份和组合界面。共享资源能否改写由环境管理工具判定。`requiresNativePreparation` 只表示清单声明了补丁需求，不代表环境允许原地写入。
- OFCL 负责登录、进程管理、启动和自身清单的部署。OFCM 不再规划独立启动器界面。集成方需避免让两套事务同时管理同一个目标文件。

## 1. 分层前的问题

| 现状 | 影响 | 验收目标 |
|---|---|---|
| [打包脚本](../client/scripts/package-bepinex.ps1)把插件、CLI 的整个构建目录、Native 头文件和示例放在一起，却没有复制场景工具。[CLI](../client/tools/Rf4.Ofcm.Cli/Program.cs)默认从源码相对路径找脚本 | 即使拿到 CLI，换台机器也可能无法装地图。仅看版本号无法判断包里有什么 | 从解压后的安装目录独立完成预检和恢复，在任意工作目录都可调用 |
| 外部地图项目的 `launch.ps1`、`restore.ps1` 依赖 OFCM 工程，启动还指定本地 Python 环境 | 每张地图各带一套启动逻辑，却要共同修改同一客户端 | 全部已启用 Mod 共用一次启动前计划和一份恢复记录 |
| `FishingWorkshop-Ofcm-Mods` 的 FishHud 和 Factory 工程引用本机 `Rf4.Ofcm.Api.csproj`，构建脚本传入 `OfcmRoot` | 作者需要复刻平台维护者的工作区 | 不拉 OFCM 源码也能编译、打包和安装，Mod 包里没有宿主 DLL |

## 2. 谁拿什么包

| 交付物（建议名） | 使用者 | 包含 | 不随包提供 |
|---|---|---|---|
| **OFCM-Client-win-x64** | 玩家、联调中的作者 | 游戏内宿主、游戏外管理程序、场景合并组件、默认配置模板和离线使用说明 | SDK、编译器、示例 Mod、签名工具、服务端 |
| **OFCM-SDK** | Mod 作者 | API 引用程序集和 XML 文档、Native 头文件、清单与协议规范、模板、作者 CLI、Bundle 工具、签名工具 | 游戏目录、Core 开发引用、完整模拟器、平台构建环境 |
| **集成 OFCM 的模拟器实例** | 服主 | 匹配的 gateway、gameserver、管理页及运行所需的上游组件 | 客户端插件、作者 SDK、私钥 |
| **每个 Mod 的成品** | 玩家或服主 | `mod.json`、声明的内容、入口、私有依赖、运行时辅助程序和共享契约 | OFCM 宿主、源码工程、构建脚本、开发机配置 |

第三行描述部署结果。沿用[服务端 Overlay](../docs/SERVER_OVERLAY.md)的分发边界，OFCM 仓库只交付补丁和独立模块。现阶段由集成者在自己的锁定 checkout 上构建，自己搭服也可能兼任集成者。作者只在需要实际联调时安装对应运行环境。

### 客户端默认清单

| 位置或文件 | 归属与处理 |
|---|---|
| `winhttp.dll`、`doorstop_config.ini`、`dotnet/`、`BepInEx/core/` | BepInEx 引导和配套运行环境。按锁定版本整体管理，含其 Harmony、Il2CppInterop 等依赖。已有安装先检查兼容性，避免覆盖其他插件 |
| `BepInEx/interop/`、必要的 Unity 依赖 | 与客户端匹配的本地运行前提。公共包排除游戏衍生文件。私有 staging 可引用本地生成物。缺失时明确提示缺少哪一版环境，交给集成者补齐 |
| `BepInEx/plugins/OFCM/Rf4.Ofcm.BepInEx.dll` | net6.0 游戏入口，负责 Unity 和 BepInEx 适配 |
| 同目录 `Rf4.Ofcm.Core.dll` | net6.0 宿主实现，负责发现、依赖、加载、内容和会话。平台内部使用 |
| 同目录 `Rf4.Ofcm.Api.dll` | net6.0 共享契约，由宿主提供。SDK 另发同版本编译引用，作者不复制到 Mod |
| `BepInEx/config/community.ofcm.loader.cfg`、`Mods/OFCM/` | 首装初始化。升级保留配置、Mod、禁用列表和用户数据。空目录也能启动 |
| `tools/ofcm/ofcm.exe` 及私有依赖 | 玩家管理程序，默认随包。基于现有 net10.0 CLI 做 win-x64 自包含发布，独立于游戏 CLR。其 Api/Core 和 .NET 文件留在工具目录 |
| `tools/ofcm/scene/` | 首版建议随完整客户端交付，按需调用。封装场景脚本、私有 Python 和锁定的 UnityPy，发布前核对依赖许可与体积。只供管理程序使用 |
| 游戏根目录 `.ofcm/native/` | 运行时生成的基线、场景绑定、事务和备份。升级保留，卸载前先恢复，绝不放进发布包 |

**公开包和本机 staging 分开验证。** 两者均不得带 `GameAssembly.dll`、私钥或个人配置。公开包另排除 metadata、interop 和游戏资源。当前 `-SkipInterop` 只跳过复制，构建插件仍需匹配引用。没有验证本地 interop 的准备流程前，公开包应列明前提，不能承诺原版目录解压即用。

### 怎样判断某个 EXE 或脚本归谁

看它在谁的机器上、哪个阶段被调用。文件扩展名和 `tools/` 目录都不能单独决定归属。

| 调用时机 | 例子 | 由谁交付 |
|---|---|---|
| 启动前合并多张地图 | [ofcm_native_scene.py](../client/tools/native/README.md) | 客户端管理程序。声明式地图可为 `declarative`，并声明 `client.native.managedScenes` |
| 游戏中启动 HUD 或执行工厂命令 | Workshop 的 `fishhud.exe`、Factory 的 Python 脚本与目录数据库依赖 | 对应 Mod。作者封装或明确声明外部依赖与配置，不能借用 OFCM 私有 Python。缺依赖只影响相关功能 |
| 构建资产、生成声明、签名 | [ofcm_bundle.py](../client/tools/bundle/README.md)、`ofcm-sign`、各 Mod 的导入和转换脚本 | 通用工具归 SDK，专用脚本留在 Mod 仓库。签名程序由集成构建产出，私钥留在作者机器 |
| 适配新游戏版本、做平台发布 | `Rf4.Ofcm.InteropGen`、`fetch-bepinex.ps1`、打包与验证脚本、Overlay 的 `apply.ps1` 和 `verify.ps1` | 平台维护者或集成者。测试工程和 sidecar 示例也不参与默认启动 |

## 3. 玩家从安装到卸载

1. **准备一次。** 在自有离线副本检查游戏版本、BepInEx 和 interop，安装客户端包。只在确认使用单机模拟器或 rf4mock 后设置 `RF4_OFCM_PRIVATE_SERVER_ONLY=1`。需要协商时显式配置模拟器地址。启动器按计划传入匹配的区域参数，例如 `-region CN`。
2. **安装成品。** 一个 Mod 一个目录，默认是 `Mods/OFCM/<id>/mod.json`。先支持解压和扫描，后续再做客户端 ZIP 安装。服务端内容交给服主处理。客户端看日志和管理程序，服务端才使用 [Web Manager](../docs/MOD_MANAGER.md)。
3. **预检启用集合。** 管理程序和插件使用同一配置目录、禁用列表、版本及依赖规则。先列出缺失依赖和冲突，例如地图缺少 `community.rf4workshop.vehicles` 时直接报告 ID。启停写 `.ofcm-disabled`，保留作者清单与签名，并显示最终有效状态。
4. **按声明准备。** 无文件或场景变更且无旧事务时直接启动。`client.runtime=native` 只说明有原生代码入口。是否需要准备看 `client.native` 的文件和场景声明。普通 copy/QDP 由 C# 处理，仅 `managedScenes` 需要 [场景合并](../client/src/Rf4.Ofcm.Core/NativeSceneMergeService.cs)。
5. **切换或卸载。** 关闭游戏，检查旧事务。目标集合变化时先核验并恢复旧事务，再对全部剩余 Mod 重新规划、应用和校验。即使最后一张地图已禁用，也要处理旧事务。文件被外部改动、恢复失败或准备失败时停止启动并保留备份。确认恢复后再删 Mod。

### 管理程序和作者 CLI 的边界

| 入口 | 功能与限制 |
|---|---|
| 玩家 `ofcm.exe` | 保留 `list`、`enable`、`disable`、`validate` 和 `native plan/apply/verify/restore`。新增 `doctor` 检查环境，`prepare` 串起上面的事务流程。日常界面只显示检查、启停、准备、恢复和日志 |
| 作者 `ofcm-dev` | 复用静态校验，保留 `manifest` 和 `run`。新增 `new`、`pack`，提供 Bundle 与签名工具入口。只对可信本地工程显式执行代码 |
| 过渡期 `Rf4.Ofcm.Cli.exe` | 保留旧路径和参数的兼容入口，转交对应功能。作者命令缺 SDK 时提示安装。自有脚本迁移完成后再公告退役 |

现有 [CLI](../client/tools/Rf4.Ofcm.Cli/Program.cs) 的 `validate` 主要做清单和依赖解析。`manifest` 与 `run` 会加载宿主、可能执行 Mod 代码，安装预检不能调用它们。打包时的静态检查另覆盖引用文件、哈希、重复文件、宿主 DLL 混入和跨端契约。动态联调单列，不把静态通过显示成游戏加载成功。

## 4. 作者只维护自己的 Mod

| 需求 | 写哪些文件 | 开发依赖 |
|---|---|---|
| 声明式物品、商店、地图 | `mod.json`、`client/content/`、`server/content/`、资源和 `shared/` | 清单规范、校验与打包工具。无需 C# 工程。涉及地图时声明场景源，交给平台统一分配索引 |
| C# 行为 | 自己的 net6.0 工程，入口实现 `IRf4Mod` 或继承 `Rf4ModBase` | SDK 的 `ref/net6.0/Rf4.Ofcm.Api.dll`，设置 `Private=false`。按需引用 Harmony 等环境依赖，排除运行时复制 |
| Native 行为 | 自己的原生工程和 `client.nativeEntry` | [Native ABI](../docs/NATIVE_MOD_ABI.md) 及 `ofcm_native_api.h`，发布自己的 DLL 与私有库 |
| 服务端内容或独立逻辑 | 内容可用 `server.runtime=none`，需要进程时提供 `server.entry` 及其依赖 | 共享契约、sidecar 协议和示例。无需引用模拟器内部 Go 包 |

SDK 首版用 ZIP，模板通过 `OfcmSdkRoot` 找引用。项目锁定 SDK 版本，CI 从同一发行物还原。平台仓库内部示例可保留工程引用，导出的模板必须改用 SDK 引用。[加载器](../client/src/Rf4.Ofcm.Core/ModAssemblyLoadContext.cs)显式共享 `IRf4Mod` 所在程序集，Core 和适配器不作为公共 API。

推荐作者流水线为 **编译或生成资源 → 按清单收集成品 → 静态校验 → 在独立副本联调 → 对最终目录签名 → 压缩并复验**。第一版保留单包 `mod.json + client/ + server/ + shared/`，按实际需要包含各段。先保持现有签名、内容哈希和双端契约，避免直接删掉另一端文件。大地图应单独检查管理页的 ZIP 限制，走受支持的目录部署或资源分发路径。

## 5. 代码归属与落地顺序

先按产物拆构建入口，暂不批量搬目录。游戏插件和两个 CLI 共用 Api/Core 的规则。游戏内加载、内容注册和会话由宿主负责，启动前写游戏文件由管理程序负责。待行为测试覆盖后，再将补丁事务和场景工具调用从 Core 拆到独立项目，共享声明模型和只读状态仍留在公共实现中。

| 顺序 | 改动范围 | 合并前验证 |
|---|---|---|
| 1 · 固定产物 | 在 `client/scripts/` 分出客户端、SDK、本机 staging 三个打包目标。按清单收集，CLI 用独立 publish 输出。发布清单记录组件版本、目标框架、游戏版本、API、ABI 和文件哈希 | 检查最终 ZIP。默认客户端有三个宿主 DLL，无 SDK、样例、测试、缓存和私有数据。检测工具缺件及不同框架文件相互覆盖 |
| 2 · 消除玩家源码依赖 | 从 `client/tools/Rf4.Ofcm.Cli` 提取管理入口，封装场景组件，相对安装位置寻址。迁移外部地图项目的启动和恢复脚本为兼容包装 | 无源码、无系统 Python、无 .NET SDK 的匹配客户端上，分别测空目录、普通 Mod、QDP、单图、双图、禁用最后一图、重复准备与恢复。缺依赖和基线不符均不启动 |
| 3 · 消除作者源码依赖 | 发布 SDK、模板、作者命令和签名工具。迁移 Workshop 的两个工程、构建脚本及私有辅助依赖 | 仅用 SDK 和对应编译器构建外部样例、FishHud 和 Factory。检查成品后在离线副本联调 HUD 和工厂命令。普通 Mod 不依赖这两者 |
| 4 · 接入部署和启动器 | 集成者从 Overlay 的 `cmd/ofcm-gateway`、`cmd/ofcm-gameserver` 构建匹配进程。沿用 OFCL 通过二进制协作的方式，明确映射到其预期的 `gateway.exe`、`gameserver.exe`。可选接入 `prepare` 的退出码与结构化结果 | 不接 OFCL 也能独立使用。接入后预检失败阻止启动，管理页能安装、禁用、恢复，双端协商通过。更新与回退保留配置、信任库、绑定和备份 |

平台发布版本与 API、Native ABI、游戏基线和 [Overlay 锁定提交](../server/overlay/upstream.lock.json) 分开记录。第一阶段沿用现有兼容规则，复用 [DependencyResolver](../client/src/Rf4.Ofcm.Core/DependencyResolver.cs)，额外显示服务端配置的版本限制。公开 CI 用合成样例检查包和失败路径，依赖真实游戏资源的测试在私有环境执行。

**首个里程碑**是让作者交付一张地图后，玩家拿着已准备好的客户端和 Mod 成品就能安装、切换和恢复，全程不需要知道 OFCM 仓库放在哪里。后续通过命令和文件契约接入现有环境管理工具。
