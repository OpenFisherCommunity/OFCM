# 安装与运行

**普通玩家请从 [RF4 Hub](https://github.com/OpenFisherCommunity/RF4_HUB) 选择存档和玩法。** 在换版本前备份进度，保留原来的纯净档。新版包的 ofcm-package.json 同时记录框架提交、对应的服务端提交和正式基线。相同的正式版本号可能对应不同提交，请按 Hub 的兼容检查结果安装。以下手工安装步骤供高级用户使用。


> 仅在一次性游戏副本、`rf4mock` 或单机模拟器中使用。不要连接官方服务器。

## 客户端

使用独立水域时，客户端、网关和游戏服务端要配套升级到支持 API 0.9 的版本。
保留完整的 `tools/ofcm/scene/`；首次进入时框架在本机生成可重建的场景缓存。
同一世界中只启用准备一起游玩的包，安装额外鱼包或物品包后，在服务端「投放管理中心」选择投放位置。

4.0.25034 的 GameAssembly.dll 应与 RF4-HUB 独立版 CN 和 Steam 构建 24915780 的参考摘要一致。doctor、prepare、native apply 和插件加载会检查本地文件。缺失或不匹配时请退出游戏，备份个人内容，通过原发行渠道修复。OFCM 不下载或替换游戏 DLL。已有原生补丁应先用对应版本的 native restore 恢复。代码型 Mod 仍需自行判断可信度。

1. 准备自有 RF4 `4.0.25034` 离线副本。使用支持自动获取组件的 Hub 时，选择 MOD 并确认下载即可。手动安装时，从同一 OFCM 正式版或预览版下载 `OFCM-Client-win-x64.zip` 和固定的 `ofcm-interop-win-x64-4.0.25034.zip`，按 `SHA256SUMS.txt` 校验。Client 自带 BepInEx、游戏插件和管理程序。仅开服或纯净游玩无需安装这两个包。
2. 首装将 Client ZIP 解压到游戏根目录。已有 BepInEx 时先确认版本匹配。升级前关闭游戏，使用旧管理程序恢复原生补丁，保留个人配置、`Mods` 和 `.ofcm`，单独替换插件和工具目录。不要覆盖已有的 `community.ofcm.loader.cfg`。
   从独立 ZIP 复制完整的 `BepInEx/interop/` 到该副本同名位置。使用预生成文件时，在 `BepInEx/config/BepInEx.cfg` 的 `[IL2CPP]` 节设置 `UpdateInteropAssemblies = false`，将 `UnityBaseLibrariesSource` 留空。Hub 会自动设置这两项。
3. 将可信 Mod 解压到 `Mods/OFCM/<id>/`，该目录应直接包含 `mod.json`。检查依赖与服务端要求。代码型 Mod 可在进程中执行任意代码。
4. 在游戏根目录用 PowerShell 执行以下步骤。仅限单机模拟器或 rf4mock。按本机设置调整区域参数。

```powershell
$env:RF4_OFCM_PRIVATE_SERVER_ONLY = '1'
$ofcm = '.\tools\ofcm\ofcm.exe'
& $ofcm doctor
if ($LASTEXITCODE) { throw '请检查安装环境和 Mod 依赖' }
& $ofcm prepare
if ($LASTEXITCODE) { throw '准备失败，请按提示处理后重试' }
.\rf4_x64.exe -region CN
```

`doctor` 检查关键文件、已安装 API 版本、开关和清单依赖，不验证游戏二进制版本。`prepare` 从同一配置读取 ModsDirectory 和 GameVersion，对全部启用的 Mod 统一规划文件和场景。旧事务与目标相同会复用，切换集合会先检查旧备份及目标，再恢复和应用。应用失败时请检查日志，旧组合不会自动重新启用。

```powershell
& $ofcm list .\Mods\OFCM
& $ofcm disable .\Mods\OFCM community.example.demo
& $ofcm prepare
# 如需重新启用，改用 enable，再运行 prepare
```

卸载前先禁用并成功执行 `prepare`，确认后再移走 Mod。自定义目录时把 list、enable、disable 的目录参数一并改为实际位置。不要手动清理 `.ofcm/native`。文件被外部修改或备份缺失时，先核对文件与备份，暂停启动。游戏内加载及协商见 `BepInEx/LogOutput.log`。

### 只读诊断

玩家在安装目录执行 `ofcm doctor` 可查看缺失的文件、配置问题和 Mod 加载顺序。环境管理工具也可从可信的独立 Client 工具目录调用它，检查另一个游戏副本。只在已确认的离线环境中设置上文的私服环境变量。

```powershell
$report = & $ofcm doctor --game-dir $gameRoot --runtime-only --json | ConvertFrom-Json
if ($LASTEXITCODE -ne 0) { $report.issues | Format-Table code,path,modId,message }
```

- `--runtime-only` 只跳过场景处理工具检查，适用于没有安装玩家工具的托管目录。私服开关、游戏文件、框架、interop、配置和 Mod 依赖仍须通过。
- `--json` 向标准输出写一份 JSON。退出码 0 表示通过，1 表示发现问题，2 表示参数错误。读取 `schema`（当前为 1）、`ok`、`apiVersion`、`supportedGameVersion`、`gameVersion`（配置值）和 `runtimeOnly`。无法读取配置时 `gameVersion` 为 null。
- `apiVersion` 是诊断工具支持的 API 版本。`installedApiVersion` 来自目标目录中 API DLL 的程序集元数据，无法读取时为 null。`framework.api.invalid` 表示无法识别该程序集，`framework.api.version` 表示版本与工具不一致。请用同一套 Client 包更新插件和工具。
- `mods` 包含清单数 `manifests`、禁用列表项数 `disabled` 和按加载顺序排列的 `order`（id、version）。未检查时为 null。诊断只读取清单和声明的内容文件，不执行 Mod 或写入游戏目录。
- `mods.content-conflict` 表示全局内容标识冲突，`mods.native-conflict` 表示多个声明占用同一原生文件或场景。查看消息中的 Mod ID 与资源名，停用冲突方之一后重新运行诊断。双方都启用时，OFCM 会阻止原生准备，并跳过冲突的 Mod 和依赖它们的 Mod。不同 Mod 目录中同名的私有资源文件允许共存。
- `issues[]` 中按 `code` 处理问题。`interop.missing`、`framework.missing`、`playerTools.missing` 等提供相对路径 `path`。`mods.dependency` 可按 `modId` 定位。配置和私服条件分别使用 `config.*` 和 `policy.acknowledgement`。展示 `message` 前请留意其中可能包含本机路径。

通过检查只说明必需文件存在、配置与声明兼容。游戏二进制版本、文件真实性和实际加载结果仍需另行确认。

## 客户端配置

`BepInEx/config/community.ofcm.loader.cfg`：

```ini
[General]
Enabled = true
ModsDirectory = Mods\OFCM
GameVersion = 4.0.25034
CompatibilityDirectory = .
CompatibilityManifest = ofcm-package.json
BackendBuildInfo = rf4ss-compatibility.json

[Diagnostics]
EnableLegacyGenericAssetLoaders = false

[Negotiation]
Enabled = true
HandshakeUrl = https://your-private-server.example/ofcm/v1/handshake
AuthToken =
TimeoutSeconds = 180
PollMilliseconds = 500
ServerCertificateSha256 =
AllowUntrustedServerCertificate = false
```

`HandshakeUrl` 没有默认生产地址。启用协商前必须明确配置自己的模拟器地址。Loopback 调试可使用自签名证书；远程地址应固定证书指纹，除非你明确接受风险。

启动时会从 `CompatibilityDirectory` 读取同一目录中的 `ofcm-package.json` 和 `rf4ss-compatibility.json`。两个路径都必须是相对路径，OFCM 不会扫描磁盘。清单、游戏版本、OFCM API、RF4SS Host API 或能力集不一致时，OFCM 会在扫描 Mod 前停止加载。

资源覆盖默认按需安装非泛型加载入口。没有覆盖或独立小地图时跳过拦截。独立场景、预览和场景挂件可直接从 Mod 包读取。
仅通过泛型加载器请求的鱼、钓具模型或纸地图可能回退到原版或缺失。旧泛型拦截仅供隔离环境诊断，
在启动或取竿时可能引发 CoreCLR 访问冲突。日常使用请保持 `EnableLegacyGenericAssetLoaders = false`。

## 服务端

服务端保持上游 `rf4_server_simulator` 自己的配置格式。OFCM 新增配置位于 gateway 下：

```yaml
gateway:
  ofcm:
    enabled: true
    required: true
    mods_directory: D:\Code\rf4_server_simulator\ofcm-mods
    required_content_hash: ""
    required_capabilities:
      - content.items
    handshake_ttl_hours: 24
    handshake_grace_sec: 5
    max_request_bytes: 4194304
    rpc_requests_per_minute: 120
    rpc_timeout_seconds: 5
```

使用新版 Hub 时选择「服务端增强」即可。Hub 下载预编译程序和匹配的资源，自动验证后安装。仅从源码构建时才需要在干净检出中[应用 Overlay](SERVER_OVERLAY.md)。

```powershell
.\server\overlay\apply.ps1 -Target D:\Code\rf4_server_simulator
```

启动 gateway 后，Web Manager 仅从 loopback 访问：

```text
https://127.0.0.1:<gateway-https-port>/ofcm/admin
```

## 验收顺序

1. 纯逻辑测试通过。
2. BepInEx 插件能加载，Mod 清单显示在日志中。
3. 内容哈希稳定。
4. 服务端 policy/handshake 成功。
5. 客户端背包和目录不再转圈，物品 numeric ID 绑定成功。
6. 玩家 A/B 对同一 numeric ID 的自定义内容互不串线。
7. 卸载 Mod 后未绑定玩家仍可走原版路径。

## 手动检查和恢复

旧名 `tools/ofcm/Rf4.Ofcm.Cli.exe` 仍可使用玩家命令。托管 Mod 调试及内容清单导出请使用 SDK。玩家包自带管理程序的运行环境及场景工具，无需系统 Python 或 .NET SDK。关闭游戏后从根目录操作。

```powershell
.\tools\ofcm\ofcm.exe native plan .\Mods\OFCM --game-dir .
.\tools\ofcm\ofcm.exe native verify --game-dir .
.\tools\ofcm\ofcm.exe native restore --game-dir .
```

`native verify` 检查已有事务，没有已安装事务时返回非零。`native restore` 恢复整个事务。一般切换使用 `prepare`，可处理禁用最后一个带文件补丁的 Mod 的情况。
