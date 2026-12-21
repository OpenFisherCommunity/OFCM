# 开发一个独立水域

在 API 0.9 中，水域自己拥有选图入口、场景、位置、钓区和服务。玩家可从任何已开放的目的地直达，或从一个作者的水域直接前往另一个作者的水域。地图包提供场景、美术和声明；框架负责选图、旅行回执、出生点、加载画面、地图定位和退场清理。

## 地图安装与联动验收

地图作者用这条流程检查发布包，服主用它验收安装和升级。先为同一世界部署配套的网关、游戏服和后台，客户端与服务端启用同版内容。只使用现有声明能力的新地图无需单独修改 RF4SS 源码或静态水域表。

```mermaid
flowchart TD
    A["OFCM 安装并启用地图 Mod"] --> B["校验地图声明、版本、依赖和位置键"]
    B --> C["按提示重启服务组，游戏服扫描已启用的独立水域"]
    C --> D["RF4SS 后台通过 OFCM 适配层自动列出水域"]
    D --> E["管理鱼种、鱼口与权重"]
    D --> F["使用生态分布编辑器查看水深与地形底图"]
    C --> G["玩家进入地图"]
    G --> H["公共聊天与上鱼播报"]
    G --> I["抛竿、鱼种抽取与结算"]
    G --> J["商店、鱼市与维修工坊"]
    G --> K["码头购票与载具授权"]
    G --> L["传送与重登恢复"]
    C --> M["升级、禁用或卸载后重新扫描"]
    M --> N["核对角色、物品、票据和人工配置"]
```

后台读取当前启用的服务端定义。**无需玩家先登录，也无需管理员先编辑水域，玩家便可进入。** 上图列出完整验收范围。纯钓鱼图可以省略商店、码头、载具和传送等可选能力。

| 阶段 | 谁负责 | 如何验收 |
| --- | --- | --- |
| 安装前 | 地图作者与 OFCM | 检查两端内容版本、依赖、场景与出生点。地图 ID、`mapKey` 和 `serverLocationKey` 应避免冲突。地点键跨版本保持稳定。 |
| 首次扫描 | OFCM 服务端与 RF4SS 后台 | 无人登录时刷新水域页，按名称或地点键能找到唯一条目。检查鱼种数和基础权重。只在客户端装包不会登记后台水域。 |
| 生态底图 | OFCM 解析格网，后台呈现 | 有 `waterRuntime.grid` 时核对原点、岸线、水深和钓区。无格网时仍可管理鱼种。游戏纸图和后台格网底图分别配置。 |
| 鱼口与结算 | OFCM 提供有效名册，RF4SS 判鱼并结算 | 添加一条合法原生鱼，下一竿检查候选。禁用后不再选中，恢复默认移除追加项。用正确的饵与钓区测试结算，重复请求不得多发鱼。 |
| 联机 | RF4SS 公共频道 | 同图同区两人双向发言，换区和重登后复查。上钩与钓获通知依赖服务端的播报能力和设置，不依赖角色可视化插件。 |
| 柜台与载具 | 地图声明服务点，服务端核验交易及驾驶 | 有柜台时测试购买、卖鱼、维修和异图拒绝。声明收费载具前须确认配套版本支持购票和验票，再测无票拒绝、到期及重登。仅声明载具不会自动生成售票系统。 |
| 旅行与恢复 | OFCM 客户端与游戏服 | 核对出生点、已声明的传送目的地及返回原图。退出到登录页后重新登录，检查地点与背包绑定。现场选点界面取决于客户端和地图实现。 |
| 更新与移除 | 服主与 OFCM | 升级前备份。换版改名后只显示当前版本，禁用或卸载后隐藏条目。比对角色、已购物品、已有票据和人工配置，再用相同地点键重装核对。停用地图不等于恢复鱼种默认值。 |

**排查顺序**　看不到水域时，先核对服务端是否启用地图、是否完成扫描、后台是否连接同一世界，再查 `GET /api/fish/areas`。能看到地图却没有鱼时，先查 `GET /api/fish/config?loc=<地点键>`，再检查实际抛竿的分区、深度、饵料和启停状态。详见[安装后关联水域后台](#安装后关联水域后台)与[服务端部署](SERVER_OVERLAY.md#独立水域后台)。

## 传送落点与场景标记

除 `properties.landing`（默认 `Land`）指定的出生标记外，仅用于传送落点的 `spawn` 点可直接使用地图中已校验的坐标。场景里已有同名标记时仍核对位置，允许误差为 0.1 米。商店、工坊和鱼市等交互点必须保留实体标记。载具初始化失败时会记录原因并提示玩家，步行和其他水域服务可以继续使用。

## 构建时检查场景

SDK 的 `unity/` 目录（源码树为 `sdk/unity/`）包含可选的场景检查器和 BC7 贴图工具。按该目录的 README 将脚本放在内容工程的 `Assets/Editor/`，在保存并重新打开场景后，检查平面栈桥上的落脚点、通路、柜台交互距离、灯组和载具停放位置。客户端使用同一套灯组与下车落点判定。发布给玩家的包只包含声明和烘焙后的资源。

## 多码头售票与登乘

独立水域在 `waterRuntime.services.ticketItemIds` 中为每种载具指定一个票据物品。快艇使用 `skiff`，摩托车使用 `atv`。付费水域必须有管理处和纸质地图，票种集合必须与载具类型集合一致。票据须为 39 类物品，配置字段和服务端属性中的 `dhaenhabecc` 均须为本水域地点。服务端属性 `gloegohmand` 为 1 到 10080 的整数（游戏分钟），按单张出售。免费驾驶的地图应省略 `ticketItemIds`，不能填 `null` 或空对象，也不能设置 `boatstation` 售票亭。

为每个售票亭使用独立兴趣点 ID，将 `kind` 设为 `shop`，`interaction` 设为 `boatstation`，`properties.shopId` 指向同一专用商店。该商店必须售齐全部声明票种，且只能出售这些票。未设专用售票亭时，由管理处售齐全部声明票种。两种模式下，其他柜台均不得上架这些票。管理处继续出售纸质地图，保留其 `shopId` 可使已登账的票据在移动售票点后继续使用。

购买和写入凭据在同一事务完成。首次成功登乘开始计时，停靠、换码头和重新登录均沿用原有效期。续租心跳不会启用下一张票。早期没有购买凭据的背包物品不会自动转换为已付款凭据。

客户端插件通过程序集元数据 OFCM.WaterFeature 声明 boatstation，供 HUB 在启动前只读核对售票亭能力。仍需配套服务端执行票据校验。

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

此模式使用免费直达，省略 `fareSilver` 或填写字符串 `"0"`。旧版 `travel.templateLevelKey` 和 `properties.hostLevel` 属于其他旅行路径。`waterRects` 只给一个矩形，`zones` 给 1–128 块矩形，恰好覆盖整张图，可共享边线。`dryRects` 与 `islands`（圆心 `x,z` 和 `radius`）合计最多 512 个，先判陆地再判钓区。地图的 `data` 上限为 1 MiB。

## 驾驶与拖钓

独立水域的快艇和四轮车共用 E 键登乘，空格制动，停稳后按 E 起身或下车。快艇可在驾驶位与甲板间切换，靠岸时需要附近有足够的落脚空间。遇到无法脱困的情况可按住空格和 R 回收载具。

同时提供 `BowDeck`、`MotorPort` 和 `MotorStarboard` 节点的双机快艇会生成两个竿架。在船上完成抛投后按主键盘或小键盘的 0 放竿，按 J 切换慢速拖钓。切换窗口或打开聊天会清除手动驾驶输入，慢速拖钓仍可维持。会话失效时触发制动。

驾驶请求由客户端和服务端配套处理。首次驾驶使用 drive，随后用 renew 延长同一节点的有效驾驶状态，停车使用 park。续期不能激活过期或其他载具的驾驶状态。快艇允许同水域已放入竿架的钓组随船继续，四轮车仍要求先收回钓组。

## 可选能力

- **鱼种。** `habitat.source` 为 `native` 或 `pack`。名册启用栖息信息时，每种鱼需要适宜深度范围、六段活跃系数和降雨系数，至少一个钓区的 `weights` 引用它。固定依赖别的作者时，使用 [providerModId 和直接依赖](CONTENT_API.md#引用其他作者的鱼包)。开放式整合包使用[对象投放](PLACEMENTS.md)，由世界管理员选择鱼种、目的地和具体钓区。海淡水标签只用于检索。
- **深度与天气。** `waterRuntime.grid` 使用 `x,z,step,width,height,depthCM`。`x,z` 为最小坐标，采样按 +X 后 +Z 排列，`depthCM` 为有符号 16 位小端厘米的 Base64，水深为正，覆盖完整地图。省略时使用钓区的 `depthM`。`climate` 包含 `version: 1` 和 1–31 个整天的 `hours`；每小时依次填气温、云量、雨、雷、风速（km/h）、风向、雾、水温状态。
- **商店。** 在 `waterRuntime.services` 写 `version: 1`、`marketPercent`（1–500）及 `paperItemId`（无管理处时用空字符串）。`shop` 点位的 `properties.shopId` 指向本包的 `shop` 对象，其 `properties.waterMapId` 指向地图 ID，`nativeStoreId` 等于商店 ID。`market` 与 `workshop` 分别使用 `fishmarket` 和 `repair` 交互。外部商品由管理员指定柜台。
- **载具。** `waterRuntime.transport` 包含 `version: 1` 和 `vehicles`，每辆填写 `node,name,kind,x,z,yaw`，`kind` 取 `atv` 或 `skiff`。美术节点由场景提供。SDK 的 `unity/Shared/` 提供灯组检查和安全下车点探测，可在作者自己的 Unity 编辑器工程复用。

## F 键站点传送

在独立水域的地图属性中设置 `waterStopMarkers` 为 `lifebuoy`，并提供 2 至 10 个已编号的传送落点。缺少该属性、落点数量超出范围或使用附加场景时，仍走原有地点菜单。启用站点后，`!ofcm places` 只显示商店等服务。

在出生点的 `properties.waterStopKind` 中指定 `pier`（救生圈）或 `station`（站牌）。省略时，存在编号为 `Tickets` 加出生点 ID 的 `boatstation` 柜台就显示救生圈，其余显示站牌。救生圈在落点正前方约 3 米，站牌在右侧约 3 米，制作地图时请预留空间。

步行靠近标记至 2.25 米内并看向标记，按 F 打开列表，选择其他站点即可在当前场景内移动。按 F 或 Esc 取消。驾驶、聊天输入和切换地图时不能传送。站牌文字在 Windows 客户端本地绘制，无需地图提供额外模型或贴图。

客户端插件通过程序集元数据声明 `OFCM.WaterFeature=waterStopMarkers`，供 HUB 在启动前只读检查站点支持情况。

## 入场前核对

先用 `ofcm-dev check <包目录> --json` 检查单包，再用 `ofcm-dev validate <Mods目录> --json` 检查整套组合。`waters` 展示实际地点、图件、鱼种、钓区数、柜台和载具；`runtime.requirements` 展示每个包需要的客户端和服务端能力。独立水域自动要求双端 `map.primary@1` 和服务端 `water.habitat@1`，声明服务或载具会分别增补双端 `water.services@1`、`vehicle.seat@1`。附加功能可通过清单顶层 `requiresRuntime` 的 `client` 和 `server` 字符串数组显式声明。

第一次进入时，适配器从玩家自己的 4.0.25034 文件读取通用控制器布局，只在本机将它与作者场景合成为独立的活动场景。其他旅行地点保持原样。`BepInEx/cache/OFCM/water/` 只用于本机缓存。发布时只打包作者的输入文件。

## 安装后关联水域后台

在 Web Manager 启用带服务端定义的独立水域，按提示重启服务组。游戏服务端完整扫描后，后台的水域页即可按显示名或位置键找到该图，无需玩家先进入。地图的 `serverLocationKey` 应唯一且跨版本稳定。更新显示名不改变原有配置。

后台使用当前启用版本的 `fishRoster`。可从原生鱼种目录追加鱼种，新增项对有效钓区生效，原有鱼种仍使用作者声明的栖息地。其他内容包的鱼种需声明依赖或配置投放。恢复默认会移除该图人工追加项和权重覆盖。提供有效的 `waterRuntime.grid` 时，后台可直接绘制生态底图。没有格网时仍可管理鱼种。

禁用或移走地图后，重新扫描会隐藏水域并保留人工设置。重新安装时沿用原位置键即可恢复。只导入单个包不会停用相邻地图。

## 绑定原版货架

在独立水域的商店兴趣点上保留本地 `shopId` 和商品定义，可另设 `properties.nativeShelf`。渔具、食品、杂货三种交互分别只允许 `fishing_store_01`、`food_store_02`、`tool_store_01`。同一水域不能重复绑定同一货架。客户端按原版编号打开商店，服务端按当前水域校验货架范围，价格和交易由原版商店处理。未设置时沿用本地货架。

客户端插件通过程序集元数据 OFCM.WaterFeature 声明 nativeShelf，便于 HUB 在启动前只读核对。
