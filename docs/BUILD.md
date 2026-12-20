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

`UnityInteropRoot` 必须包含与目标客户端匹配的 interop，包括音频、UI 和文字模块。完整列表见 [runtime-requirements.json](../client/tools/Rf4.Ofcm.Cli/runtime-requirements.json)。无游戏文件的公开构建可使用下文的 `-CompileContracts`。实际游玩仍需匹配的本地 interop。

## 生成 interop

### 生成可分发的 interop 包

维护者可以在获得相应游戏文件再分发授权后，使用独立目标生成只包含白名单程序集的包。该目标不会读取或复制 `global-metadata.dat`、`GameAssembly.dll`、`rf4_x64_Data` 或 Unity 基础库：

```powershell
$env:UnityInteropRoot = 'D:\path\to\interop-rf4-4.0.25034'
.\client\scripts\package.ps1 -Target Interop -UnityInteropRoot $env:UnityInteropRoot
.\client\scripts\test-interop-package.ps1 .\artifacts\ofcm-interop-win-x64-4.0.25034.zip
```

包内的 `ofcm-interop.json` 固定游戏版本、Unity/BepInEx 版本、程序集清单及逐文件 SHA-256。`runtime-requirements.json` 记录 13 个直接引用和包含传递依赖的 57 个运行程序集。打包器只复制清单中的 DLL。验证脚本逐个读取 PE 元数据，检查名称和引用，另外三个依赖由 Client 提供。客户端清单与 `doctor` 使用同一份运行清单。升级目标游戏时需重新检查依赖和再分发范围。

预览和正式发布都使用同一份已审核的 ZIP，不需要给 CI 提供游戏目录。维护者应使用完整的 Unity 基础库生成程序集，运行 `test-interop-rejections.ps1 <ZIP>`，再分别用解压后的程序集和 `-CompileContracts` 构建插件并核对结果。仅通过文件清单检查不足以确认 Unity 接口完整。

固定资源的契约保存在 [interop-resources.json](../scripts/interop-resources.json)。资源发布为独立的稳定 Release `interop-4.0.25034`，附件名为 `ofcm-interop-win-x64-4.0.25034.zip`。更换内容时必须建立新的游戏版本资源 Release 并更新契约，不能覆盖既有附件。正式版和预览版发布任务都会读取该 Release，检查游戏版本、大小、远端摘要并下载后再次验算，然后把同一份 ZIP 写入对应 Release 的 `SHA256SUMS.txt`。校验失败会阻止发布。

工具源码在 `client/tools/Rf4.Ofcm.InteropGen`：

```powershell
dotnet run --project .\client\tools\Rf4.Ofcm.InteropGen\Rf4.Ofcm.InteropGen.csproj -c Release -- `
  D:\Games\RF4\Game\GameAssembly.dll `
  D:\private\metadata\global-metadata.rebuilt.dat `
  .\client\.deps\unity-libs-2022.3.62 `
  .\client\.deps\interop-rf4-4.0.25034 `
  2022.3.62f3
```

原始生成目录只用于本地构建。不要提交生成物，分发时使用上面的独立打包与验收流程。

## 自动发布

[发行工作流](../.github/workflows/release.yml) 在 Windows x64 上构建 Client、Sdk、ServerOverlay、预编译增强服务端及 `ofcm-compatibility.json`，生成 `SHA256SUMS.txt`。PR 会试构建并运行发布逻辑测试，没有发布权限。客户端、服务端 Overlay 和发行包检查全部通过后，发布任务才获得写入权限。

- 合入 `main` 自动创建 `preview-<提交前12位>` 预发布，也可以在 Actions 选中 `main` 手动重跑。过期提交会跳过。自动预发布上传、核对并公开后，按发布时间仅保留最新一条公开预发布。手动在 GitHub 页面发布预览版时也会执行清理，附件需自行提供。正式版与草稿均保留。仅自动创建的旧预览标签会一起清理。
- 推送 `v主版本.次版本.补丁版本` 标签自动发布正式版。也支持从 GitHub Releases 页面发布该格式的正式标签并补传附件。标签代表 OFCM 发行版本，与 API 版本、游戏版本和上游模拟器版本独立。已发布的同名文件不会被覆盖。
- 新建发行先暂存为草稿，逐个核对远端文件大小和 SHA-256。若上传中断，修复原因后重跑同一个工作流。只有自动化自己创建的同一提交的草稿可被重用。

预览发布只解析一次 RF4SS 主线提交，测试和打包使用同一提交。正式标签使用 [upstream.lock.json](../server/overlay/upstream.lock.json) 中明确验证的基线。无需为上游普通修复逐次更新锁文件。发布清单记录实际编译的两个提交、Host 契约、静态资源和文件摘要。若要复现某次预览，请检出该次 OFCM 提交并给构建脚本传入 `-UpstreamCommit <发布清单中的 upstream.commit>`。仅构建服务端时使用 `./scripts/build-server.ps1 -Output artifacts/server -Commit <完整提交>`。

在干净的源码 checkout 中使用下列命令本地验收，输出在 `artifacts/release/`，不会上传。

```powershell
node --test scripts/publish-release.test.cjs
.\scripts\build-release.ps1 -Python 'C:\Python311\python.exe'
```

公开 Client 构建使用 `-CompileContracts`，从 `client/compile-contracts` 的最小接口声明生成仅用于编译的引用程序集。这些文件和私有 interop 均不会打包。若插件新增 Unity 接口，请同步维护声明，并在同一提交、SDK 版本和配置下分别用本机 interop 与 `-CompileContracts` 打包，比较 `BepInEx/plugins/OFCM` 下三个 DLL 的 SHA-256。签名、继承关系或枚举值变化都需要复核。Staging 仍使用真实本机引用。

## 打包

在仓库根目录使用 Windows x64 PowerShell 7.2+、.NET 10 SDK。发行物默认写入 `artifacts/`，已有同名目录或 ZIP 时停止，可传 `-ArtifactName`。不要手动合并 CLI 的 net10.0 和插件的 net6.0 文件。

| 目标 | 维护者构建依赖 | 交付范围 |
|---|---|---|
| Client | 本机 interop 或 `-CompileContracts`、Python 3.11 x64 和 pip | BepInEx、三枚宿主 DLL、玩家 CLI、私有场景运行环境、默认配置。排除游戏与 interop |
| Sdk | Go 1.27.3，构建签名程序和静态检查程序 | net6.0 API 引用、`build/Ofcm.Mod.props`、模板、Native 示例、作者 CLI、资源工具和文档。无需游戏副本 |
| Interop | 已审核的本地生成目录 | 对应游戏、Unity 和 BepInEx 的独立运行程序集、许可和逐文件清单 |
| Staging | 同 Client | 从本地补充 interop，可选示例。只用于本机，禁止上传 |

```powershell
.\client\scripts\package.ps1 -Target Client -Python C:\Python311\python.exe
.\client\scripts\test-package.ps1 .\artifacts\OFCM-Client-win-x64-0.9.0.zip
.\client\scripts\package.ps1 -Target Sdk
.\client\scripts\test-package.ps1 .\artifacts\OFCM-Sdk-win-x64-0.9.0.zip
.\client\scripts\package.ps1 -Target Staging -IncludeSampleMod -Python C:\Python311\python.exe
```

Client 和 Staging 使用 `-UnityInteropRoot` 指定本机目录，默认读取 `client/.deps/interop-rf4-4.0.25034`。构建时校验 BepInEx 与嵌入式 Python 压缩包哈希，pip 按 `client/tools/native/requirements-win-x64.txt` 安装场景依赖。分发前检查第三方许可。每包包含相对路径和 SHA-256 清单 `ofcm-package.json`，用于核对构建内容，不能替代发行签名。

旧 `package-bepinex.ps1` 转发到 Staging，`-SkipInterop` 只跳过复制。只有本机 Staging 可显式使用 `-IncludeMetadata -MetadataSource <path>`。SDK 构建直接使用 Overlay 中的 ofcmmod、ofcmcontent 和 ofcmwire 源码，不需要完整模拟器。验证脚本会解压到临时目录并执行工具和模板，仅对自己构建的包使用。

### 环境管理工具如何读取分发包

根目录的 `ofcm-package.json` 保持 `schema: 1`。先按 `target` 选择用途，再核对 `platform`、`gameVersion` 和 `apiVersion`。不要用 ZIP 名称或是否含 API DLL 来判断包类型。

- `Sdk` 仅供开发者使用，所有文件的 `component` 均为 `sdk`，没有 `framework` 对象。
- `Client` 和 `Staging` 提供 `framework` 对象。`schema` 为 1，`bepInExVersion` 和 `unityVersion` 标明目标环境。`interop: "local"` 表示必须另备与本机游戏对应的互操作组件，适用于 Client 和跳过 interop 的 Staging。`interop: "bundled"` 仅用于包含这些组件的本地 Staging。
- `framework.features` 自 0.9 起列出当前客户端提供的功能版本，直接取自打包时的 `validate --json`。安装器可离线读取；服务端能力仍要按配套版本核对。提供 `map.primary@1` 时需要连同 `tools/ofcm/scene/` 目录一起部署，并核对其中每个文件的清单摘要。
- `framework.requiredInterop` 列出 `BepInEx/interop/` 下必需的 DLL 文件名。打包脚本与玩家 `doctor` 共用 `client/tools/Rf4.Ofcm.Cli/runtime-requirements.json`。读取旧包时该字段可缺省。消费者应保留自身最低要求，仅接受单个 DLL 文件名。
- `files[]` 覆盖清单以外的每个文件。`path` 是以正斜线分隔的相对路径，`bytes` 是未压缩字节数，`sha256` 是文件内容的小写十六进制摘要。`component` 的含义见下表。

| component | 内容 |
|---|---|
| `framework` | Doorstop 引导文件、BepInEx/core、dotnet、OFCM 三个宿主程序集 |
| `interop` | BepInEx/interop 和可选的 BepInEx/unity-libs |
| `configuration` | BepInEx/config 默认配置 |
| `playerTools` | tools/ofcm 下的玩家 CLI 和场景处理环境 |
| `mods`、`metadata` | 本地 Staging 可选内容，须单独处理 |
| `documentation` | 客户端说明、许可和变更记录 |

只收录框架时，使用管理器自身的路径白名单，按清单核对所选文件的分类、大小和摘要。拒绝重复路径、越界路径、未声明的框架文件和缺失项。仅在 `local` 模式下单独验证本地补充的互操作组件。清单不授予复制或执行权限，也无法证明本地文件与游戏匹配。

早期包仅提供路径和摘要，没有 `framework`、`component` 和 `bytes`。兼容旧包时可按已知目录识别组件并继续核对摘要。遇到无法识别的新版本或损坏的清单时，应停止导入并明确提示。

## 服务端 Overlay

```powershell
.\server\overlay\apply.ps1 -Target D:\Code\rf4_server_simulator
.\server\overlay\verify.ps1
```

完整测试包含 `internal/gameserver`，可能需要数分钟。
