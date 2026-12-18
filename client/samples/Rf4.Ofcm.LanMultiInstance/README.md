# Steam版RF4多开

适用于 Windows x64、RF4 4.0.25034（已核对 Steam 构建 24915780 的启动配置）、OFCM Client 0.9.0 和 PowerShell 7.2+。只在已配置本机或局域网模拟器的离线客户端使用。服务端无需安装此包。

## 每次启动一个窗口

1. 退出所有 RF4 进程。将发布包解压到游戏目录下的 `Mods\OFCM\community.ofcm.lan-multi-instance\`，确保该目录直接包含 `mod.json`、DLL 和 `client\native\multi-instance.qdp`。
2. 确认模拟器已启动，游戏 API 域名已指向本机或内网。双击 Mod 目录中的 `Start-Steam-RF4.cmd`，默认打开一个 CN 区 960×540 窗口。保留第一个窗口，再双击一次就会新增第二个，第三次同理。
3. 分别使用不同的模拟器测试账号登录。窗口标题包含实例号和进程号。切换窗口时，Mod 会尝试让 Unity 在后台继续运行。通过脚本启动的 Unity 日志分别写到游戏目录下的 `.ofcm\lan-logs\`。

首次准备完成后，也可重复运行 `rf4_x64.exe -region CN`，每次只开一个窗口。直接双击 EXE 需要客户端本身能在无参数时确定区服。多开补丁只负责移除单实例限制。游戏运行期间，脚本只验证现有补丁，不重新准备文件。

在 Mod 目录打开 PowerShell 可调整分辨率和区域。`-Count` 表示本次新增的窗口数，默认值为 1。仅在显式指定大于 1 的数量时才会批量启动。

```powershell
.\Start-Steam-RF4.ps1 -Width 960 -Height 540 -Region CN
```

脚本不启动模拟器，不配置网络，不读取账号或修改登录凭据。多个进程仍会使用同一 Windows 用户下的 RF4 设置和登录缓存。不要依赖自动登录来区分玩家。若服务端限制同账号并发，请用不同账号。仅需检查和准备时加 `-PrepareOnly`。

## 使用另一份现有离线客户端

在已安装本 Mod 的目录执行以下命令，可用本机 OFCM 工具为指定目录单独应用启动补丁，再直接运行该目录的 `rf4_x64.exe`。这会在目标目录的 `.ofcm\native\` 保留备份，直到执行还原。若目标目录已有其他原生补丁，请按上面的标准方式在该目录统一管理。

```powershell
.\Start-Steam-RF4.ps1 -GameDir 'D:\RF4-Test'
# 所有 RF4 进程退出后还原
.\Start-Steam-RF4.ps1 -GameDir 'D:\RF4-Test' -Restore
```

外部目录模式只应用本包的启动补丁。若目标客户端没有加载 OFCM 和本 Mod 的 DLL，仍可使用独立日志，但没有标题编号和后台运行设置。脚本不通过 Steam 启动，不修改 Steam、游戏 EXE、DLL 或认证逻辑。检测到 Steam API 组件或游戏 API 解析到公网时，脚本停止启动。

## 标准安装的还原

退出所有 RF4 进程，在游戏根目录执行下列命令，成功后可移走 Mod 目录。重新启用时将 `disable` 换为 `enable`，再执行 `prepare`。

```powershell
$env:RF4_OFCM_PRIVATE_SERVER_ONLY = '1'
.\tools\ofcm\ofcm.exe disable .\Mods\OFCM community.ofcm.lan-multi-instance
if ($LASTEXITCODE) { throw '禁用失败' }
.\tools\ofcm\ofcm.exe prepare
```

## 原理与构建

Unity 在托管 Mod 加载之前读取 `rf4_x64_Data/boot.config`。OFCM 的 `client.native.files` 先校验原文件哈希，再用 QDP1 的两条 COPY 指令拼接原文件的字节区间 `[0,120)` 和 `[137,181)`，恰好略过 `single-instance=` 及换行。补丁不包含游戏原文。其他版本或已被修改的配置不会匹配，不能直接套用。请保留 OFCM 的还原记录。

从仓库根目录构建。将输出目录中的文件放入上述 Mod 目录，保留相对路径。

```powershell
dotnet build .\client\samples\Rf4.Ofcm.LanMultiInstance -c Release
```

可用 `client/scripts/test-lan-multi-instance.ps1` 在临时目录检查补丁、重复应用、还原和错误基线拒绝。测试只读取指定的原始客户端，不启动游戏。
