# 开发一个独立水域

在 API 0.9 中，水域自己拥有选图入口、场景、位置、钓区和服务。玩家可从任何已开放的目的地直达，或从一个作者的水域直接前往另一个作者的水域。地图包提供场景、美术和声明；框架负责选图、旅行回执、出生点、加载画面、地图定位和退场清理。

## 构建时检查场景

SDK 的 `unity/` 目录（源码树为 `sdk/unity/`）包含可选的场景检查器和 BC7 贴图工具。按该目录的 README 将脚本放在内容工程的 `Assets/Editor/`，在保存并重新打开场景后，检查平面栈桥上的落脚点、通路、柜台交互距离、灯组和载具停放位置。客户端使用同一套灯组与下车落点判定。发布给玩家的包只包含声明和烘焙后的资源。

## 从一张图开始

1. 使用 SDK 创建双端内容包，清单设为 `apiVersion: 0.9.0`。客户端使用 `declarative`，服务端使用 `none` 并启用 `content.maps`。两侧 `contentFiles` 引用同一份地图数据，服务器和网关都升级到配套版本。
2. 选择一个唯一的 `level_` 键。`mapKey`、`sceneName` 和 Unity 场景文件名（去掉扩展名）相同；`level_` 后是 1–90 个英文字母、数字、下划线或连字符。另显式声明 `serverLocationKey`，可与 `mapKey` 相同。每个包的地图 ID、地点、场景和资源别名都要避免与其他包冲突。
3. 使用 Unity 2022.3.62f3 的 Windows x64 单场景 Bundle：保留类型树，一个 Terrain，引用随包共享资源和 Unity 默认资源。场景和共享资源只放数据，排除脚本和 MonoBehaviour。场景根对象下放一个名为 `Land` 的出生标记，世界坐标与 `data.spawn.position` 一致；可用 `properties.landing` 选择其他标记。`sceneAssetPath` 填原始 `Assets/...unity` 路径，`assetBundleFile` 填包内相对路径，`properties` 写入 `sha256` 和 `unityVersion`。
4. 用 `assetKind: "MapThumbnail"` 注册本包的地图贴图，设置 `properties.chartAssetId`，可另设 `properties.minimapAssetId`。预览使用 `thumbnailAssetId` 和 `data.mapViews.previewAssetId`，小地图使用 `data.mapViews.minimapAssetId`。请为加载页提供不透明的图片。选图页的四项评分可写成 `properties.techniqueRatings: "4,6,8,0"`，每项 0–10。

下面是地图 `data` 的结构示例。示例只使用一种内置鱼。坐标以米为单位，`x,z` 是中心，`sx,sz` 是全宽和全高；出生点、贴图和实际地形应使用同一组坐标。

```json
{
  "travel": { "mode": "independent", "defaultSpot": 0 },
  "spawn": { "position": [120, 1, 88], "rotation": [0, 0, 0, 1] },
  "pointsOfInterest": [
    { "id": "Land", "kind": "spawn", "position": [120, 1, 88], "rotation": [0, 0, 0, 1] }
  ],
  "spotSpawns": [{ "spot": 0, "poiId": "Land" }],
  "waterRects": [{ "x": 120, "z": 100, "sx": 200, "sz": 160 }],
  "fishRoster": [
    { "fishKey": "zoarces_v", "weight": 10,
      "habitat": { "source": "native", "depthM": [0.7, 10], "activity": [1, 1, 1, 1, 1, 1], "rainFactor": 1 } }
  ],
  "waterRuntime": {
    "version": 1,
    "dryRects": [{ "x": 120, "z": 88, "sx": 4, "sz": 6 }],
    "zones": [
      { "id": "west", "x": 70, "z": 100, "sx": 100, "sz": 160, "depthM": 3, "weights": { "zoarces_v": 1 } },
      { "id": "east", "x": 170, "z": 100, "sx": 100, "sz": 160, "depthM": 6, "weights": { "zoarces_v": 1 } }
    ]
  }
}
```

此模式使用免费直达，省略 `fareSilver` 或填写字符串 `"0"`。旧版 `travel.templateLevelKey` 和 `properties.hostLevel` 属于其他旅行路径。`waterRects` 只给一个矩形，`zones` 给 1–128 块矩形，恰好覆盖整张图，可共享边线。`dryRects` 与 `islands`（圆心 `x,z` 和 `radius`）合计最多 512 个，先判陆地再判钓区。地图的 `data` 上限为 512 KiB。

## 可选能力

- **鱼种。** `habitat.source` 为 `native` 或 `pack`。名册启用栖息信息时，每种鱼需要适宜深度范围、六段活跃系数和降雨系数，至少一个钓区的 `weights` 引用它。固定依赖别的作者时，使用 [providerModId 和直接依赖](CONTENT_API.md#引用其他作者的鱼包)。开放式整合包使用[对象投放](PLACEMENTS.md)，由世界管理员选择鱼种、目的地和具体钓区。海淡水标签只用于检索。
- **深度与天气。** `waterRuntime.grid` 使用 `x,z,step,width,height,depthCM`。`x,z` 为最小坐标，采样按 +X 后 +Z 排列，`depthCM` 为有符号 16 位小端厘米的 Base64，水深为正，覆盖完整地图。省略时使用钓区的 `depthM`。`climate` 包含 `version: 1` 和 1–31 个整天的 `hours`；每小时依次填气温、云量、雨、雷、风速（km/h）、风向、雾、水温状态。
- **商店。** 在 `waterRuntime.services` 写 `version: 1`、`marketPercent`（1–500）及 `paperItemId`（无管理处时用空字符串）。`shop` 点位的 `properties.shopId` 指向本包的 `shop` 对象，其 `properties.waterMapId` 指向地图 ID，`nativeStoreId` 等于商店 ID。`market` 与 `workshop` 分别使用 `fishmarket` 和 `repair` 交互。外部商品由管理员指定柜台。
- **载具。** `waterRuntime.transport` 包含 `version: 1` 和 `vehicles`，每辆填写 `node,name,kind,x,z,yaw`，`kind` 取 `atv` 或 `skiff`。美术节点由场景提供。SDK 的 `unity/Shared/` 提供灯组检查和安全下车点探测，可在作者自己的 Unity 编辑器工程复用。

## 入场前核对

先用 `ofcm-dev check <包目录> --json` 检查单包，再用 `ofcm-dev validate <Mods目录> --json` 检查整套组合。`waters` 展示实际地点、图件、鱼种、钓区数、柜台和载具；`runtime.requirements` 展示每个包需要的客户端和服务端能力。独立水域自动要求双端 `map.primary@1` 和服务端 `water.habitat@1`，声明服务或载具会分别增补双端 `water.services@1`、`vehicle.seat@1`。附加功能可通过清单顶层 `requiresRuntime` 的 `client` 和 `server` 字符串数组显式声明。

第一次进入时，适配器从玩家自己的 4.0.25034 文件读取通用控制器布局，只在本机将它与作者场景合成为独立的活动场景。其他旅行地点保持原样。`BepInEx/cache/OFCM/water/` 只用于本机缓存。发布时只打包作者的输入文件。
