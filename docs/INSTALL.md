# 安装与运行

> 仅在一次性游戏副本、`rf4mock` 或单机模拟器中使用。不要连接官方服务器。

## 客户端

1. 准备与 RF4 `4.0.25034` 匹配的 BepInEx 6 IL2CPP 客户端副本。
2. 使用 `package-bepinex.ps1` 生成 staging 包，或手动复制以下内容：
   - `BepInEx/plugins/OFCM/`
   - `BepInEx/interop/`
   - `BepInEx/config/community.ofcm.loader.cfg`
   - `Mods/OFCM/`
3. 在启动游戏前设置模拟器确认变量：

```powershell
$env:RF4_OFCM_PRIVATE_SERVER_ONLY = '1'
.\RF4.exe
```

4. 检查 `BepInEx/LogOutput.log` 中的 OFCM 加载、Manifest、内容哈希和握手状态。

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

## Native scene patches

Native scene mods are installed before `rf4_x64.exe` starts. The OFCM CLI is included
in the staging package under `tools\ofcm` and requires the .NET 10 runtime:

```text
Rf4.Ofcm.Cli.exe native plan    <mods-dir> --game-dir <game-dir>
Rf4.Ofcm.Cli.exe native apply   <mods-dir> --game-dir <game-dir>
Rf4.Ofcm.Cli.exe native verify  --game-dir <game-dir>
Rf4.Ofcm.Cli.exe native restore --game-dir <game-dir>
```

The game must be closed during `apply` and `restore`. Native patches use
`baseSha256`, `targetSha256`, a game-local backup transaction and a global scene/file
ownership check. Always launch the client with the required region, for example:

```powershell
$env:RF4_OFCM_PRIVATE_SERVER_ONLY = '1'
.\rf4_x64.exe -region CN
```
