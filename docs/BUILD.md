# 构建

## 前置条件

- Windows x64。
- .NET 10 SDK。注意不要误用 `C:\Program Files (x86)\dotnet\dotnet.exe`。
- 项目目标框架：`Rf4.Ofcm.Api` / `Rf4.Ofcm.Core` 多目标 `net6.0;net10.0`；BepInEx 适配层固定 `net6.0`；测试、CLI 和构建工具统一 `net10.0`。
- Go 1.27.3（仅服务端 Overlay 验证需要）。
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

```powershell
.\client\scripts\package-bepinex.ps1 `
  -Configuration Release `
  -UnityInteropRoot D:\path\to\interop-rf4-4.0.25034 `
  -IncludeSampleMod
```

默认产物：`artifacts/OFCM-BepInEx-win-x64-0.8.0/` 和同名 ZIP。打包脚本不会默认复制 metadata；只有显式使用 `-IncludeMetadata -MetadataSource <path>` 才会复制。

## 服务端 Overlay

```powershell
.\server\overlay\apply.ps1 -Target D:\Code\rf4_server_simulator
.\server\overlay\verify.ps1
```

完整测试包含 `internal/gameserver`，可能需要数分钟。