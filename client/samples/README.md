# OFCM 托管示例 Mod

每个子目录都是一个完整的、可直接安装的 mod 包（含 `mod.json`），构建后把
`bin/Debug/net6.0`（或 Release）的输出拷入客户端 `Mods/OFCM/` 与服务端
`gateway.ofcm.mods_directory` 同名目录即可。Native 示例见仓库顶层
[`samples/native-basic/`](../../samples/native-basic)。

## 示例一览

### [多人可见](Rf4.Ofcm.VisibleAnglers) · Quu

纯客户端 Mod。加入同一局域网模拟器的同一水域后自动互见，显示附近钓友的昵称、动作与装备。无需房主在线或安装服务端组件。此示例使用本机 RF4 互操作程序集单独构建，详见目录内说明。

### [`Rf4.Ofcm.SampleMod`](Rf4.Ofcm.SampleMod) — 综合入门

OFCM 能力总览：类型化内容注册（物品/钓具/地图）、聊天命令、生命周期与
钓鱼事件订阅、原生面板打开、只读游戏 API 与高级 interop 探针、玩家级
mod 状态的读写。第一次写 OFCM mod 从这里开始。

### [`Rf4.Ofcm.RemoteShopSample`](Rf4.Ofcm.RemoteShopSample) — 远程商店

把一个 OFCM 商店"随身携带"：任意场景 `!shop` 打开面板并完成服务端权威
购买。演示 `ofcm.shop.open` / `ofcm.shop.buy` RPC 链路、原生商店页与
兜底面板的自动回退，以及**无 sidecar 的内容型服务端段**
（`server.runtime: "none"`）。

### [`Rf4.Ofcm.MapTeleportSample`](Rf4.Ofcm.MapTeleportSample) — 地图传送

纸图右键点击任意位置传送（弹确认面板），`!tp` 位置书签。演示 Harmony
hook、interop 纯反射读写、`RUIPaperMapWidget` 的屏幕→世界坐标换算
（×5 缩放、地形采样贴地），以及 `IOfcmUiService.Confirm` 确认弹窗。

### [`Rf4.Ofcm.SkipIntro`](Rf4.Ofcm.SkipIntro) — 跳过开场

开机直接进入指定界面（默认登录页）：用游戏自己的 `GameLevelLoader` 加载
`login_scene`，再 `SetActiveScene` + 卸载 `start_scene`，跳过光敏提示、
Logo 视频（`StreamingAssets\<lang>\OP_logo.mp4`）与中间页面；失败时回退为对播放器
`Play()` 打 Harmony 反射补丁并按 url 匹配快进。引擎首帧之前的窗口白底由 `StartupCover`
盖成深色过渡占位（见该目录 README 的实测数据）。附 `!skipintro` 自检与 `debug` 诊断日志。

### [`Rf4.Ofcm.LanMultiInstance`](Rf4.Ofcm.LanMultiInstance) — Steam版RF4多开

在 Windows 上重复启动同一份离线 RF4 测试客户端，每次新增一个窗口。OFCM 在启动前通过可还原的 QDP
移除 Unity 单实例选项，托管部分显示实例编号和 PID。仅需客户端安装，详见[启动与还原](Rf4.Ofcm.LanMultiInstance/README.md)。

## 通用约定

- 内容 ID 必须以 `<mod id>.` 开头；两端（客户端/服务端）内容声明保持一致。
- 客户端不是权威数据源：购买、结算、位置合法性由模拟器确认。
- 安装与调试细节见各示例目录内的 README。
