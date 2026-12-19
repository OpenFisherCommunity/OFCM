# OFCM Map Teleport Sample（地图传送示例）

演示 OFCM mod 的**纸图任意位置传送**（纯客户端实现）与位置书签。

## 使用

1.0.1 适用于 RF4 4.0.25034。书签只在本次水域访问中有效，切图、退出或更换角色时清除。先前打开的传送确认框随之失效。

| 操作 | 效果 |
|---|---|
| 打开纸图，鼠标悬停 | 游戏按内置公式实时计算悬停处坐标（左下角 `x:y` 显示） |
| **右键点击地图任意位置** | 弹出 OFCM 确认面板（地图坐标 → 世界坐标）→「确认传送」落地 |
| `!tp save <名字>` | 把当前位置存为书签（真实坐标来自 Fisher.hakkalidinh） |
| `!tp <名字>` | 回到书签 |
| `!tp list` / `!tp del <名字>` | 管理 |
| `!tp-probe` | dump 候选地图类型与位置属性（换目标客户端版本时用于钉名） |

## 技术原理

角色可见位置是客户端内存数据（服务端通过 3/9 位置上报自然跟随），传送 =
客户端内存操作。完整链路：

1. **坐标输入**：patch `RUIPaperMapWidget.Update`（NGUI/Unity Input 都用纯反射
   读取——interop 生成的 `Vector3` 把 x/y/z 暴露为**字段**，`GetProperty` 会
   恒得 0，必须 `GetField`）。游戏在 Update 里把悬停处换算成
   "x:y" 显示但不落盘，mod 按同款公式自行计算：
   `RUIRoot.giaimnofkod(Input.mousePosition, m_texture)`
   → `(局部 - texturePapermapOffset) / texturePapermapScale / 5`
2. **点击判定**：右键松开帧（`GetMouseButtonUp(1)`）取 600ms 内的最近悬停坐标。
   左键不触发，避免与界面操作冲突。
3. **世界换算**：`世界 = (地图X × 5, 地图Z × 5)`——已实测校准：物理 (-25, 30)
   显示为 "-5:06"；反编译佐证 `deghjmihlcf.imbonfobidc`（地图空间）与
   `mapX = world.x * texturePapermapScale`。
4. **放置**：调用 Fisher 自带放置 API `oaihfdcbafc(Vector3 position, Vector3 euler)`
   ——反编译 `RF4.Client.FishingScene.Fisher` 可见，游戏切图后放置玩家用的
   同一入口。落地高度 = `max(当前高度, 地形采样高度 + 0.5m)`：
   传到高处落在地面，传到水面悬空，永不入地。
5. **服务端跟随**：角色位置由客户端 3/9 上报自然同步，服务端无感知。

## 校准记录（换目标客户端版本时重新验证）

| 数据点 | 结论 |
|---|---|
| 物理 (-25, 30) → 小地图 "-5:06" | 地图 = 物理/5，Z 不取反 |
| 点击 (90, 116) 落地后显示 "90:116" | Z 轴不取反（曾误加取反） |
| interop `Vector3.x` 是字段不是属性 | `GetProperty` 恒得 0 的根因 |

混淆类型名与公式系数可能随客户端版本变化：`settings.clickTypeName` 钉名、
`settings.debug=true` 打开节流日志（2 秒一条的公式输入/输出）。

## 服务端扩展（可选路径，本示例未使用）

`ofcm.map.teleport` payload 携带 `spot` 时可走服务端权威传送
（`TeleportOfcmPlayer` 免旅费落位）；服务端 mod 声明 `player.teleport` 能力
可让原版跨湖切图免旅费。详见 `docs/CONTENT_API.md`。

## 安装

客户端（`Mods/OFCM/community.ofcm.map-teleport/`）与服务端
（`gateway.ofcm.mods_directory` 同名目录）使用同一个 mod 包，重启生效。
