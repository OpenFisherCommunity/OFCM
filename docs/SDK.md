# OFCM SDK（Windows x64）

使用 PowerShell 7，在空工作目录运行下面的命令。将第一行改为解压后的 SDK 根目录，保留 `bin/internal` 和 `templates` 的相对位置。

```powershell
$sdk = 'D:\Tools\OFCM-SDK'
$dev = Join-Path $sdk 'bin\ofcm-dev.exe'
```

## 只写内容，创建双端声明式 Mod

无需编译器或游戏副本。模板将 `shared/content.json` 同时声明为客户端内容、服务端内容和共享契约。示例条目用于验证注册和哈希，不会生成可购买的物品。

```powershell
& $dev new community.example.catalog .\Catalog --template declarative
& $dev check .\Catalog --json
if ($LASTEXITCODE) { throw '请修正上方报告的错误' }
& $dev pack .\Catalog .\Catalog.zip
```

在 `shared/content.json` 编辑条目，ID 保持以 `community.example.catalog.` 开头。服务端独有的平衡参数应单独放到 `server/`，在 `server.contentFiles` 中声明。修改内容后重新检查，再输出到新的 ZIP 路径。

## 编写 C# 逻辑，创建托管 Mod

安装 .NET 10 SDK x64。无需克隆 OFCM 或安装游戏。`new` 默认使用 `managed` 模板。将自己的逻辑写入 `Starter.cs`，再用 `build` 生成可分发的 ZIP。

建议在独立工作目录创建项目。构建从工程所在目录启动，会遵循该目录及其上级的 `global.json`。若提示找不到兼容 SDK，请核对该文件锁定的版本与 `dotnet --list-sdks` 的输出。

```powershell
& $dev new community.example.demo .\Demo
if ($LASTEXITCODE) { throw '创建项目失败' }
& $dev build .\Demo .\Demo.zip
if ($LASTEXITCODE) { throw '构建或检查失败' }
```

**仅对可信工程执行 build。** MSBuild 会运行项目定义的构建任务。目录中有多个工程时请明确指定 `Demo\Starter.csproj`。工具自动向子进程提供当前 SDK 路径，将 Release/net6.0 输出写到新的临时目录并检查、打包。已存在的 ZIP 不会被覆盖。辅助文件应在工程中声明 `CopyToOutputDirectory`，例如 `<None Update="content\**\*" CopyToOutputDirectory="PreserveNewest" />`。

需要手动整理文件或签名时，可设置 `$env:OFCM_SDK_ROOT = $sdk`，运行 `dotnet build .\Demo\Starter.csproj -c Release`，从 `Demo\bin\Release\net6.0` 整理出成品目录，再使用 `check`、签名工具和 `pack`。

将成品 ZIP 解压到离线副本的 `Mods/OFCM/community.example.demo/`。Native 示例位于 `samples/native-basic`，头文件位于 `sdk/native/include`。

## 将已有 C# 工程迁移到 SDK

使用含 `build/Ofcm.Mod.props` 的完整 SDK。移除指向 OFCM 源码的 `ProjectReference` 或手写的 API 引用，将以下内容放入 `net6.0` 工程的 `<Project>` 内。多个 Mod 共用构建配置时，也可以在专用于这些 Mod 的 `Directory.Build.props` 中导入一次。

```xml
<PropertyGroup>
  <OfcmSdkRoot Condition="'$(OfcmSdkRoot)' == ''">$(OFCM_SDK_ROOT)</OfcmSdkRoot>
  <OfcmRequiredApiVersion>0.8.0</OfcmRequiredApiVersion>
</PropertyGroup>
<Import Project="$(OfcmSdkRoot)\build\Ofcm.Mod.props" />
```

`OfcmRequiredApiVersion` 可选。填写后，构建会检查 SDK 的 API 版本是否与指定值一致。请同步维护 `mod.json` 中的 `apiVersion`。`Ofcm.Mod.props` 只引用同一个 SDK 的 `ref/net6.0/Rf4.Ofcm.Api.dll`，设置 `Private=false`，由玩家端宿主提供运行时程序集。

独立使用 `dotnet build` 时设置 `OFCM_SDK_ROOT`，或传入 `"-p:OfcmSdkRoot=$sdk"`。若一个工程生成供多个 Mod 使用的 DLL，可编译一次，再为每个 Mod 单独整理入口 DLL、清单和所需资源，逐个执行 `pack`。不要把整个编译目录或 SDK 复制到玩家目录。

## 发布前检查

| 命令 | 输入和作用 |
|---|---|
| `check <directory> [--json]` | 只读检查单个 Mod 成品目录，不加载 Mod DLL，不启动 sidecar，不要求其他 Mod 已安装 |
| `check <mod.zip> [--sha256 <hash>] [--json]` | 对最终 ZIP 复验，按需比对已知 SHA-256，再按目录规则检查内容 |
| `build <project> <output.zip> [--json]` | 编译可信托管项目并对本次输出执行 pack |
| `pack <directory> <output.zip> [--json]` | 自动执行与 check 相同的检查。成功后将目录内文件按相对路径写入新的外部 ZIP，根目录直接包含 mod.json |
| `list <mods-dir>` | 列出 Mods 父目录下的清单 |
| `validate <mods-dir> [--json]` | 只读检查已启用 Mod 的依赖、声明内容和全局资源冲突，不执行 Mod 代码 |
| `manifest`、`run` | 可能执行 Mod 代码，仅对可信测试目录显式调用 |

成品目录只放运行所需文件。包含源码、`bin`、`obj`、宿主 DLL 或私钥等文件时，检查会失败。不要打包 OFCM 的玩家程序、作者工具、签名工具或服务端检查器。自带辅助程序和私有 DLL 请避开这些保留文件名。

- 客户端检查使用宿主的声明式内容注册规则，校验包内资产依赖、AssetBundle SHA-256、目标 Unity 版本和 copy 补丁的目标摘要。Unity 版本检查对 RF4 4.0.25034 和 `*` 使用 2022.3.62f3。QDP 还需在匹配基线上验证。
- 服务端检查使用 SDK 自带的 `bin/internal/check-server.exe`，复用 Overlay 的内容解析和配置资源校验。声明 `server.configWireDirectory` 时，索引、9 个文件的长度、SHA-1 和版本表必须匹配。声明共享契约时，两端算出的哈希必须一致。
- 单包检查不验证动态注册的内容、跨包资产是否齐全、代码能否运行或签名是否受信任。联调时还要检查实际启用组合与服务端协商。

### 复验最终 ZIP

如果客户端需要自带的程序、脚本或数据，在 [mod.json](MOD_MANIFEST.md) 的 `client.requiredFiles` 中列出路径。`check`、`pack` 和 `build` 都会检查成品目录内的文件并在 JSON 报告的 `requiredClientFiles` 中列出声明。托管项目需要自行将文件复制到构建输出目录。

发布前运行 `& $dev check .\Demo.zip`。交付后可用发布者提供的 64 位十六进制 SHA-256 比对收到的文件。摘要可以核对文件是否一致，不能证明发布者身份。

ZIP 根目录必须直接包含 `mod.json`。检查器拒绝重复路径、链接和目录层级错误，按文件校验解压长度与 CRC，在独立临时目录里复用内容、清单和双端契约检查，完成后清理，不修改输入包。ZIP 复验采用 Web Manager 的上限，最多 8192 个条目、解压后 512 MiB、ZIP 256 MiB。超限时请使用 `check <directory>` 检查目录并安排目录部署。目录检查和打包仍会对超限发出警告。

### CI 读取结果

`build` 和 `pack` 加上 `--json` 后，成功报告包含 `schema=1`、`ok=true`、Mod ID 和版本、`fileCount`、`unpackedBytes`、`digests`、`warnings`、输出绝对路径 `output`、ZIP 字节数 `zipBytes` 和 ZIP 的 `sha256`。构建日志写到标准错误。失败格式和退出码与 `check` 一致。

```powershell
$result = & $dev build .\Demo .\Demo-ci.zip --json | ConvertFrom-Json
if ($LASTEXITCODE -or !$result.ok) { throw "构建失败 $($result.error)" }
$verified = & $dev check $result.output --sha256 $result.sha256 --json | ConvertFrom-Json
if ($LASTEXITCODE -or !$verified.ok) { throw "成品复验失败 $($verified.error)" }
$verified | Select-Object id, version, clientRuntime, serverRuntime, dependencies, sha256
```

`check --json` 的标准输出是一个 JSON 对象。成功时返回 `schema=1`、`ok=true`、Mod 和版本信息、`fileCount`、`unpackedBytes`、`declaredClientContent`、`requiresNativePreparation`、`digests`、`warnings`。摘要按声明提供 `contractHash`、`serverHash` 和 `configWireFingerprint`。检查 ZIP 时还会给出 `zipBytes` 和 `sha256`。失败时返回 `schema=1`、`ok=false` 和 `error`。检查通过、检查失败、用法错误的退出码依次是 0、1、2。用法错误输出帮助文本。

三个命令都报告 `dependencies` 和 `loadAfter` 的清单声明，组合加载顺序由 `validate` 计算。`clientRuntime`、`serverRuntime` 表示对应端的运行方式，未启用时为 null。`none` 表示无代码入口，该端仍可能声明内容。

组合检查使用 `& $dev validate .\Mods --json`。返回 `schema=1`、`ok`、`manifests`、`disabled`、可加载的 Mod ID 顺序 `order`，以及 `items` 和 `issues`。每条物品记录包含 `modId`、`contentId` 与解析后的 `systemId`。数字 ID 需要实际游戏目录，静态检查不会写入分配结果。每条问题包含 `stage`、`modId`、`message`。发现问题时退出码为 1。

静态检查覆盖声明的内容 ID、物品、鱼种、地图标识、资源替换目标、原生文件和场景。发现冲突时，全部冲突方及依赖它们的 Mod 都从加载计划中移除。单包完整性仍用 `check` 检查，补丁基线用玩家端 `native plan` 检查。动态注册的内容只能在执行时校验。

签名使用 `bin/ofcm-sign.exe` 的 keygen、sign、verify。签名前确认成品不再变化，密钥另存。参数见 [签名](SIGNING.md)。可选的 Bundle 工具位于 SDK 根目录的 `tools/bundle`，请使用 Python 3.11 或更高版本的独立虚拟环境安装同目录下的 requirements.txt。

### 同名资源与多版本补丁

新物品可声明 `"systemId": "@float"`。不同作者可以使用相同的局部名称。用第一条命令预先计算游戏资源引用的完整名称。命名范围和限制见 [资源规则](ASSET_RESOURCE_SPEC.md)。

```powershell
python tools/bundle/ofcm_bundle.py name example.alpha float
python tools/bundle/ofcm_rebase.py --base original.bundle --current installed.bundle --extension expanded.bundle --patch additional.qdp
```

第二条命令适用于同一原件的两份纯新增 UnityFS v8 资源。输入均为已展开补丁后的完整包，原件使用未修改的版本。仅支持小端 v22 单 CAB 加同一份 resS，数据块采用原始或 LZ4 编码。工具在补丁目录下暂存解压数据并逐对象回读校验。大型包请为四份 CAB 和一份合并包预留磁盘空间。遇到基础对象变化、重叠对象 ID 或内部路径冲突时停止。将结果中的两个哈希和相对补丁路径写入 [variants](MOD_MANIFEST.md)，在隔离副本上验证应用与还原后再发布。
