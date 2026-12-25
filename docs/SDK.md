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

当地图与商店分别声明在不同的 `server.contentFiles` 中时，`check` 和 `pack` 会读完所有文件再核对服务点。带 `shopId` 或 `onMap: true` 的商店和 NPC 需要地图声明 `data.travel`。仅商店可引用同一 Mod 中带 `data.items` 数组的商店定义。只有 `interaction` 的提示点可以保留在纯场景地图上。原版地点模板和外部鱼种提供方由服务端在安装时核对。

## 编写 C# 逻辑，创建托管 Mod

安装 .NET 10 SDK x64。无需克隆 OFCM 或安装游戏。`new` 默认使用 `managed` 模板。将自己的逻辑写入 `Starter.cs`，再用 `build` 生成可分发的 ZIP。脚手架会同时生成 `LICENSE`，默认采用 CC BY-NC 4.0，发布前请替换作者和年份，并根据实际授权范围修改或替换许可证。

建议在独立工作目录创建项目。构建从工程所在目录启动，会遵循该目录及其上级的 `global.json`。若提示找不到兼容 SDK，请核对该文件锁定的版本与 `dotnet --list-sdks` 的输出。

```powershell
& $dev new community.example.demo .\Demo
if ($LASTEXITCODE) { throw '创建项目失败' }
& $dev build .\Demo .\Demo.zip
if ($LASTEXITCODE) { throw '构建或检查失败' }
```

CC BY 4.0 本身允许商业使用。如果商业服务器或收费分发需要先与作者协商，请保留默认的 CC BY-NC 4.0，或改用作者确认过的自定义许可证。许可证只覆盖作者拥有权利的 Mod 文件，第三方素材、上游项目和依赖仍以各自许可证为准。

**仅对可信工程执行 build。** MSBuild 会运行项目定义的构建任务。目录中有多个工程时请明确指定 `Demo\Starter.csproj`。工具自动向子进程提供当前 SDK 路径，将 Release/net6.0 输出写到新的临时目录并检查、打包。已存在的 ZIP 不会被覆盖。辅助文件应在工程中声明 `CopyToOutputDirectory`，例如 `<None Update="content\**\*" CopyToOutputDirectory="PreserveNewest" />`。

需要手动整理文件或签名时，可设置 `$env:OFCM_SDK_ROOT = $sdk`，运行 `dotnet build .\Demo\Starter.csproj -c Release`，从 `Demo\bin\Release\net6.0` 整理出成品目录，再使用 `check`、签名工具和 `pack`。

将成品 ZIP 解压到离线副本的 `Mods/OFCM/community.example.demo/`。Native 示例位于 `samples/native-basic`，头文件位于 `sdk/native/include`。

## 导出到 RF4 Hub

在上面创建的示例工程中，按项目类型选择一条命令。只有需要兼容旧版 Hub 时才需要加 `--hub-compatible`。普通构建和打包命令依然可用。

```powershell
# C# 工程
& $dev build .\Demo .\Demo-hub.zip --hub-compatible --json
# 声明式内容目录
& $dev pack .\Catalog .\Catalog-hub.zip --hub-compatible --json
if ($LASTEXITCODE) { throw '请先处理导出错误' }
& $dev check .\Catalog-hub.zip --json
```

导出器只改临时副本。它补齐省略的内容 ID，展开地图键和鱼种引用，并为双端装备补齐物品条目。报告的 `export.expandedIds` 记录新增 ID 数量。双端包请使用同一份成品，按最终内容核对契约摘要。需要签名时，先做兼容导出，再解压签名并用普通 `pack` 重新打包。

1. 退出游戏，在 RF4 Hub 打开「MOD 中心」→「导入本地包」→「选择 ZIP 或 mod.json」。
2. 选择导出的 ZIP，在「本地储备」核对版本。添加到目标环境并启用，同一 ID 只选一个版本。
3. 启动离线环境，检查该环境的 `BepInEx/LogOutput.log` 是否出现对应 Mod 的 `loaded` 记录。回退前先退出游戏，再换回原包。

| 现象 | 处理 |
|---|---|
| 找不到 SDK 引用 | 解压完整 SDK，保留 `bin`、`build`、`ref` 和 `templates` 目录。 |
| 提示选择新的 ZIP | 使用已存在的输出目录，指定新的文件名，放在待打包目录外。 |
| Hub 无法识别内容 | 检查 ZIP 根目录是否直接包含 `mod.json`，把内容列表放入 `client.contentFiles` 或 `server.contentFiles`，再导出。 |
| 已有签名，导出被拒绝 | 使用未签名的原始目录导出，完成修改后重新签名。 |
| 已收录但游戏中没有生效 | 确认环境已启用该版本，检查依赖和游戏版本，查看客户端 `doctor --json` 的 `issues`。 |

## 将已有 C# 工程迁移到 SDK

使用含 `build/Ofcm.Mod.props` 的完整 SDK。移除指向 OFCM 源码的 `ProjectReference` 或手写的 API 引用，将以下内容放入 `net6.0` 工程的 `<Project>` 内。多个 Mod 共用构建配置时，也可以在专用于这些 Mod 的 `Directory.Build.props` 中导入一次。

```xml
<PropertyGroup>
  <OfcmSdkRoot Condition="'$(OfcmSdkRoot)' == ''">$(OFCM_SDK_ROOT)</OfcmSdkRoot>
  <OfcmRequiredApiVersion>0.9.0</OfcmRequiredApiVersion>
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

`validate --json` 返回按启用组合解析的清单。`runtime` 给出能力及逐包要求，`waters` 给出[独立水域](INDEPENDENT_WATERS.md)的钓区数、鱼种、柜台和载具。`declaredContent` 按内容 ID 列出 `modId`、`contentId`、`kind` 和预检顺序号 `runtimeId`，包含自定义种类。`contentProviders` 列出显式复用逻辑的 `modId` 与对应的 `providerModId`。预检可查看[自动分配的 ID](CONTENT_API.md#自动分配内容-id)。托管入口动态注册或加载失败可能改变顺序号，实际结果见[注册完成事件](CONTENT_API.md#读取完成注册的内容)。

成品目录只放运行所需文件。包含源码、`bin`、`obj`、宿主 DLL 或私钥等文件时，检查会失败。不要打包 OFCM 的玩家程序、作者工具、签名工具或服务端检查器。自带辅助程序和私有 DLL 请避开这些保留文件名。

- 客户端检查使用宿主的声明式内容注册规则，校验包内资产依赖、AssetBundle SHA-256、目标 Unity 版本和 copy 补丁的目标摘要。Unity 版本检查对 RF4 4.0.25034 和 `*` 使用 2022.3.62f3。QDP 还需在匹配基线上验证。
- 服务端检查使用 SDK 自带的 `bin/internal/check-server.exe`，复用 Overlay 的内容解析和配置资源校验。声明 `server.configWireDirectory` 时，索引、9 个文件的长度、SHA-1 和版本表必须匹配。声明共享契约时，两端算出的哈希必须一致。
- 单包检查不验证动态注册的内容、跨包资产是否齐全、代码能否运行或签名是否受信任。联调时还要检查实际启用组合与服务端协商。

### 复验最终 ZIP

如果客户端需要自带的程序、脚本或数据，在 [mod.json](MOD_MANIFEST.md) 的 `client.requiredFiles` 中列出路径。`check`、`pack` 和 `build` 都会检查成品目录内的文件并在 JSON 报告的 `requiredClientFiles` 中列出声明。托管项目需要自行将文件复制到构建输出目录。

发布前运行 `& $dev check .\Demo.zip`。交付后可用发布者提供的 64 位十六进制 SHA-256 比对收到的文件。摘要可以核对文件是否一致，不能证明发布者身份。

ZIP 根目录必须直接包含 `mod.json`。检查器拒绝重复路径、链接和目录层级错误，按文件校验解压长度与 CRC，在独立临时目录里复用内容、清单和双端契约检查，完成后清理，不修改输入包。ZIP 复验采用 Web Manager 的上限，最多 8192 个条目、解压后 2 GiB、ZIP 1 GiB。超限时请使用 `check <directory>` 检查目录并安排目录部署。目录检查和打包仍会对超限发出警告。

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

组合检查使用 `& $dev validate .\Mods --json`。返回 `schema=1`、`ok`、`manifests`、`disabled`、可加载的 Mod ID 顺序 `order`，以及 `items`、`gearModels`、`fish`、`maps`、`bundles`、`gameBundles`、`nativeFiles` 和 `issues`。每条物品记录包含 `modId`、`contentId` 与解析后的 `systemId`。数字 ID 需要实际游戏目录，静态检查不会写入分配结果。每条问题包含 `stage`、`modId`、`message`。发现问题时退出码为 1。

`maps` 按地图 ID 列出通过预检的声明，包含所属 Mod、地图键、场景名、场景路径、Bundle 文件、服务端位置键、缩略图 ID 和资源依赖。`serverTravel` 表示客户端是否声明了 `data.travel`，无法据此判断服务端是否已安装对应包。`environment` 汇总天气模板、海面渲染器、水域矩形数与可选的光照和雾参数，见[环境设置](CONTENT_API.md#水域天气与场景环境)。`places` 给出玩家在 `!ofcm places` 看到的地点顺序、名称、种类和可选传送编号。`spotSpawns` 按编号列出已绑定的 `spot` 和 `poiId`。`sceneObjects` 列出摆放物件的 `id`、`assetId` 与 `anchorPath`。挂点是否实际存在、是否唯一要等目标场景加载后才能确认。`pointsOfInterest` 与 `fishRoster` 分别给出兴趣点和鱼种名册的条目数。冲突的地图和依赖它们的 Mod 会在 `issues` 中列出。包内场景路径在运行时由 Unity 确认。详见[多张地图共存](CONTENT_API.md#多张地图共存)。

用 `maps[].contentId` 和 `places[].poiId` 一起定位柜台。例如，两张地图上的 `dock` 可以各自指向不同商店。`maps[].places[].shopId` 给出客户端声明的 `properties.shopId`，仅显示提示的旧柜台、NPC 和旅行点返回 `null`。实际可用的商店和商品以服务端按玩家、地图和所属 Mod 核对的结果为准。

静态检查覆盖声明的内容 ID、物品、鱼种、地图标识、资源替换目标、原生文件和场景。发现冲突时，全部冲突方及依赖它们的 Mod 都从加载计划中移除。单包完整性仍用 `check` 检查，补丁基线用玩家端 `native plan` 检查。动态注册的内容只能在执行时校验。

`validate --json` 中，`fish[]` 的 `mapKeys`、`weight`（默认 1）和 `exportFish` 分别表示鱼种声明的水域、权重和是否允许其他 Mod 引用。只导出供其他包引用的鱼种可以有空的 `mapKeys`。`maps[].roster` 仍只列出地图显式声明的鱼种；这两处均为静态声明，实际投放以服务端为准。

签名使用 `bin/ofcm-sign.exe` 的 keygen、sign、verify。签名前确认成品不再变化，密钥另存。参数见 [签名](SIGNING.md)。可选的 Bundle 工具位于 SDK 根目录的 `tools/bundle`，请使用 Python 3.11 或更高版本的独立虚拟环境安装同目录下的 requirements.txt。

### 独立资源的导出与预检

在 SDK 目录中执行以下命令。导出前用 `allocate` 获取内部名称、CAB 名称、资源路径及候选 PathID。由导出器写入名称并同步引用。导出后用 `manifest` 读取成品中的实际标识。

~~~powershell
python tools/bundle/ofcm_bundle.py allocate example.alpha rod
python tools/bundle/ofcm_bundle.py manifest assets/rod.bundle --content-id example.alpha.rod_model --bundle-file assets/rod.bundle --asset-kind ItemModel --asset-path assets/ofcm/example.alpha/rod.prefab --dependency example.shared.materials
~~~

将结果放入客户端内容文件。无依赖时省略 `--dependency`，多条依赖可重复指定。跨 Mod 引用要在 `mod.json` 中依赖提供方。物品的 `assetIds` 可引用此模型的内容 ID。只写 `assetIds` 会检查引用，独立装备模型还要按下文声明绑定。

地图场景可将同一资源包的 `properties` 和顶层 `dependencies` 填入地图声明。使用 `ofcm-dev check <目录>` 校验单包，再用 `ofcm-dev validate <Mods目录> --json` 核对已启用的整套内容。查看 `bundles` 中的文件、摘要、声明数及内部名称。名称列表为空表示无法确定对应的内部标识，建议用新版工具重新生成。多作者可以使用相同的文件名，不同内容需要不同的内部标识。仅修改外部文件名无法解决内部冲突。

#### 独立装备模型

先按上文导出自己的 Bundle。以下示例用同一份物品配置生成鱼竿及其模型。把单个物品对象保存为 `item.json`。示例仅展示身份及分类。新装备应填写指向同类有效模板的 `templateSystemId`，让客户端继承竿长、适配重量等专属参数。可省略 `configType` 由模板推断，显式指定时须与模板类型一致。仅在 `configFields` 中填写需要覆盖的属性。迁移时保留原物品的配置字段、模板和服务端属性。

~~~json
{
  "id": "example.alpha.item.starter",
  "systemId": "@starter",
  "displayName": "Starter",
  "categoryId": 3,
  "templateSystemId": "<替换成现有鱼竿的 systemId>"
}
~~~

~~~powershell
$gear = python tools/bundle/ofcm_bundle.py gear example.alpha starter assets/rod.bundle --kind rod --item item.json --bundle-file assets/rod.bundle --model assets/ofcm/example.alpha/rod.prefab
if ($LASTEXITCODE) { throw "装备导出失败" }
$gear | Set-Content -Encoding utf8 gear.json
~~~

把 `gear.json` 加入客户端的 `contentFiles`。输出的 `gear.item` 已包含该物品，请避免再注册原物品。新物品可用 `@starter` 让 OFCM 按作者命名空间展开。迁移时保持物品 `id` 和 `systemId` 不变，沿用已有数字 ID 分配。不同作者可以复用本地名称和外部文件名。内部 Bundle 名和 CAB 仍须遵守独立资源规则。

| `--kind` | 请求的资源包 | 预制体根组件 |
| --- | --- | --- |
| rod | rods | RodAsset |
| reel | reels | ReelAsset |
| line | lines | LineAsset |
| float | bobbers | BobberAsset |
| hook | hooks | HookAsset |
| rodBlank | rods | RodBlankAsset |
| rodGrip | rods | RodGripAsset |
| rodRingSet | rod_rings | RodRingSetAsset |
| reelSpool | reels | ReelSpoolAsset |
| bait | baits | BaitAsset |
| lure | lures | LureAsset |
| spinnerLure | lures | SpinnerLureAsset |
| boat | boats | BoatAsset |
| boatEngine | boats | BoatEngineAsset |

当一个物品继承另一个扩展物品时，`templateSystemId` 填模板的系统标识。引用同一 Mod 的局部名称用 `@名称`，引用其他 Mod 要声明依赖并填写对方展开后的标识。客户端先准备模板再准备派生物品，物品 ID 的字母顺序不影响继承，数字 ID 仍按原规则分配。预检会列出循环引用链。指向游戏原版的模板需要在运行时查询目录，缺失时整批配置会在写入前停止。

可加 `--icon` 和 `--material` 并传入包内路径。工具检查模型为 GameObject、图标为 Sprite 或 Texture2D、材质为 Material。工具保留物品上已有的资源引用，模型依赖其他包时，另在模型声明中填写 `dependencies`。

`gear` 和 `fish` 能确认预制体根节点没有 MonoBehaviour 时，会在标准错误流提示资源路径，标准输出仍是 JSON。客户端直接在根节点查询组件；只有子节点挂了脚本时也会提示。请在游戏内确认 Mod 是否已挂接所需组件。存在脚本、外部引用或无法读取组件时，工具跳过这条提示。

手写时，在 `kind: "gear"` 的 `properties` 中填写 `modelAssetId`，按需填写 `iconAssetId` 和 `materialAssetId`。三者分别指向本 Mod 的 ItemModel、ItemIcon 和 ItemMaterial，均须列入 `item.assetIds`，且不能同时声明原生覆盖。图标应加载为 Sprite 或 Texture2D，指定 `materialRenderer` 的材质应加载为 Material。预检会拒绝这两处触发 GameObject 加载的 `.prefab` 路径；其他路径仍需确认包内对象类型。仅有旧式物品引用的装备沿用原行为。

在 `validate --json` 的 `gearModels` 中核对物品 ID、展开后的 `systemId`、请求包、组件与资源 ID。运行时以包名和 `systemId` 匹配模型请求，缺少指定组件时记录警告并回退。图标、材质也可由托管 Mod 使用 `IAssetService.LoadAsset` 按 ID 获取。

#### 船体、发动机与皮肤贴图

为船体和发动机分别准备物品配置。示例中的 `engine.json` 必须使用物品 ID `example.harbor.item.engine`，`boat.json` 使用另一个物品 ID，两个物品的 `systemId` 也要不同。船票保留原配置，不要拿船票 ID 注册模型。

~~~powershell
$engine = python tools/bundle/ofcm_bundle.py gear example.harbor engine assets/harbor.bundle --kind boatEngine --item engine.json --bundle-file assets/harbor.bundle --model assets/engine.prefab
if ($LASTEXITCODE) { throw "发动机导出失败" }
$engine | Set-Content -Encoding utf8 engine-gear.json
$boat = python tools/bundle/ofcm_bundle.py gear example.harbor hull assets/harbor.bundle --kind boat --item boat.json --bundle-file assets/harbor.bundle --model assets/hull.prefab --mount example.harbor.item.engine=Hull/Motor --material-renderer Hull/Mesh --texture assets/blue.png --texture-property _BaseMap
if ($LASTEXITCODE) { throw "船体导出失败" }
$boat | Set-Content -Encoding utf8 boat-gear.json
~~~

把两个输出文件加入客户端 `contentFiles`。同一 Mod 的船体可在指定 Transform 下挂入发动机预制体。若游戏或预制体已有发动机，省略 `--mount`。挂点只装配可视模型，驾驶控制、物理、租赁和票务继续使用游戏及对应 Mod 的配置。`boats` 是请求名，模型仍从作者自己的 Bundle 加载。客户端只在收到相应的组件请求时提供模型，根组件和游戏实际调用仍需在目标版本中确认。

所有已支持的装备类型都可以单独换贴图。`--material-renderer` 指向唯一的相对路径，根节点写 `.`。`--material-slot` 默认为 0。`--texture-property` 填着色器实际使用的贴图属性名，如 `_MainTex` 或 `_BaseMap`。省略 `--material` 时以该槽的原材质为底，提供时以指定材质为底。运行时复制材质后再绑定 Texture2D，保留共享资源原样。路径缺失或重名、槽位越界、属性不存在时会记录具体错误，回退到原加载逻辑。

手写声明需在 `properties` 中同时指定 `textureAssetId`、`textureProperty` 和 `materialRenderer`，并把同 Mod 的 `ItemTexture` 引用加入 `item.assetIds`。在 `validate --json` 的 `gearModels` 下可检查展开后的请求、挂点与贴图属性。

#### 独立场景中的音效、音乐和 UI

将媒体导出到普通资源 Bundle，地图本身使用独立的场景 Bundle。每次用 `scene-media` 生成一条资源和一条组件绑定。以下命令从同一份媒体包读取音乐和告示牌。

~~~powershell
python tools/bundle/ofcm_bundle.py scene-media example.harbor theme assets/media.bundle --bundle-file assets/media.bundle --asset-path assets/theme.ogg --target audioSource --anchor Dock/Speaker --play-on-enter --loop
python tools/bundle/ofcm_bundle.py scene-media example.harbor poster assets/media.bundle --bundle-file assets/media.bundle --asset-path assets/poster.png --target rawImage --anchor Dock/Canvas/Poster
~~~

1. 将输出的 `content` 数组条目加入资源提供方的内容文件。工具读取成品的摘要和内部名称，并按路径与类型检查资源。`image` 需要 Sprite，`rawImage` 需要 Texture2D。同路径有多个同类型对象时请分开导出。
2. 将 `sceneMedia` 数组条目合并到地图的 `data.sceneMedia`，保留原有其他字段。多个作者可以使用相同局部名，生成的 ID 含提供方 Mod ID。跨包引用要声明依赖。事件音效通常省略 `--play-on-enter`，需要明确关闭循环时用 `--no-loop`。
3. 运行 `ofcm-dev validate <Mods目录> --json`，检查 `maps[].sceneMedia` 与 `bundles`。场景路径和组件数量需要在游戏内确认，详见[内容 API](CONTENT_API.md#绑定独立场景中的音效音乐和-ui)。

#### 从旧绑定迁移与回退

保留原 Mod ID、物品 `systemId`、地图和服务端配置，备份旧版 Mod 包与配置。将自己的源素材导出到独立 Bundle。迁移同一个目标时停用原替换声明或场景回调，避免两套逻辑同时写入。不要分发修改过的游戏 DLL 或原生资源。

在单独的 Mods 目录中先预检新版，再和其他作者的包一起预检。实机核对进图、切出、返回及停用后重启时的音效、贴图和界面。要撤销场景绑定，移除对应的 `data.sceneMedia` 条目，再删除已无引用的新增资源。要恢复旧版，退出游戏，换回之前可用的 Mod 包和配置并重新预检，保留官方游戏文件原样。

#### 品牌分包、图标与装备外观

以下示例同时生成鱼竿和握把。将上文的 `item.json` 用于鱼竿，另备一个物品对象 `grip.json`，物品 ID 为 `example.alpha.item.grip`，使用自己的系统标识和有效的部件配置。示例中的文件和节点名需替换成导出器实际写入的名称。

~~~powershell
$grip = python tools/bundle/ofcm_bundle.py gear example.alpha grip assets/rod.bundle --kind rodGrip --item grip.json --bundle-file assets/rod.bundle --model assets/grip.prefab
if ($LASTEXITCODE) { throw "握把导出失败" }
$grip | Set-Content -Encoding utf8 grip-gear.json

$rod = python tools/bundle/ofcm_bundle.py gear example.alpha starter assets/rod.bundle --kind rod --item item.json --bundle-file assets/rod.bundle --model assets/rod.prefab --brand-bundle rods_example --icon assets/rod.png --material assets/blue.mat --material-renderer Body/Mesh --material-slot 0 --mount example.alpha.item.grip=Body/Grip
if ($LASTEXITCODE) { throw "鱼竿导出失败" }
$rod | Set-Content -Encoding utf8 gear.json
~~~

把 `grip-gear.json` 和 `gear.json` 同时加入客户端的 `contentFiles`。以下设置均可省略。

- **品牌请求**　`properties.brandBundle` 填游戏请求的确切包名，如 `rods_example`。只接受对应基础包的 `rods_`、`reels_` 或 `lures_` 前缀，后缀由小写英文字母、数字或下划线组成。原基础包仍可请求，两条路径都按物品的 `systemId` 检查冲突。磁盘上的 `bundleFile` 无需改名。
- **商店图标**　OFCM 商店从 `data.items[]` 中依次取 `itemId`、`systemId`、`id` 的第一个非空值，用完整物品内容 ID 或展开后的系统标识匹配图标。例子中可写 `{"id":"offer_1","itemId":"example.alpha.item.starter"}`，购买时仍提交 `offer_1`。装备间标识有歧义或图标不可用时继续显示文字。此功能只作用于 OFCM 面板。
- **材质**　`properties.materialRenderer` 是从预制体根节点到 Renderer 的相对路径，根节点写 `.`。指定此路径时必须提供 `materialAssetId`。从 0 计数的 `properties.materialSlot` 默认是 0。仅声明材质资源不会改动模型。
- **部件**　每个 `--mount` 生成一条 `componentItemIds` 记录和一项 `properties["mount.<部件物品内容 ID>"]`。路径指向预制体中预留的空挂点。用斜杠分隔节点，不含根对象名称。鱼竿可挂竿坯、握把和导环组，渔轮可挂线杯。部件须在同一 Mod 声明独立模型。每个部件物品和挂点在同一父件上各用一次。挂接保留部件预制体的局部变换，不会删除父件已有的网格。

材质替换和挂接都使用按物品隔离的模型副本。外观挂接不改变装备兼容性、购买或存档规则。预检能发现不兼容的部件类型、路径格式错误和分包冲突。节点是否存在、Renderer 槽位、组件行为及实际装配显示仍需在游戏中确认。

#### 独立鱼饵与拟饵

使用 `gear` 导出单个物品及预制体声明。沿用现有物品的 `id`、`systemId`、模板、配置与服务端属性，客户端不要重复注册同一物品。普通独立预制体无需原版依赖。旋转拟饵选择 `spinnerLure`，可响应具体组件和基类请求。

~~~powershell
python tools/bundle/ofcm_bundle.py gear example.alpha worm assets/worm.bundle --kind bait --item worm.json --bundle-file assets/worm.bundle --model assets/worm.prefab
python tools/bundle/ofcm_bundle.py gear example.alpha spoon assets/spoon.bundle --kind lure --item spoon.json --bundle-file assets/spoon.bundle --model assets/spoon.prefab --game-bundle lures
~~~

第二条命令适用于已由导出器写好原版外部引用的预制体。`--game-bundle` 只生成声明并核对目标 CAB 位于外部引用表中，不会改写对象引用。需要在制作阶段处理对象指针、脚本索引和预加载表。应让包内新增对象仍使用本地引用，让原版对象使用指向原 CAB 的外部引用，保留 Unity 内建引用。不要附带原版对象、游戏文件或同名 CAB。

- `properties.gameBundle` 只接受 `baits` 或 `lures`，与物品种类对应。同一文件内所有声明都要一致。原包路径和 SHA-256 由 OFCM 固定，作者不能覆盖。
- 在 `validate --json` 的 `gameBundles` 中查看所需原包和各读取方。多个作者可以共享同一原包。启用的补丁若修改该原包，预检会报告冲突，阻止双方加载。切换版本时先按正常流程还原旧增量。
- 首次加载时核对磁盘原包摘要并复用 Unity 内已加载的同名包，未找到时按原路径加载。若核对或加载失败，控制台将显示缺失的依赖。磁盘校验无法单独证明第三方预载的同名内存对象来自哪个文件。游戏内展示、装配、消耗与存档仍待验证。

#### 旧包识别

单包检查和整套预检会读取声明式资源与地图文件，无需先重打旧包。支持 UnityFS 7/8 的未压缩和 LZ4 目录。对单个小端 v22 序列化文件，可从 Unity 2022.3 的 AssetBundle 索引读取内部名称。多文件场景包可能只能读出 CAB 名称。无法识别的部分继续使用声明值。动态注册仍需作者提供内部名称。

如果报告名称不匹配，请核对打包时选择的文件及清单来源，重新生成元数据。预检只读必要的数据块，SHA-256 校验仍由单包检查和运行时加载负责。详见[资源格式范围](ASSET_RESOURCE_SPEC.md#asset-bundles)。

### 新增鱼包和资源预分配

1. 按 [鱼种声明](CONTENT_API.md#鱼类与地图名册) 添加 fish、鱼种键、地图和权重。服务端也需要同步名册。模型优先打进自己目录下的 AssetBundle，通过 modelAssetIds 关联 FishModel。需要代码时用 OFCM 的 managed 或 native 入口加载自己的 DLL。
2. 导出前用下列命令计算名称、内部路径和候选 Unity PathID。每个对象使用稳定且不同的局部名。pathId 是十进制字符串，写入时按 64 位整数解析。导出器要同步写入引用。预分配结果仍需和原包及其他增量一起检查。
3. 物品可以声明局部 systemId，例如 @float。游戏内的数字 ID 由 OFCM 对照实时目录和持久化记录分配。不要把数字写死在资源或脚本里。

~~~powershell
python tools/bundle/ofcm_bundle.py name example.alpha float
python tools/bundle/ofcm_bundle.py allocate example.alpha fish_model
~~~

#### 制作独立鱼包

将鱼种定义和模型声明放在同一 Mod 下的两个 contentFiles 文件中。组合检查 `validate --json` 会核对带 `fishRole` 的预制体是否与鱼种属于同一 Mod。要在其他地图使用这条鱼，请引用供方导出的鱼种。新鱼的 fishKey 可写 @silver，地图 data.fishRoster 中的同名局部键按地图所属的 Mod 展开。跨作者可在名册条目指定 `providerModId`、`fishKey` 和正数 `weight`，并在清单声明直接依赖。供方用 `properties.exportFish` 字符串 `"true"` 开放对应鱼种。预检的 `maps[].roster` 列出展开后的键、提供方和权重。详见[引用其他作者的鱼包](CONTENT_API.md#引用其他作者的鱼包)。既有鱼种可保留原键。客户端和 Server Overlay 需同步升级。

~~~powershell
python tools/bundle/ofcm_bundle.py name example.alpha silver
python tools/bundle/ofcm_bundle.py fish example.alpha silver models.bundle --bundle-file assets/models.bundle --family assets/silver.prefab --model assets/silver_m.prefab
~~~

第一条命令生成实际的鱼种键 ofcm_63321a3533541def_silver。导出前将鱼族根对象的游戏标识设为这个键，模型标识和鱼族中的模型引用使用同一键加 _m。各 Mod 还应使用独立的内部 Bundle 名和 CAB 名。已有预制体的内嵌引用不会自动改写。

第二条命令检查两个路径是否指向 GameObject，生成带摘要和 Unity 版本的声明。将输出的 content 数组保存为模型文件的 content 字段，将 modelAssetIds 复制到鱼种声明中。若导出时提示根节点缺少 MonoBehaviour，请检查鱼族和鱼体各自的挂接逻辑。最终在离线游戏中验证 FishFamilyAsset 和 FishAsset。鱼族角色 family 用于目录注册，model 按后缀 _m 匹配单体请求。两者均不填写 sourceBundle 与 sourceAssetId。用 validate --json 对照 fish 数组及 nativeFiles，独立鱼包无需声明原生文件。完整鱼种参数、地图名册和权重仍需部署到服务端。

#### 原生增量兼容

确实需要向原生 fishes 增加对象时，每个作者单独以 4.0.25034 原包制作 QDP，并在 [文件声明](MOD_MANIFEST.md#shared-native-bundles) 中设置 "merge": "unityfs-additive"。不要打包修改后的游戏 DLL 或完整原生资源。工具按 Mod ID 排序并检查每份增量，合并时修正预加载索引。仅支持 UnityFS v8、小端 v22 单 CAB、原始或 LZ4 数据块和未变的 .resS。原有对象改变、内部路径或对象 ID 重叠都会阻止安装。改变 ID 时需在导出器里更新对应引用。

在隔离工作区将作者自己的新增对象导出到 author.bundle，再执行下列命令。原版输入必须保持不变。将返回的 baseSha256、targetSha256 和补丁相对路径写入清单。导出器会重新编码，目标摘要以工具输出为准。

~~~powershell
python tools/bundle/ofcm_rebase.py --base original.bundle --input author.bundle --patch additions.qdp
~~~

先用 validate --json 查看 nativeFiles 的归属与基线，再用玩家端 native plan 对照原件做完整校验。停用任意贡献者后重新 prepare 即可重算。大文件需要为各份展开结果、CAB、合并输出和备份留足临时空间。
