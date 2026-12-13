# OFCM SDK（Windows x64）

使用 PowerShell 7，在空工作目录运行下面的命令。将第一行改为解压后的 SDK 根目录，保留 `bin/internal` 和 `templates` 的相对位置。

```powershell
$env:OFCM_SDK_ROOT = 'D:\Tools\OFCM-SDK'
$dev = Join-Path $env:OFCM_SDK_ROOT 'bin\ofcm-dev.exe'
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

安装 .NET SDK（构建基线为 .NET 10 SDK，输出 net6.0）。`new` 默认使用 `managed` 模板。将自己的逻辑写入 `Starter.cs`，编译后检查输出目录。

```powershell
& $dev new community.example.demo .\Demo
dotnet build .\Demo\Starter.csproj -c Release
if ($LASTEXITCODE) { throw '编译失败' }
& $dev pack .\Demo\bin\Release\net6.0 .\Demo.zip
```

将成品 ZIP 解压到离线副本的 `Mods/OFCM/community.example.demo/`。自建工程使用模板中的 `Reference` 与 `Private=false`，只引用 SDK 的 `ref/net6.0/Rf4.Ofcm.Api.dll`。不要随 Mod 复制宿主实现。Native 示例位于 `samples/native-basic`，头文件位于 `sdk/native/include`。

## 发布前检查

| 命令 | 输入和作用 |
|---|---|
| `check <directory> [--json]` | 单个已整理的 Mod 成品目录。只读检查，不加载 Mod DLL，不启动 sidecar，不要求其他 Mod 已安装 |
| `pack <directory> <output.zip>` | 自动执行与 check 相同的检查。成功后将目录内文件按相对路径写入新的外部 ZIP，根目录直接包含 mod.json |
| `list`、`validate` | 接受 Mods 父目录，检查清单和启用集合的依赖。在实际组合中使用 |
| `manifest`、`run` | 可能执行 Mod 代码，仅对可信测试目录显式调用 |

成品目录只放运行所需文件。包含源码、`bin`、`obj`、宿主 DLL 或私钥等文件时，检查会失败。辅助程序和私有 DLL 需由作者自行放入成品目录。

- 客户端检查使用宿主的声明式内容注册规则，校验包内资产依赖、AssetBundle SHA-256、目标 Unity 版本和 copy 补丁的目标摘要。Unity 版本检查对 RF4 4.0.25034 和 `*` 使用 2022.3.62f3。QDP 还需在匹配基线上验证。
- 服务端检查使用 SDK 自带的 `bin/internal/check-server.exe`，复用 Overlay 的内容解析和配置资源校验。声明 `server.configWireDirectory` 时，索引、9 个文件的长度、SHA-1 和版本表必须匹配。声明共享契约时，两端算出的哈希必须一致。
- 单包检查不验证动态注册的内容、跨包资产是否齐全、代码能否运行或签名是否受信任。联调时还要检查实际启用组合与服务端协商。Web Manager 限制为 8192 个条目、解压后 512 MiB、ZIP 256 MiB，超限时工具发出警告。

### CI 读取结果

`check --json` 的标准输出是一个 JSON 对象。成功时返回 `schema=1`、`ok=true`、Mod 和版本信息、`fileCount`、`unpackedBytes`、`declaredClientContent`、`requiresNativePreparation`、`digests`、`warnings`。摘要按声明提供 `contractHash`、`serverHash` 和 `configWireFingerprint`。失败时返回 `schema=1`、`ok=false` 和 `error`。检查通过、检查失败、用法错误的退出码依次是 0、1、2。用法错误输出帮助文本。

签名使用 `bin/ofcm-sign.exe` 的 keygen、sign、verify。签名前确认成品不再变化，密钥另存。参数见 [签名](SIGNING.md)。可选的 Bundle 工具位于 SDK 根目录的 `tools/bundle`，用自己的 Python 虚拟环境安装同目录下 requirements.txt 后运行 `ofcm_bundle.py --help`。
