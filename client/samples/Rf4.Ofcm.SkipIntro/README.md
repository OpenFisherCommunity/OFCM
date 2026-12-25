# OFCM Skip Intro

启动后直接进入指定界面（默认登录页 `login_scene`）：不再展示开发商 Logo、加载过渡、
光敏（癫痫）提示、开场 Logo 视频与中间页面。

## 原理

实测客户端启动时 `SceneManager` 的加载顺序是 `root_scene` → `start_scene`（开场：
白屏 / 光敏提示 / Logo 视频），开场流程结束后才由 `GameLevelLoader` 加载
`login_scene`。本 mod 把中间展示步骤整段换掉，只保留游戏自己的资源加载：

| 步骤 | 做法 |
|---|---|
| 逐帧驱动 | Harmony postfix 补丁 `RF4.Client.Settings.ScreenResolutionController.Update` |
| 请求加载目标场景 | 取 `GameController.m_levelLoader`，调用游戏自己的 `dbdpnlcfbmb("login_scene", null, null)` |
| 完成切换 | 等待游戏激活开场场景，连续两次轮询确认登录场景已就绪后切换，再卸载开场场景。 |

`start_scene` 被卸载后，开场 UI、光敏提示与视频对话框随场景一起消失，游戏自己创建的
登录界面直接显示；`root_scene`（GameController / 全局资源）始终保留，资源预加载
逻辑不受影响。

请求加载和等待场景就绪分别有 15 秒超时。超时或切换失败时保留开场流程，视频补丁可用时对命中
`OP_logo` 的播放器 `Play()` 做快进（`VideoPlayer.playbackSpeed` 拉高 / AVPro
`Seek` 到结尾），不会卡在等视频结束。

## 启动白屏与过渡占位（startupCover）

**白屏根因（实测）**：Unity 在进程启动约 2.2 秒时把主窗口显示出来，但图形设备还没提交
第一帧，窗口里是系统底色——纯白 `255,255,255`；直到约 4.3 秒才出现第一帧真实画面。
关掉本 mod 的直进登录功能后，白屏的起止时间**完全一致**，说明它与场景、开场 UI、光敏
提示、Logo 视频都无关，纯属引擎首帧之前的窗口状态，任何场景 / UI 层面的操作都无法消除。

**处理方式**：mod 起一个独立线程（`StartupCover`），在游戏窗口出现后立刻盖上一个
对齐客户区的深色置顶窗口：

- 内容：#191919 底色 + “正在加载游戏…” + 缓慢扫动的进度条，属于启动过渡占位；
- 出现即不透明：先把内容画好（`InvalidateRect` + `UpdateWindow`）再 `ShowWindow`，
  默认不做淡入（`startupCoverFadeInMs: 0`），白底在遮罩出现的那一帧就结束；原来的
  380ms 线性淡入改成可选项，需要渐暗观感时再调大；
- 出帧检测：遮罩比客户区矮 1 像素，露出最上面一行，用屏幕 `BitBlt` 采样 3 个点判断
  游戏是否已经真正出帧（白屏阶段是 255，出帧后立刻变暗；采样点用 `WindowFromPoint`
  确认确实属于游戏窗口，被别的窗口挡住时不误判）；采样复用同一份 1x1 内存位图，
  采样间隔 20ms（原 120ms），避免检测滞后，同时不产生额外分配；
- 何时撤掉：出帧后 220ms 淡出；最长 8 秒兜底；
- 不打扰操作：`WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT`，不进任务栏、
  不抢焦点、鼠标可穿透；每轮重新置顶，避免被游戏窗口自身提到前面；只在游戏窗口是
  前台时显示；
- 游戏窗口移动 / 切换无边框全屏时遮罩自动跟随客户区。

**实测效果**（同一台机器、`-region CN`，外部脚本逐像素采样窗口中心，日志带进程 uptime）：

| 阶段 | `startupCoverFadeInMs=380`（旧行为） | 默认 0（当前） |
|---|---|---|
| 纯白窗口 | 约 2.22s → 3.17s | 约 2.26s → 3.30s |
| 遮罩出现后 | 3.17s → 3.56s 渐暗（约 0.38s 仍偏亮） | 无：3.30s 直接变成 `#191919` |
| 首帧之后 | 淡出 → 黑 → 登录界面 | 淡出 → 黑 → 登录界面（无重新变亮） |

**剩下那段白屏在哪**：日志里的进程 uptime 能与外部像素时间线对上——主窗口约 `+2.2s`
可见，BepInEx 6 IL2CPP 的插件要到 `+3.19s` 才执行第一行托管代码，遮罩在 `+3.26s`
显示（窗口可见后 9ms，检测与创建合计 60ms）。这 0.4–1.0 秒（随磁盘 / 杀软冷热变化）
发生在任何托管 mod 代码执行之前，属于引擎与 BepInEx 的初始化时间；本 mod 可控的部分
（380ms 淡入、120ms 采样间隔）现在都是 0。

## 安装

1.4.4 面向 RF4 4.0.25034 和 OFCM 0.9.0。退出游戏，在 RF4 Hub 的「MOD 中心」选择「导入本地包」，选择完整 ZIP，再把它添加到目标环境并启用。升级时只保留一个同 ID 的版本。

作者在仓库根目录用本版 SDK 打包，按实际路径设置 `$dev`。

```powershell
$dev = 'D:\Tools\OFCM-SDK\bin\ofcm-dev.exe'
& $dev build .\client\samples\Rf4.Ofcm.SkipIntro .\SkipIntro.zip --hub-compatible
if ($LASTEXITCODE) { throw '请检查构建错误' }
& $dev check .\SkipIntro.zip --json
```

### 手动验证

1. 客户端已安装 OFCM（BepInEx 6 IL2CPP 宿主，`BepInEx/plugins/OFCM/`）。
2. 构建本目录，把输出（`Rf4.Ofcm.SkipIntro.dll` + `mod.json`）拷到
   `Mods/OFCM/community.ofcm.skip-intro/`。
3. 启动游戏（客户端需要带 `-region CN`，与启动器一致），日志确认：

```text
Skip intro 已安装：...；开场加速补丁=1。
Skip intro +1152ms 已请求加载 login_scene。
Skip intro +1881ms 已激活 login_scene，已请求卸载 start_scene。
```

在 `BepInEx/LogOutput.log` 核对 `loaded 1.4.4`。若仍显示片头，确认当前环境与 `skipToLogin` 设置。若场景切换异常，先把 `skipToLogin` 设为 `false`，只使用视频快进，或退出并停用此 Mod。

本地调试构建

```powershell
dotnet build .\client\samples\Rf4.Ofcm.SkipIntro\Rf4.Ofcm.SkipIntro.csproj -c Debug
```

## 设置（`mod.json` → `settings`）

| 键 | 默认 | 说明 |
|---|---|---|
| `skipToLogin` | `true` | 直进目标场景总开关；设为 `false` 只快进开场视频 |
| `startupCover` | `true` | 首帧之前的深色过渡占位（消除白屏）；设为 `false` 完全关闭 |
| `startupCoverFadeInMs` | `0` | 遮罩淡入毫秒数。`0` = 显示即不透明（白屏立刻结束）；设成 `380` 左右可恢复原来的渐暗观感 |
| `targetScene` | `login_scene` | 目标场景名；改版后如需直达其它界面可替换 |
| `urlPattern` | `OP_logo` | 回退路径下命中即快进的视频地址关键字，逗号/分号分隔 |
| `fastForwardSpeed` | `2000` | 回退路径的快进倍率，必须 > 1 |
| `debug` | `false` | 输出逐次尝试、已加载场景列表与各阶段耗时 |

## 运行时自检

游戏内发送 `!skipintro`，会返回补丁是否安装、命中的视频次数与直进目标场景是否已生效。

## 限制

- 依赖 `RF4.Client.GameController` / `GameLevelLoader` 与场景名（`start_scene`、
  `login_scene`）；客户端改版重命名时会在日志里写明失败原因并回退到只快进视频。
- 主窗口出现后、托管代码执行前仍有一段引擎白底：实测主窗口 `+2.2s` 可见、BepInEx 插件
  `+3.19s` 才执行第一行代码，这段 0.4–1.0 秒（随磁盘 / 杀软冷热变化）发生在 IL2CPP
  初始化阶段；该宿主不加载 `BepInEx/patchers`，托管 mod 无法更早介入。本 mod 已把可控
  部分（淡入 380ms、采样间隔 120ms）降到 0，遮罩在游戏窗口可见后 9ms 显示。
- 仅影响本地表现，不参与服务端权威判定。

## 前置条件与验证记录

OFCM 客户端宿主依赖 BepInEx 6 IL2CPP 首次运行时用 metadata 生成 interop。
Steam 版 RF4 客户端磁盘上默认**没有** `global-metadata.dat`，需要把
`global-metadata.rebuilt.dat` 放到：

```text
<game>\rf4_x64_Data\il2cpp_data\Metadata\global-metadata.dat
```

已在 4.0.25034 客户端实测（2026-11-30，带 `-region CN` 启动）：

- 加载场景序列：`[start_scene, root_scene]` → 请求加载后 `[start_scene, root_scene, login_scene]`；
- `+1152ms` 请求加载 `login_scene`，`+1881ms` 完成切换并卸载 `start_scene`；
- 连续多次启动，截图确认约 5 秒时均为登录界面，未出现光敏提示 / Logo 视频 / 中间页面，
  游戏保持在登录界面未退出；
- 逐像素时间线（每 3ms 采样窗口中心，`startupCoverFadeInMs=0`）：主窗口 `2.20s` 可见 →
  `2.26s`–`3.30s` 纯白（宿主时延）→ 遮罩出现即为 `#191919`（无淡入尾巴）→ 首帧后
  `220ms` 淡出 → 黑 → 登录场景渐显，全程无再次变亮；同一条件把 `startupCoverFadeInMs`
  设为 `380` 复测，遮罩出现后还会继续偏亮到 `3.56s`，即淡入带来的 0.38s 延迟已被消除。
