# OFCM SDK（Windows x64）

在空工作目录用 PowerShell 7 运行下列命令。将第一行换成解压后的 SDK 根目录，路径中应有 `bin`、`templates` 和 `ref`。托管 Mod 需要 .NET SDK（构建基线为 .NET 10 SDK，输出 net6.0）。声明式 Mod 可以直接从内容目录打包。

```powershell
$env:OFCM_SDK_ROOT = 'D:\Tools\OFCM-SDK'
$dev = Join-Path $env:OFCM_SDK_ROOT 'bin\ofcm-dev.exe'
& $dev new community.example.demo .\Demo
dotnet build .\Demo\Starter.csproj -c Release
& $dev pack .\Demo\bin\Release\net6.0 .\Demo.zip
```

将成品 ZIP 解压到离线副本的 `Mods/OFCM/community.example.demo/`。自建工程使用模板中的 `Reference` 与 `Private=false`，只引用 SDK 的 `ref/net6.0/Rf4.Ofcm.Api.dll`。不要随 Mod 复制宿主实现。Native 示例位于 `samples/native-basic`，头文件位于 `sdk/native/include`。

- `list`、`validate` 接受 Mods 父目录，检查清单和启用集合的依赖。用与游戏一致的目录测试。
- `pack` 接受单个已整理的成品目录和一个尚不存在的外部 ZIP 路径。它检查清单引用的主要文件和常见误打包文件，保留全部其余文件。作者仍需核对资源哈希、签名和双端契约。
- `manifest`、`run` 会加载 Mod 代码。仅对自己的可信测试目录执行，不能代替游戏内联调。
- `bin/ofcm-sign.exe` 支持 keygen、sign、verify。签名在 pack 前针对最终成品目录进行，密钥单独保存。参数见 `docs/SIGNING.md`。
- 可选的 Bundle 检查工具位于 `tools/bundle`，用自己的 Python 虚拟环境安装同目录下 requirements.txt 后运行 `ofcm_bundle.py --help`。
