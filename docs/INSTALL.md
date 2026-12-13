# 安装与运行

> 仅在一次性游戏副本、`rf4mock` 或单机模拟器中使用。不要连接官方服务器。

## 客户端

1. 准备自有 RF4 `4.0.25034` 离线副本和匹配的本地 `BepInEx/interop/`。Client 包含 BepInEx 引导、游戏插件和独立管理程序，不含游戏文件、metadata 或 interop。缺少这些前提时联系环境维护者。
2. 首装将 Client ZIP 解压到游戏根目录。已有 BepInEx 时先确认版本匹配。升级前关闭游戏，使用旧管理程序恢复原生补丁，保留个人配置、`Mods` 和 `.ofcm`，单独替换插件和工具目录。不要覆盖已有的 `community.ofcm.loader.cfg`。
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

`doctor` 检查关键文件是否存在、开关和清单依赖，不验证游戏二进制版本。`prepare` 从同一配置读取 ModsDirectory 和 GameVersion，对全部启用的 Mod 统一规划文件和场景。旧事务与目标相同会复用，切换集合会先检查旧备份及目标，再恢复和应用。应用失败时请检查日志，旧组合不会自动重新启用。

```powershell
& $ofcm list .\Mods\OFCM
& $ofcm disable .\Mods\OFCM community.example.demo
& $ofcm prepare
# 如需重新启用，改用 enable，再运行 prepare
```

卸载前先禁用并成功执行 `prepare`，确认后再移走 Mod。自定义目录时把 list、enable、disable 的目录参数一并改为实际位置。不要手动清理 `.ofcm/native`。文件被外部修改或备份缺失时，先核对文件与备份，暂停启动。游戏内加载及协商见 `BepInEx/LogOutput.log`。

## 客户端配置

`BepInEx/config/community.ofcm.loader.cfg`：

```ini
[General]
Enabled = true
ModsDirectory = Mods\OFCM
GameVersion = 4.0.25034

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

应用 Overlay：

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
