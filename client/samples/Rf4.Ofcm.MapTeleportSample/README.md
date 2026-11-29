# OFCM Map Teleport Sample（地图传送示例）

演示 OFCM mod 的地图传送三种路径，其中"点击地图任意位置传送"需要一次实机联调来钉住混淆类型名。

## 三条传送路径

| 路径 | 触发 | 机制 | 服务端参与 |
|---|---|---|---|
| 钓点级 | `!tp <id\|序号>`（POI 带 `properties.spot`） | RPC `ofcm.map.teleport {mapId, spot}` → 隧道 → `TeleportOfcmPlayer` 免旅费落位 → SSE 触发宿主场景切换 → `SceneChangedEvent` 后写落点坐标 | ✅ 权威 |
| 任意坐标 | `!tp <id\|序号>`（POI 无 spot）/ 地图点击 | 客户端本地写玩家 transform；服务端经 3/9 位置上报自然同步 | ❌（RF4 位置本就客户端上报） |
| 免旅费通行 | 原版点击地图钓点跨湖 | 服务端 `settleTravelTx` 检查绑定中带 `player.teleport` 能力的已安装 mod → 跨湖免旅费 | ✅ 权威 |

## 命令

- `!tp`：列出本 mod 声明的传送点；
- `!tp <id|序号>`：传送到指定点；
- `!tp-probe`：把名字含 map/world 的 `RF4.Client.*` 类型、疑似点击方法与坐标成员 dump 到日志——**实机联调的核心工具**。

## 实机联调（钉混淆名）

地图 UI 的点击方法与玩家对象类型都是混淆名，第一次安装时 hook 大概率探测不到：

1. 进游戏后输入 `!tp-probe`，从日志里挑选地图 UI 类型（`TYPE ...`）和疑似点击方法（`CLICK ...`）；
2. 把名字填进本 mod `mod.json` 的 `settings.clickTypeName` / `clickMethodName`，玩家对象同理填 `playerTypeName`；
3. 重启游戏使 settings 生效。钉名失败时 mod 自动降级为仅 `!tp` 命令，不影响其他功能。

坐标写入全程反射（`context.Interop` + 反射属性），mod 不需要编译期引用 Unity 程序集；`Lib.Harmony` 仅编译期引用（`ExcludeAssets="runtime"`），运行时与 BepInEx 的 HarmonyX 共存。

## 服务端扩展（ofcm overlay 已含）

- `ofcm.map.teleport` payload 带可选 `spot`：gateway 归属校验后经隧道转发，`TeleportOfcmPlayer` 免旅费提交位置；
- `player.teleport`（服务端能力）：绑定声明该能力的 mod 后，原版 1/14 跨湖切图免旅费；
- 不带 `spot` 的 payload 行为不变（场景切换回显）。

## 安装

与 RemoteShopSample 相同：客户端与服务端使用同一个 mod 包（客户端进 `Mods/OFCM/community.ofcm.map-teleport/`，服务端进 `mods_directory`），重启后生效。
