# 内容与聊天 API

## 读取完成注册的内容

纯数据包直接声明内容文件。需要跨包联动的托管 Mod 可以在 `OnLoad` 中订阅 `ContentReadyEvent`。宿主完成全部入口的加载、失败回滚和依赖筛选后发布一次，早于 `OnGameReady`。这样先加载的观察者也能看到后注册的定义。需要共享行为且保留各包身份时，见[可选的内容包前置](MOD_MANIFEST.md#可选的内容包前置)。

```csharp
public override void OnLoad(IModContext context)
{
    context.Events.Subscribe<ContentReadyEvent>(ready =>
    {
        foreach (var entry in ready.Index.ByOwner(context.ModId))
        {
            if (context.Content.TryGet(entry.Id, out var definition) && definition != null)
                context.Logger.Info($"{entry.Kind}: {definition.DisplayName}");
        }
    });
}
```

`Index.All` 按内容 ID 排序，`Find(id)` 和 `ByOwner(modId)` 区分大小写，`ByKind(kind)` 忽略大小写，也支持自定义种类。快照只含归属、ID 和种类，包含入口在加载期动态注册的内容。之后的实时查询使用 `context.Content`。快照不代表服务端已接受该包，也不代表场景已就绪。地图交互需等待对应场景和会话；默认旅行用 `TeleportAsync`，仅对 `data.spotSpawns` 声明的编号使用 `TeleportToSpotAsync`。

## 自动分配内容 ID

新包可以省略内容条目的 `id`。给每项内容一个包内稳定的 `localId`，让 OFCM 生成完整 ID。两位作者可以都把鱼竿叫作 `rod`，只要各自的 `mod.json` 使用不同的 Mod ID。

```json
{
  "content": [
    { "kind": "gear", "gearKind": "rod", "displayName": "溪流竿",
      "item": { "localId": "rod", "categoryId": 3 } },
    { "kind": "item", "localId": "float", "categoryId": 28 },
    { "kind": "fish", "localId": "silver", "mapKeys": ["@lake"] },
    { "kind": "map", "localId": "lake", "sceneName": "author_alpha_lake",
      "data": { "fishRoster": ["@silver"] } },
    { "kind": "marker", "localId": "dock" }
  ]
}
```

在 `example.alpha` 中，这支竿的装备和物品分别是 `example.alpha.auto.gear.rod` 和 `example.alpha.auto.item.rod`。另一个包 `example.beta` 的同名物品是 `example.beta.auto.item.rod`。生成规则为 `<Mod ID>.auto.<小写 kind>.<局部名>`，不取决于时间、文件位置、显示名称或加载顺序。已发布的包请保留原来的显式 `id`，避免更换存档和跨包引用使用的标识。

- 推荐用 1 到 74 个小写字母、数字或下划线作为 `localId`。省略 `id` 和对应的 `systemId`、`fishKey` 或 `mapKey` 时，框架按 `@局部名` 生成包内键。物品模板、鱼种名册和鱼的 `mapKeys` 可以用 `@局部名` 引用同包内容。
- 已有 `systemId`、`fishKey` 或 `mapKey` 时也可只省略 `id`。没有 `localId` 时取对应键并去掉开头的 `@`。装备默认沿用内嵌物品的局部名或系统键。自动 ID 的类型和名称只接受英文字母、数字、下划线和连字符，完整 ID 最长 256 个 UTF-8 字节。同包同类型重名会报错。
- 显式填写的全局键仍指向原内容。相同的原生场景名、场景路径或资源覆盖目标仍可能冲突。独立水域继续遵循[原生场景命名规则](INDEPENDENT_WATERS.md)，保留匹配场景的 `mapKey` 和服务端地点键。
- 客户端与服务端应同时升级再使用省略 ID 的共享文件。服务端会导入自动编号装备的内嵌物品，请勿重复声明该物品。其他种类也可用 `localId` 生成内容 ID。地图内部的 POI、钓点和商店行仍遵循各自的引用规则。

### 运行时顺序号

所有成功注册的内容共用一组 `RuntimeId`。处理完加载失败和依赖回滚后，框架按完整内容 ID 排序（`StringComparer.Ordinal`），从 1 连续编号。托管 Mod 可以用 `ready.Index.Find(id)?.RuntimeId` 查询，也可用 `ready.Index.FindByRuntimeId(number)` 反查，越界返回 `null`。

同一组内容重排后编号不变。增删内容可能改变顺序号，存档和跨端引用请使用稳定 ID。背包中的物品数字编号仍由 OFCM 对照游戏目录和持久化绑定分配。

## 声明式内容文件

内容文件使用 `content` 数组：

```json
{
  "content": [
    {
      "id": "community.example.lake.float",
      "kind": "item",
      "displayName": "Lake Float",
      "systemId": "community_example_lake_float",
      "categoryId": 5,
      "configType": "FloatConfig",
      "configFields": {
        "weightG": "8.5"
      },
      "properties": {
        "buoyancy": "floating"
      },
      "serverAttributes": {
        "tradeable": false
      }
    }
  ]
}
```

`kind=item` 需要 `categoryId` 和物品系统键。可以用上面的 `localId` 自动生成系统键。不要写 `numericId`：
OFCM 在真实游戏物品目录中按稳定顺序为所有已启用 Mod 分配数字 ID，并保存到
`<mods>/.ofcm/content/item-bindings.json`。显式声明会被忽略并记录警告，实际绑定由客户端
通过 `/ofcm/v1/item-bindings` 回传。`configType` 必须是客户端存在的 IL2CPP 配置类型，服务端不会猜测配置结构。

`serverAttributes` 是可选的 JSON 对象，单件声明上限 32 KiB。物品导入和握手保留整数精度，包括嵌套对象和数组中的整数。

安装和握手按 `templateSystemId` 先解析本次内容包内的父物品，再查原版静态目录。父物品可以排在子物品之后，也可以继承另一件物品。子物品按顶层键覆盖属性，同名嵌套对象整体替换。服务端只使用本次输入和静态目录；两处都找不到模板时保留物品自己的属性。同包派生物品展开后的属性合计上限为 32 MiB。循环继承或超过上限会回滚本次物品写入。

## 地图和 POI

示例中的 `sha256` 需要替换为实际场景包的 SHA-256，`unityVersion` 应与构建场景包的 Unity 版本一致。

```json
{
  "content": [
    {
      "id": "community.example.lake.map",
      "kind": "map",
      "displayName": "Community Lake",
      "mapKey": "community_example_lake",
      "sceneName": "community_example_lake",
      "assetBundleFile": "assets/lake.bundle",
      "sceneAssetPath": "Assets/OFCM/Lake.unity",
      "serverLocationKey": "community_example_lake",
      "properties": {
        "sha256": "<bundle-sha256>",
        "unityVersion": "2022.3.62f3",
        "oceanRenderer": "crest"
      },
      "data": {
        "travel": {
          "templateLevelKey": "level_001_lake",
          "defaultSpot": 0
        },
        "spawn": {
          "position": [0.0, 1.2, 0.0],
          "rotation": [0.0, 0.0, 0.0, 1.0]
        },
        "spotSpawns": [
          { "spot": 0, "poiId": "arrival" }
        ],
        "pointsOfInterest": [
          {
            "id": "arrival",
            "kind": "spawn",
            "position": [0.0, 1.2, 0.0],
            "rotation": [0.0, 0.0, 0.0, 1.0]
          },
          {
            "id": "main_dock",
            "kind": "shop",
            "position": [12.5, 1.0, -8.25],
            "interaction": "community.example.lake.shop"
          }
        ],
        "waterRects": [
          { "x": 0.0, "z": 0.0, "sx": 240.0, "sz": 180.0 }
        ]
      }
    }
  ]
}
```

`data` 是稳定信封，不等于 OFCM 已实现所有玩法。碰撞、鱼群、交互组件和碰撞体仍由 Mod 或服务端解释器实现。

地图声明 `assetBundleFile` 后，场景白名单、场景列表和场景加载都会识别该地图。
声明 `properties.oceanRenderer` 可选择 `crest`、`crest-old` 或 `none`，避免
自定义地图套用错误的海洋渲染器。

### 多张地图共存

同一个 Bundle 可以包含多张地图。每张地图单独声明一个 `map`，复用同一个
`assetBundleFile` 和资源摘要，分别填写各自的 `sceneAssetPath`。例如北岸和
南岸可分别使用 `Assets/North/Lake.unity` 和 `Assets/South/Lake.unity`，并
设置不同的 `sceneName`。客户端按 Unity 返回的完整路径选择场景。省略路径时，
包内必须恰好有一个场景文件的短名与 `sceneName` 匹配。找不到场景、匹配不唯一
或无法枚举场景时，加载会停止并记录地图 ID 和原因。游戏缺少
`GetAllScenePaths` 时，OFCM 从已校验的 UnityFS 包中读取流式场景索引。
运行时缺少 `Scene.path` 时，场景就绪回调只接受能唯一识别该场景的名称。
建议不同地图使用不同的场景文件名。

地图 ID、`mapKey`、`sceneName`、`sceneAssetPath` 和 `serverLocationKey`
都可以用来查找地图。比较时忽略大小写并统一斜杠。同一张地图可以重复使用
自己的键。两张地图不能共用任何一个别名。场景就绪回调优先匹配完整路径。
地图未声明路径时按场景名匹配。地图 ID、地图键和服务端地点键可用于订阅，
不能单独触发回调。内置场景只触发未绑定外部 Bundle 的地图回调，即使外部地图的完整场景路径也相同。

双端共用内容文件时，客户端要求在顶层填写 `sceneName` 和显式或自动生成的 `mapKey`。
`serverLocationKey` 和 `sceneAssetPath` 可以写在顶层，也可以放在 `properties` 或 `data` 中。
后两处还接受 `map_key`、`scene_name`、`server_location_key` 和 `scene_asset_path` 旧写法。
同一字段在多处填写时，去掉首尾空白后的非空值必须完全一致；不同地图的别名查找仍忽略大小写。
带 `spot` 的传送请求
和地图鱼种名册依次使用 `serverLocationKey`、`mapKey`、`sceneName`。

### 登记旅行地点

0.9 新建独立水域请使用 [independent 模式](INDEPENDENT_WATERS.md)。它拥有自己的旅行键、场景、钓区和存档位置，可直接前往其他水域。下文的 `templateLevelKey` 属于旧版模板模式。

在客户端和服务端的地图 `data` 里加入相同的 `travel`，重新安装服务端包。
服务端需要声明 `content.maps` 能力。地点键、场景名和模板键长度为 1 到 128，
首字符可用英文字母、数字或下划线，其余字符还可用点和连字符。
服务端只从已安装的包登记地点。客户端握手或单独提供场景 Bundle 无法新增旅行地点。
没有 `travel` 的地图仍可用于原版地点扩展或单独加载场景。

- 新地点使用 `serverLocationKey`，缺省时使用 `mapKey`，并需要独立的 `sceneName`。
  地点和场景不能占用内置地点键。玩家可见的两份声明抢占同一地点或场景时，
  服务端拒绝传送并报告冲突双方。
- `templateLevelKey` 必须是当前模拟器已有的原版地点键。服务端复制其地点数据，
  沿用模板天气计划，再写入新地点键。原版地图表保持不变。鱼种名册、水域、
  商店和玩家位置仍按新地点处理。模板不会自动创建商店、NPC 或世界地图按钮。
- `defaultSpot` 是非负 32 位整数，省略时为 0。它是钓点编号，与世界坐标
  `data.spawn.position` 分开。已登记地图调用 `TeleportAsync` 时由服务端补齐默认钓点。
  显式传入的 `spot` 优先，包括 0。未登记旅行的旧地图省略钓点时仍只回送场景事件。
- 带 `spot` 的传送如果指定了未知地点，会返回 `level_invalid` 并保留原位置。
  玩家范围的地点需要有效绑定。重登时若服务端仍有该地点记录且绑定尚未就绪，
  本次先返回出生地图，保留原存档位置。绑定恢复后再次请求登录定位即可恢复。

### 地图预览与小地图

在地图顶层用 `thumbnailAssetId` 指定列表缩略图。在 `data` 中添加可选的 `mapViews`。
贴图引用已注册的 Texture2D 资源 ID，沿用资源依赖和完整性检查。建议使用 `UiTexture`。
预检会指出 `mapViews` 中误用的 `UiSprite`、`AudioClip` 或按 GameObject 加载的预制体。
普通贴图仍可使用原有的资源声明。列表缩略图 `thumbnailAssetId` 单独解析，可从精灵或纸质地图预制体取图。

```json
{
  "mapViews": {
    "previewAssetId": "community.harbor.asset.preview",
    "minimapAssetId": "community.harbor.asset.minimap",
    "maskAssetId": "community.harbor.asset.mask"
  }
}
```

- `previewAssetId` 让列表按钮先打开等比大图，再选择旅行。省略或运行时读取失败时沿用直接选择。
- `minimapAssetId` 仅用于独立场景。客户端创建本图专用的 MapAsset，省略 `maskAssetId` 时
  只读引用原版 `level_001_lake` 的遮罩。组件或贴图不可用时交回原有加载器。
- 纸质地图仍可独立使用 `maps` 覆盖。声明的资源 ID 找不到时预检会列出缺失项，
  避免误用另一张地图的资源。

### 给独立地图挂载预制体

在独立地图的 `data` 中添加 `sceneObjects`。例如，把灯具挂在场景已有的码头灯柱上。

```json
{
  "sceneObjects": [
    {
      "id": "pier_light",
      "assetId": "community.harbor.asset.lamp",
      "anchorPath": "Harbor/Pier/LampSocket"
    }
  ]
}
```

- `id` 在本图内唯一。`assetId` 引用按 `GameObject` 加载的 `.prefab` 资源。
  `UiSprite`、`UiTexture`、`ItemTexture` 和 `AudioClip` 按声明类型加载，即便路径以 `.prefab` 结尾也不能用于场景物件。引用其他 Mod 时，
  在清单中声明对资源提供方的依赖，确保它先加载。场景物件不要求启用服务端旅行。
- `anchorPath` 从场景根物件开始，用 `/` 分隔，区分大小写。每一级都要唯一。
  同一张地图不能重复占用一个挂点。多个实例可以复用同一份预制体，各自指定不同挂点。
- 客户端只在独立场景激活后创建实例，保留预制体相对于挂点的位置、旋转和缩放。
  切出场景或卸载插件时只清理 OFCM 创建的副本，再次进入时重新挂载。
- 创建前会先解析这张地图的所有挂点和预制体。挂点缺失、重名或实例化失败时，
  客户端记录错误并清理这一批的副本。请避免把已存在于地图里的建筑再次挂入场景。

### 绑定独立地图的出生点

可在带 `assetBundleFile` 和 `data.travel` 的地图中声明 `data.spotSpawns`。
每行把一个无符号 32 位 `spot` 绑定到本图中唯一的 `kind: "spawn"` 兴趣点。
兴趣点使用小写字段 `id` 和 `kind`。两者的值会去除首尾空白；绑定中的 `poiId`
按原值匹配 ID，忽略大小写。例如 `id: "dock"` 可以用 `"Dock"` 引用，不能写成 `" dock "`。
编号由作者分配，不能重复。服务端仍负责选择和保存编号。双端共用内容文件时，
保持默认编号和绑定一致。不要按场景中的标记顺序推断编号。

- `position` 是三个有限的世界坐标。可选 `rotation` 是按 x、y、z、w 排列的四元数。
  OFCM 只取水平朝向，省略时朝向为 0 度。无效坐标、无朝向的旋转或错误引用会阻止注册。
- 声明了落点绑定时，客户端只接受本图 `spotSpawns` 中的编号。传送回包和事件都检查该编号，事件的 `result.spot` 还须与外层 `spot`（如有）一致。
  非空绑定必须包含 `defaultSpot`（省略时为 0）。服务端在写入位置的同一事务内检查已安装地图的编号，拒绝未知编号并保留上次位置。旧图不提供绑定时保持原有行为。单独声明 `data.spawn` 不会移动角色。
- 服务端确认后先给原生切图留出 1.5 秒，已观察到目标场景时不重复加载。
  场景激活后只对该场景内唯一启用的玩家执行一次放置。离开场景、等待超时或
  收到另一张地图的传送确认时，取消旧放置。普通重登不会重放上一次传送。
- 已自行在场景回调中放置玩家的 Mod 应省略 `spotSpawns`，防止重复移动。

### 绑定独立场景中的音效、音乐和 UI

在有 `assetBundleFile` 的地图 `data` 中添加 `sceneMedia`。下面给已有的扬声器设置背景音乐，并替换告示牌图片。

```json
{
  "sceneMedia": [
    {
      "id": "example.harbor.media.theme",
      "assetId": "example.harbor.media.theme",
      "anchorPath": "Dock/Speaker",
      "target": "audioSource",
      "playOnEnter": true,
      "loop": true
    },
    {
      "id": "example.harbor.media.poster",
      "assetId": "example.harbor.media.poster",
      "anchorPath": "Dock/Canvas/Poster",
      "target": "rawImage"
    }
  ]
}
```

| `target` | 已有组件与属性 | 资源 `assetKind` | Unity 对象 |
| --- | --- | --- | --- |
| `audioSource` | `AudioSource.clip` | `AudioClip` | AudioClip |
| `image` | `Image.sprite` | `UiSprite` | Sprite |
| `rawImage` | `RawImage.texture` | `UiTexture` | Texture2D |

- `id` 在本地图内唯一，忽略大小写。`assetId` 必须指向独立资源，不接受原生替换声明。跨 Mod 使用时在清单中依赖提供方。复用同一资源时给每个挂点单独的 `id`。
- `anchorPath` 从当前独立场景的根开始，逐级精确匹配。每一级和最终指定的组件都必须唯一。同一条路径的同一种组件只允许一条绑定。组件必须已随场景加载，不能依赖稍后由 `sceneObjects` 挂入的实例。
- 只有 `audioSource` 可写 `loop` 和 `playOnEnter`。省略 `loop` 时沿用原设置。默认只让原先在播放的音源播放新片段，适合保留由事件触发的音效。背景音乐可指定 `playOnEnter: true`，让已启用的音源在绑定时播放。音量、空间定位和混音器沿用场景配置。
- 注册时检查声明、引用及类型。进入地图后若组件缺失、重名或实际资源类型不符，客户端记录地图、绑定、路径与资源 ID，跳过该条。切换场景或卸载插件时，仍由 OFCM 控制的值会还原，其他脚本后来换上的资源会保留。离开场景时不重新播放旧音乐。再次进入时重新按场景实例定位。
- 作用范围限于当前独立地图，不会按名称搜索全局界面、其他场景或常驻音乐播放器。

### 水域、天气与场景环境

以下字段放在地图的 `data` 中。将 `travel` 和 `waterRects` 同步到服务端，`environment` 只由客户端使用。

```json
{
  "travel": { "templateLevelKey": "level_001_lake", "defaultSpot": 0 },
  "waterRects": [{ "x": 10, "z": -20, "sx": 64, "sz": 48 }],
  "environment": { "fog": true, "fogDensity": 0.015, "ambientIntensity": 1.1, "reflectionIntensity": 0.7 }
}
```

- `waterRects`（兼容 `waterBounds`）控制服务端抛竿距离判定。`x`、`z` 是世界坐标中心，`sx`、`sz` 是完整宽度和深度。四个值必须有限，尺寸必须大于零。也可按服务端位置键嵌套，如 `{"lake_a":[...]}`。没有声明时保留原版静态判定。水面的可见几何和碰撞由场景提供。
- `travel.templateLevelKey` 选择已知的原版气候及地图模板。服务端按当前时间生成天气，发给玩家的预报和判鱼使用同一份时序。场景名称与服务端位置键可以不同，水域、天气和名册都按对应位置读取。
- `environment` 仅对独立场景 Bundle 生效。`fog` 是布尔值，`fogDensity` 和 `reflectionIntensity` 范围为 0–1，`ambientIntensity` 范围为 0–8。各字段均可省略。OFCM 在场景激活时设置一次，之后的动态天气仍能改变效果。切图时不会把上一场景的参数写进下一张图。插件卸载时仅还原当前场景中仍保持 OFCM 设置的值。
- 服务端只认已安装的模板和传送点。客户端调整光照和雾不会改变服务端天气或鱼种权重。

## 鱼类与地图名册

新鱼包优先使用 [独立预制体](SDK.md#制作独立鱼包)。鱼种、鱼族和单体模型分别注册，鱼种通过 modelAssetIds 指向两个 FishModel 内容 ID。给模型的 properties.fishRole 分别填写 family 和 model。显式覆盖已有资源时沿用 sourceBundle 和 sourceAssetId，不能同时指定 fishRole。


`kind=fish` 会进入客户端的强类型 fish 目录，并由服务端投影为玩家绑定的
鱼种参数。鱼类可以声明 `fishKey` 或使用自动生成的鱼种键。除明确导出的鱼种外还需要至少一个 `mapKeys`。`weight` 是该鱼在
这些地图中的基础权重。

```json
{
  "content": [
    {
      "id": "community.example.mahi_mahi",
      "kind": "fish",
      "fishKey": "mahi_mahi",
      "displayName": "鲯鳅",
      "mapKeys": ["level_local_example"],
      "weight": 12,
      "minWeightG": 1000,
      "maxWeightG": 200000,
      "trophyWeightG": 140000,
      "trophyLineG": 140000,
      "superTrophyLineG": 200000,
      "rarity": 2,
      "lengthK": 0.036,
      "lengthP": 0.34,
      "modelAssetIds": ["community.example.asset.fish.mahi_mahi"],
      "baits": ["pilkerlures_2658"]
    }
  ]
}
```

扩展鱼的 `trophyWeightG`、`trophyLineG`、`superTrophyLineG` 分别表示达标、奖杯和蓝冠线，单位为克。
重量抽样与结算共用这些线。省略奖杯线时先取达标线，两者都省略时奖杯线为 1600 克。
省略达标线时取奖杯线的 17.3% 并四舍五入；省略蓝冠线或蓝冠线不高于奖杯线时，取奖杯线的 5/3 并向下取整。
例如只填 `"trophyLineG": 1000` 时，三档分别为 173、1000 和 1666 克。上例前两档同为 140000 克，达到该重量即进入奖杯档。

地图也可以用 `data.fishRoster` 精确声明名册及服务端权重。条目既可以是
鱼种字符串，也可以是 `{"fishKey":"...","weight":...}`。服务端只对当前
玩家绑定的内容包可见，不会写上游只读静态库。

服务端按数组下标报告无效条目，例如 `fishRoster[1]` 指第二条。旧版的本地条目也可用 `fish_key`、`systemId` 或 `id`；局部名按地图所属 Mod 展开。跨包引用仍需提供 `providerModId` 和 `fishKey`。

```json
{
  "fishRoster": [
    { "fishKey": "mahi_mahi", "weight": 12 },
    { "fishKey": "cobia", "weight": 4 }
  ]
}
```

### 引用其他作者的鱼包

供方在客户端和服务端鱼种定义里设置 `"properties":{"exportFish":"true"}`。仅供其他地图选用的鱼可以省略 `mapKeys`。例如供方 Mod `author.fish` 声明 `fishKey` 为 `@silver`，地图作者在 `mod.json` 顶层的 `dependencies` 数组加入 `author.fish`，再在两端地图的 `data` 中声明以下名册。

```json
{
  "fishRoster": [
    { "providerModId": "author.fish", "fishKey": "@silver", "weight": 2.5 },
    { "fishKey": "perch", "weight": 1 }
  ]
}
```

`@silver` 按供方的 Mod ID 展开。省略 `providerModId` 时，局部名称仍按地图作者展开，原有完整键和字符串写法保持兼容。不要重复列出导入的鱼种。显式导入要求正数权重，省略时为 1。显式地图权重优先于鱼包的 `mapKeys` 默认权重。

同一 Mod 的 `mapKeys` 可写地图 ID、`mapKey`、场景名或服务端地点键。例如地图键为 `lake`、服务端地点为 `lake_level` 时，`"mapKeys":["lake"]` 将鱼加入 `lake_level`。指向原版或其他 Mod 时请写实际地点键。

整套预检、实际加载及服务器安装都会检查导出。服务器按当前安装版本和玩家可用范围取名册，客户端握手内容仅对本次绑定的摘要生效。玩家缺少地图指定的供方时，旅行会返回 `map_fish_provider_unavailable`、供方 ID 和鱼种键。服务端更新时请应用 OFCM 迁移 0010，并重新加载两端对应的包。

## AssetBundle

Bundle 必须带有完整性属性：

```json
{
  "sha256": "<64-char lowercase SHA-256>",
  "unityVersion": "2022.3.62f3",
  "allowMonoBehaviour": false,
  "bundleName": "example_models",
  "cabNames": "CAB-0123456789abcdef0123456789abcdef",
  "bundleDependencies": "shared-assets.bundle"
}
```

以上字段放在 `properties` 中。用 SDK 从成品读取内部名称。旧包可省略名称。预检会尝试从 UnityFS 目录和资源索引中读取内部名称。声明与可读取的名称不符时会拒绝该包。
`bundleDependencies` 记录 Unity 依赖名称。要让 OFCM 先加载所需资源，请在资源或地图声明的顶层填写 `"dependencies": ["example.shared.base"]`，跨 Mod 还要在清单中依赖提供方。
SDK 检查 PPtr 并默认拒绝 MonoBehaviour。运行时按依赖顺序加载并核对 SHA-256 和 Unity 版本。

地图声明了 `assetBundleFile` 和 `sceneAssetPath` 时，场景从已加载的 Bundle
运行，不再要求写入 `globalgamemanagers`。同步加载、异步加载和
`Resources.Load<T>` 的原游戏资源请求都可以重定向到 OFCM Bundle。
`assetKind: "FishModel"` 可替换鱼类家族模型：

```json
{
  "id": "community.example.asset.fish.mahi_mahi",
  "kind": "asset",
  "assetKind": "FishModel",
  "bundleFile": "assets/fishes.bundle",
  "assetPath": "mahi_mahi",
  "sourceBundle": "fishes",
  "sourceAssetId": "mahi_mahi",
  "properties": {
    "sha256": "<64-char lowercase SHA-256>",
    "unityVersion": "2022.3.62f3"
  }
}
```

纸地图和小地图纹理使用 `assetKind: "MapThumbnail"`。`sourceAssetId` 应填写
原游戏请求的 `PaperMapAsset`/`MapAsset` ID，例如地图场景键：

```json
{
  "id": "community.example.asset.map.thumbnail",
  "kind": "asset",
  "assetKind": "MapThumbnail",
  "bundleFile": "assets/maps.bundle",
  "assetPath": "level_local_example",
  "sourceBundle": "maps",
  "sourceAssetId": "level_local_example",
  "properties": {
    "sha256": "<64-char lowercase SHA-256>",
    "unityVersion": "2022.3.62f3"
  }
}
```

## 原生商店货架

`kind:"shop"` 既可用于 OFCM 自定义商店，也可映射到原版 `22/1` 商店列表和 `22/2/3` 购买路径。映射时使用 `properties.nativeStoreId`，内容 ID 仍必须属于 Mod 命名空间：

```json
{
  "id": "community.example.shop.tool_store_901",
  "kind": "shop",
  "displayName": "Industrial Goods",
  "properties": {
    "nativeStoreId": "tool_store_901"
  },
  "data": {
    "items": [
      {
        "id": "example_item",
        "itemId": "example_item",
        "silver": 1200,
        "gold": 8,
        "stock": 25
      }
    ]
  }
}
```

存在该映射时，原生商店列表和购买价格都从当前玩家绑定的 OFCM 内容解析，不使用原版 `shop_item` 行。`silver` 与 `gold` 可同时存在；`stock` 是展示余量，当前本地商店模型不扣减库存。单个商店数据上限为 8 MiB，适合迁移大型原生货架。

同一 Mod 的服务端内容文件中，如果物品声明了 `"systemId":"@float"`，货架可以写 `{"id":"sale","itemId":"@float","price":50}`。购买使用 `sale`，发货使用该物品展开后的系统编号。没有单独的 `id` 时保留 `@float` 作为购买行编号。引用其他 Mod 的物品请使用完整系统编号。

## C# 内容注册

```csharp
context.Content.Register(
    "community.example.lake.note",
    "note",
    "Lake Note",
    new Dictionary<string, string> { ["category"] = "lore" },
    "{\"text\":\"The lake is calm.\"}");

context.Content.RegisterItem(item);
context.Content.RegisterGear(gear);
context.Content.RegisterMap(map);
context.Content.RegisterAsset(asset);
context.Content.RegisterFish(fish);
```

注册内容必须使用该 Mod 的命名空间。内容在 Mod 作用域内可查询、哈希和回滚。

## 地图运行服务

```csharp
foreach (var poi in context.Maps.GetPointsOfInterest("community_example_lake"))
{
    context.Logger.Info($"{poi.Kind}: {poi.Id}");
}

var ready = context.Maps.RegisterSceneReadyHandler(
    "community_example_lake",
    ctx => context.Logger.Info($"Scene ready: {ctx.Scene.Name}"));

var teleport = await context.Maps.TeleportAsync("community_example_lake");
```

在 Mod 初始化时注册一次回调。传送请求完成时场景可能还在加载；如需提前取消订阅，调用 `ready.Dispose()`，否则由宿主在 Mod 卸载时清理。

`TeleportAsync` 和 `InteractAsync` 通过服务端 RPC 返回意图结果；客户端不会自行修改权威位置或库存。

### 钓鱼快照 RPC

托管 Mod 可调用内置方法 `ofcm.fishing.snapshot` 读取当前玩家最多三根竿的服务端权威状态：

```json
{
  "at": 1797044747,
  "rods": [
    {
      "slot": 1,
      "state": "fighting",
      "gear": "<rod-guid>",
      "fish": "<fish-guid>",
      "species": "pike",
      "grade": 3,
      "weight_g": 4200,
      "length_m": 0.81,
      "depth_cm": 245,
      "stamina": -1
    }
  ]
}
```

`state` 为 `idle`、`waiting`、`fighting` 或 `done`。服务端不伪造客户端模型体力，
无法读取时 `stamina` 返回 `-1`。该内置 RPC 不要求 Mod 提供 sidecar，但 Mod 仍必须完成
OFCM 握手并包含在玩家内容绑定中。

### 自产物品领取 RPC

需要动态生成装备、零件或其他物品的 Managed Mod，可在 Manifest 中声明 `items.grant` 能力，并在客户端重启、物品定义完成握手后调用 `ofcm.items.grant`：

```json
{
  "itemId": "community.example.factory.item.generated_rod",
  "container": "backpack",
  "count": 1
}
```

约束：

- `request.ModID` 必须等于该物品内容定义的所属 Mod。
- 只能领取当前玩家绑定内容包中的 `kind:"item"`，不能领取原版静态物品或其他 Mod 的物品。
- 公共 RPC 只允许放入 `backpack`，单次最多 10 件。
- 服务端通过核心 `GrantModItem` 创建物品并推送客户端物品树，客户端不能自行宣布发放成功。
- 工厂生成的新物品必须先重启客户端完成内容注册与 numeric ID 绑定，再执行 `claim`。

该能力适合“生成物领取”；普通固定商品仍应使用 `kind:"shop"` 和 `ofcm.shop.buy`。

### 地图传送

`ofcm.map.teleport` 的 payload 为 `{"mapId":"..."}`，可选携带 `"spot":<钓点序号>`：

- 带 `spot`：gateway 校验归属后经隧道转发，gameserver `TeleportOfcmPlayer`
  在事务内免旅费落位（写位置 + 游程状态），并回推带 `teleported:true` 的
  SSE。声明了 `spotSpawns` 的地图由 OFCM 在场景就绪后放置玩家，使用自定义回调的地图可自行处理。
  参考样例 `client/samples/Rf4.Ofcm.MapTeleportSample`。
- 不带 `spot` 时，已登记的旅行地点使用服务端的 `defaultSpot` 走上述流程。
  未登记的地图仅回推场景请求，返回 `{"queued":true}`。对客户端声明了
  `data.travel` 的地图，这种回显会让 `TeleportAsync` 返回 `Ok=false`。

客户端正在等待地图面板或聊天命令发起的旅行时，只处理目标地图的切图事件。
显式指定的钓点（含 `0`）也必须匹配；未指定时接受服务端选定的钓点。
没有待确认请求时，服务端仍可主动发起切图。

在聊天框输入 `!map` 或 `!ofcm maps` 打开 OFCM 地图面板，每页 6 张。
关闭 `EnableDefaultOverlay` 或面板不可用时，命令改为输出文字列表。
也可直接输入 `!map <地图 ID 或地图键> [spot]`。指定编号必须已在目标图的 `spotSpawns` 中绑定，编号 0 有效。SDK 使用 `Maps.TeleportToSpotAsync(mapId, spot)`。服务端返回的编号必须与请求一致。

进入独立地图后，输入 `!ofcm places` 查看当前场景的地点。先按声明顺序列出 NPC、商店和有交互的兴趣点，再按编号列出传送点。也可以用 `!ofcm places <序号> [商店页码]`，序号和页码从 1 开始。以下条目放在客户端和服务端同一地图的 `data.pointsOfInterest` 中。

```json
[
  {"id":"guide","kind":"npc","properties":{"onMap":true,"displayName":"向导","prompt":"从码头可前往营地。"}},
  {"id":"dock","kind":"shop","properties":{"displayName":"码头商店","shopId":"author.lake.shop.dock"}}
]
```

`onMap: true` 和带 `shopId` 的商店会校验服务端保存的地图、所属 Mod 和场景。这里提供地图级服务，不检查玩家与物件的距离。商店需 `content.items` 和本 Mod 的服务端 shop 定义。打包和安装阶段会核对旅行配置、兴趣点 ID、货架归属和小写的 `data.items` 数组。每行是一个对象，`id`、`itemId`、`systemId`、`currency` 用字符串，`price`、`silver`、`gold` 用整数。这些购买字段名区分大小写。购买时依次取 `id`、`itemId`、`systemId` 中首个去掉首尾空白后的非空值作为行号。同一货架的行号跨页唯一，比较时忽略大小写。不同报价可以用不同的 `id` 指向同一个 `itemId`。错误中的 `items[4]` 表示第 5 件商品。升级后已移除的地点与货架不再从旧握手中恢复。服务端从兴趣点读取货架 ID，每页返回四件商品。关闭默认 UI 时可在聊天框查看并用 `!ofcm buy <shopId> <商品行 ID> [数量]` 购买。购买沿用独立的服务端交易规则。没有 `shopId` 的旧兴趣点继续发送交互提示。

商品的购买行 ID 取 `id`、`itemId`、`systemId` 中首个非空值。按钮和聊天命令使用完整编号，允许使用 `preview_` 前缀。只想展示而不提供购买按钮时，省略三个标识字段。图标仍按 `itemId`、`systemId`、`id` 的顺序查找。

在 OFCM 商店面板中，一行商品的购买请求尚未结束时，再点同一行只提示正在处理。其他商品、商店和 Mod 仍可操作。该次请求结束后，下一次点击会发起新订单。

- `Server` 表示客户端声明了 `data.travel`。客户端先检查场景包，再请求传送。
  只有收到 `teleported:true` 且地图 ID、地点键和场景名都匹配的事件后，
  OFCM 才加载独立场景。若服务端已确认位置但 15 秒内仍没有事件，
  客户端提示重新连接以同步位置。
- `Local` 表示没有旅行声明，命令只在本地请求加载场景，不会写入服务端位置。
- `thumbnailAssetId` 可引用 Sprite、Texture2D 或带有
  `PaperMapAsset.texturePapermap` 的预制体。校验时会拒绝本包或依赖包中明确按 `AudioClip` 加载的缩略图。只读取当前页的图片。
  图片无法显示时仍可用文字按钮选择地图。

服务端 Mod 可以声明 `player.teleport` 能力（写入 `server.capabilities`）：
绑定该 Mod 的玩家在原版 1/14 切图时跨湖免旅费（`settleTravelTx` 免旅费通行）。

## 聊天命令

```csharp
context.Chat.Register(
    "hello",
    command => ChatCommandResult.HandledLocal(
        $"Hello {string.Join(' ', command.Arguments)}"),
    description: "Example OFCM command",
    aliases: new[] { "hi" },
    usage: "!hello [text]");
```

命令默认吞掉原文；返回 `HandledAndForward` 时保留原聊天。注册随 Mod 卸载自动注销。

## RPC 与 SSE

```csharp
var result = await context.Rpc.CallAsync(
    "community.example.lake.status",
    "{}");

using var subscription = context.Rpc.Subscribe(
    "ofcm.shop.open",
    evt => context.Logger.Info($"{evt.ModId}: {evt.PayloadJson}"));
```

RPC 只接受已绑定登录 token、已协商的内容哈希和已批准的能力。SSE 事件按用户和 Mod 过滤。

服务端推送示例包括：

- `ofcm.notification`
- `ofcm.shop.open`：带 `mapId` 和 `poiId` 的独立地图商店回包在客户端主线程核对当前场景。
  若玩家已离开该资源包地图，客户端会跳过通知和面板展示（含翻页）。普通商店和内置地图沿用原流程。
- `ofcm.map.teleport`
- `ofcm.interaction.prompt` 和 `ofcm.map.poi.interact`：带 `onMap: true` 的 NPC、商店及关联货架的商店
  只在玩家仍处于对应的独立地图时通知 Mod、打开面板或显示提示。允许跨图的提示沿用原流程。
- `ofcm.state.snapshot`
- `ofcm.chat.message`

客户端 UI 默认只提供回退面板；原生商店/鱼市/咖啡厅/工坊页面需要客户端版本能力探测，不能依赖固定混淆字段。

内容型服务端段（`server.runtime: "none"` + `contentFiles`，无 sidecar 可执行文件）同样合法：
安装时由服务端把 `kind:"shop"` / `kind:"map"` / `kind:"item"` 内容落库，供购买与解析使用。
参考样例 `client/samples/Rf4.Ofcm.RemoteShopSample`。
