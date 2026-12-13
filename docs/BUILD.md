# 构建

## 前置条件

- Windows x64。
- .NET 10 SDK。注意不要误用 `C:\Program Files (x86)\dotnet\dotnet.exe`。
- 项目目标框架：`Rf4.Ofcm.Api` / `Rf4.Ofcm.Core` 多目标 `net6.0;net10.0`；BepInEx 适配层固定 `net6.0`；测试、CLI 和构建工具统一 `net10.0`。
- Go 1.27.3（SDK 签名工具与服务端 Overlay 验证需要）。
- 自有 RF4 客户端的 `GameAssembly.dll` 和匹配 metadata（仅生成 interop 时需要）。
- BepInEx `6.0.0-be.793+dbc82f0`。

仓库不提交游戏二进制、metadata、BepInEx、interop、数据库或构建产物。

## 无游戏依赖测试

```powershell
dotnet build .\client\tests\Rf4.Ofcm.Tests\Rf4.Ofcm.Tests.csproj -c Debug
dotnet run --project .\client\tests\Rf4.Ofcm.Tests\Rf4.Ofcm.Tests.csproj -c Debug --no-build
```

该路径覆盖 Manifest、依赖、内容、Native 解析、RPC、内容哈希、地图和 UI 解析等纯逻辑。

## 完整客户端构建

```powershell
.\client\scripts\fetch-bepinex.ps1
.\client\scripts\fetch-bepinex.ps1 -Destination .\client\.deps\bepinex-be793
$env:UnityInteropRoot = 'D:\path\to\interop-rf4-4.0.25034'
dotnet build .\client\OFCM.sln -c Debug
```

`UnityInteropRoot` 必须包含 `UnityEngine.CoreModule.dll`、`Il2Cppmscorlib.dll` 等与目标客户端匹配的 interop。没有匹配 interop 时，只能构建 API/Core/测试，不能构建 BepInEx 插件。

## 生成 interop

工具源码在 `client/tools/Rf4.Ofcm.InteropGen`：

```powershell
dotnet run --project .\client\tools\Rf4.Ofcm.InteropGen\Rf4.Ofcm.InteropGen.csproj -c Release -- `
  D:\Games\RF4\Game\GameAssembly.dll `
  D:\private\metadata\global-metadata.rebuilt.dat `
  .\client\.deps\unity-libs-2022.3.62 `
  .\client\.deps\interop-rf4-4.0.25034 `
  2022.3.62f3
```

生成物只用于本地构建，不要提交。

## 打包

在仓库根目录使用 Windows x64 PowerShell 7.2+、.NET 10 SDK。发行物默认写入 `artifacts/`，已有同名目录或 ZIP 时停止，可传 `-ArtifactName`。不要手动合并 CLI 的 net10.0 和插件的 net6.0 文件。

| 目标 | 维护者构建依赖 | 交付范围 |
|---|---|---|
| Client | 匹配的本机 interop、Python 3.11 x64 和 pip | BepInEx、三枚宿主 DLL、玩家 CLI、私有场景运行环境、默认配置。排除游戏与 interop |
| Sdk | Go 1.27.3，构建签名程序和静态检查程序 | net6.0 API 引用、模板、Native 示例、作者 CLI、资源工具和文档。无需游戏副本 |
| Staging | 同 Client | 从本地补充 interop，可选示例。只用于本机，禁止上传 |

```powershell
.\client\scripts\package.ps1 -Target Client -Python C:\Python311\python.exe
.\client\scripts\test-package.ps1 .\artifacts\OFCM-Client-win-x64-0.8.0.zip
.\client\scripts\package.ps1 -Target Sdk
.\client\scripts\test-package.ps1 .\artifacts\OFCM-Sdk-win-x64-0.8.0.zip
.\client\scripts\package.ps1 -Target Staging -IncludeSampleMod -Python C:\Python311\python.exe
```

Client 和 Staging 使用 `-UnityInteropRoot` 指定本机目录，默认读取 `client/.deps/interop-rf4-4.0.25034`。构建时校验 BepInEx 与嵌入式 Python 压缩包哈希，pip 按 `client/tools/native/requirements-win-x64.txt` 安装场景依赖。分发前检查第三方许可。每包包含相对路径和 SHA-256 清单 `ofcm-package.json`，用于核对构建内容，不能替代发行签名。

旧 `package-bepinex.ps1` 转发到 Staging，`-SkipInterop` 只跳过复制。只有本机 Staging 可显式使用 `-IncludeMetadata -MetadataSource <path>`。SDK 构建直接使用 Overlay 中的 ofcmmod、ofcmcontent 和 ofcmwire 源码，不需要完整模拟器。验证脚本会解压到临时目录并执行工具和模板，仅对自己构建的包使用。

## 服务端 Overlay

```powershell
.\server\overlay\apply.ps1 -Target D:\Code\rf4_server_simulator
.\server\overlay\verify.ps1
```

完整测试包含 `internal/gameserver`，可能需要数分钟。