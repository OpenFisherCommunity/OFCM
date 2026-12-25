using System.Globalization;
using System.Reflection;
using HarmonyLib;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.SkipIntro;

// Play() 的 Harmony 补丁（纯反射，无编译期 Unity / AVPro 引用）。
//
// 同时覆盖两种播放器，命中后都不 Stop，而是"瞬间播完"：
//   - UnityEngine.Video.VideoPlayer：playbackSpeed 提到极高；
//   - RenderHeads AVPro MediaPlayer：Seek 到时长末尾（其次退回 SetPlaybackRate）。
// 这样游戏自己的 loopPointReached / FinishedPlaying / isPlaying 等待逻辑照常走完，
// 不会卡在"等视频结束"。
internal sealed class VideoIntroSkipHook
{
    private const string HarmonyId = "community.ofcm.skip-intro.video";

    // RF4 客户端同时带 UnityEngine.VideoModule 与 AVProVideo.Runtime，UI 视频
    // 两种实现都可能出现，因此两类播放器都挂补丁，命中哪一个都能生效。
    private static readonly string[] PlayerTypes =
    {
        "UnityEngine.Video.VideoPlayer",
        "RenderHeads.Media.AVProVideo.MediaPlayer",
    };

    private static VideoIntroSkipHook? _active;

    private readonly IModContext _context;
    private readonly List<string> _patterns = new();
    private readonly List<string> _patchedTypes = new();
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();

    private Harmony? _harmony;
    private float _fastForwardSpeed = 2000f;
    private bool _debug;
    private int _skipped;
    private bool _firstHitLogged;
    private bool _actionFailedLogged;
    private bool _skipToLogin = true;
    private bool _startupCover = true;
    private StartupCover? _cover;
    private string _targetScene = "login_scene";
    private bool _sceneRequested;
    private bool _scenePatched;
    private bool _traced;
    private bool _sceneFinished;
    private bool _sceneActivated;
    private bool _targetReadyLastPoll;
    private long _nextScenePoll;
    private long _sceneRequestedAt;
    private long _lastDiagTick;

    public VideoIntroSkipHook(IModContext context)
    {
        _context = context;

        if (context.Settings.TryGetValue("urlPattern", out var pattern) &&
            !string.IsNullOrWhiteSpace(pattern))
        {
            foreach (var part in pattern.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var trimmed = part.Trim();
                if (trimmed.Length > 0)
                {
                    _patterns.Add(trimmed);
                }
            }
        }
        if (_patterns.Count == 0)
        {
            _patterns.Add("OP_logo");
        }

        if (context.Settings.TryGetValue("fastForwardSpeed", out var speed) &&
            float.TryParse(speed, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) &&
            float.IsFinite(parsed) && parsed > 1f)
        {
            _fastForwardSpeed = parsed;
        }

        _debug = context.Settings.TryGetValue("debug", out var debug) &&
                 debug.Equals("true", StringComparison.OrdinalIgnoreCase);

        _skipToLogin = !context.Settings.TryGetValue("skipToLogin", out var skip) ||
                       !skip.Equals("false", StringComparison.OrdinalIgnoreCase);

        // Unity 提交首帧之前窗口是系统纯白底色，与场景无关；用深色占位窗口盖住这段。
        _startupCover = !context.Settings.TryGetValue("startupCover", out var cover) ||
                        !cover.Equals("false", StringComparison.OrdinalIgnoreCase);
        if (_startupCover)
        {
            var fadeInMs = 0;
            if (context.Settings.TryGetValue("startupCoverFadeInMs", out var fade) &&
                int.TryParse(fade, out var parsedFade))
            {
                fadeInMs = Math.Clamp(parsedFade, 0, 2000);
            }
            _cover = new StartupCover(context.Logger, fadeInMs);
            _cover.Start();
        }

        if (context.Settings.TryGetValue("targetScene", out var target) && !string.IsNullOrWhiteSpace(target))
        {
            _targetScene = target.Trim();
        }
    }

    public bool Installed => _scenePatched || _patchedTypes.Count > 0;

    public void TryInstall()
    {
        if (_patchedTypes.Count == PlayerTypes.Length && (!_skipToLogin || _scenePatched))
        {
            return;
        }
        if (!_context.Interop.IsAvailable)
        {
            _context.Logger.Warn($"Skip intro: interop 未就绪（{_context.Interop.StatusMessage}），等待 GameReady 重试。");
            return;
        }

        _harmony ??= new Harmony(HarmonyId);
        var missing = new List<string>();
        foreach (var typeName in PlayerTypes)
        {
            if (_patchedTypes.Contains(typeName)) continue;
            if (TryPatchPlayerType(typeName) > 0)
            {
                _patchedTypes.Add(typeName);
            }
            else
            {
                missing.Add(typeName);
            }
        }

        // 直进场景独立于视频回退。GameReady 只补装先前未就绪的部分。
        if (_skipToLogin && !_scenePatched)
            _scenePatched = TryPatchSplashFlow() > 0;
        if (!Installed)
        {
            _context.Logger.Warn("Skip intro 未找到可用的场景或播放器补丁，保留原开场。");
            return;
        }

        _active = this;

        if (_debug && !_traced)
        {
            _traced = TraceIntroFlow() > 0;
        }

        _context.Logger.Info(
            $"Skip intro 已安装：播放器补丁={_patchedTypes.Count}，模式=[{string.Join(", ", _patterns)}]，" +
            $"快进倍率={_fastForwardSpeed.ToString(CultureInfo.InvariantCulture)}" +
            (_skipToLogin ? $"；开场加速补丁={(_scenePatched ? 1 : 0)}" : "；开场加速已关闭") +
            (missing.Count > 0 ? $"；未找到 {string.Join(", ", missing)}" : "") + "。");
    }

    public void Uninstall()
    {
        _cover?.Stop();
        _cover = null;
        _harmony?.UnpatchAll(HarmonyId);
        _harmony = null;
        _scenePatched = _traced = false;
        _patchedTypes.Clear();
        if (_active == this)
        {
            _active = null;
        }
    }

    // mod 加载时启动视频可能已经在播，这里补扫一次场景里正在播的播放器。
    public void SweepPlayingVideos()
    {
        if (!Installed)
        {
            return;
        }
        foreach (var typeName in _patchedTypes)
        {
            try
            {
                foreach (var player in _context.Interop.FindObjects(typeName, includeInactive: true))
                {
                    var instance = player.UnderlyingObject;
                    if (instance is null || !IsPlaying(instance))
                    {
                        continue;
                    }
                    Handle(instance);
                }
            }
            catch (Exception ex)
            {
                if (_debug)
                {
                    _context.Logger.Warn($"Skip intro 补扫 {typeName} 失败: {ex.Message}");
                }
            }
        }
    }

    public string Describe()
    {
        if (!Installed)
        {
            return "跳过开场：hook 未安装（interop 未就绪或未找到播放器）";
        }
        var state = !_skipToLogin ? "关闭" : _sceneActivated ? "已生效" :
            !_scenePatched || _sceneFinished ? "已回退" : _sceneRequested ? "加载中" : "待触发";
        return $"跳过开场：播放器补丁={_patchedTypes.Count}，命中 {_skipped} 次；" +
               $"开场加速={state}；" +
               $"模式=[{string.Join(", ", _patterns)}]；快进倍率={_fastForwardSpeed.ToString(CultureInfo.InvariantCulture)}";
    }

    private static void OnPlayPostfix(object __instance)
    {
        var hook = _active;
        if (hook is null || __instance is null)
        {
            return;
        }
        try
        {
            hook.Handle(__instance);
        }
        catch (Exception ex)
        {
            if (hook._debug)
            {
                hook._context.Logger.Warn($"Skip intro Play 补丁异常: {ex.Message}");
            }
        }
    }

    private int TryPatchPlayerType(string typeName)
    {
        try
        {
            var type = AccessTools.TypeByName(typeName);
            if (type is null)
            {
                if (_debug)
                {
                    _context.Logger.Info($"[debug] 未找到播放器类型 {typeName}");
                }
                return 0;
            }
            var postfix = typeof(VideoIntroSkipHook).GetMethod(
                nameof(OnPlayPostfix), BindingFlags.NonPublic | BindingFlags.Static);
            var count = 0;
            foreach (var method in type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (!method.Name.Equals("Play", StringComparison.Ordinal) ||
                    method.GetParameters().Length != 0 ||
                    method.IsAbstract)
                {
                    continue;
                }
                try
                {
                    _harmony!.Patch(method, postfix: new HarmonyMethod(postfix));
                    count++;
                }
                catch (Exception ex)
                {
                    if (_debug)
                    {
                        _context.Logger.Warn($"[debug] 补丁 {typeName}.Play 失败: {ex.Message}");
                    }
                }
            }
            return count;
        }
        catch (Exception ex)
        {
            _context.Logger.Warn($"Skip intro 补丁 {typeName} 失败: {ex.Message}");
            return 0;
        }
    }

    // 直进目标场景：开场场景加载后立刻用游戏自己的 GameLevelLoader 加载 login_scene，
    // 加载完成后把它设为活动场景并卸载 start_scene，开场 UI / 提示页 / 视频对话框随之消失。
    // 资源加载仍走游戏原本的流程（只换掉中间的展示步骤）。
    private int TryPatchSplashFlow()
    {
        var count = PatchPostfix(
            "RF4.Client.Settings.ScreenResolutionController",
            "Update",
            nameof(OnTickPostfix));

        if (count == 0)
        {
            _context.Logger.Warn("Skip intro: 未找到 ScreenResolutionController.Update，开场加速不会运行。");
        }
        return count;
    }

    // debug 模式下给开场场景控制器的无参方法打点，用来找出"开场结束 → 进登录"的那一步。
    private int TraceIntroFlow()
    {
        var type = AccessTools.TypeByName("RF4.Client.StartSceneController");
        if (type is null)
        {
            return 0;
        }
        var prefix = typeof(VideoIntroSkipHook).GetMethod(
            nameof(OnTracePrefix), BindingFlags.NonPublic | BindingFlags.Static);
        var count = 0;
        foreach (var method in type.GetMethods(
                     BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
        {
            if (method.IsAbstract || method.IsGenericMethodDefinition || method.GetParameters().Length != 0 ||
                method.ReturnType != typeof(void) || method.Name is "Awake" or "jjejpmfmhdm")
            {
                continue;
            }
            try
            {
                _harmony!.Patch(method, prefix: new HarmonyMethod(prefix));
                count++;
            }
            catch
            {
            }
        }
        _context.Logger.Info($"[debug] 已给 StartSceneController 的 {count} 个无参方法打点。");
        return count;
    }

    private static void OnTracePrefix(MethodBase __originalMethod)
    {
        var hook = _active;
        hook?._context.Logger.Info($"[debug] +{hook._clock.ElapsedMilliseconds}ms 调用 StartSceneController.{__originalMethod.Name}()");
    }

    private int PatchPostfix(string typeName, string methodName, string postfixName)
    {
        try
        {
            var method = AccessTools.Method(AccessTools.TypeByName(typeName) ?? typeof(object), methodName);
            if (method is null)
            {
                return 0;
            }
            var postfix = typeof(VideoIntroSkipHook).GetMethod(
                postfixName, BindingFlags.NonPublic | BindingFlags.Static);
            _harmony!.Patch(method, postfix: new HarmonyMethod(postfix));
            return 1;
        }
        catch (Exception ex)
        {
            _context.Logger.Warn($"Skip intro 补丁 {typeName}.{methodName} 失败: {ex.Message}");
            return 0;
        }
    }

    private static void OnTickPostfix()
    {
        var hook = _active;
        if (hook is null)
        {
            return;
        }
        hook.TickSplash();
        hook.RunDiagnostics();
    }

    // debug=true 时每秒输出一次开场期关键对象的存在情况，用来判断流程卡在哪。
    private void RunDiagnostics()
    {
        if (!_debug)
        {
            return;
        }
        var now = _clock.ElapsedMilliseconds;
        if (now - _lastDiagTick < 1000)
        {
            return;
        }
        _lastDiagTick = now;
        if (now > 60000)
        {
            return;
        }

        var parts = new List<string>();
        foreach (var typeName in DiagnosticsTypes)
        {
            string count;
            try
            {
                count = _context.Interop.FindObjects(typeName, includeInactive: true).Count.ToString();
            }
            catch
            {
                count = "?";
            }
            parts.Add($"{typeName.Substring(typeName.LastIndexOf('.') + 1)}={count}");
        }
        _context.Logger.Info($"[debug] +{now}ms 场景对象: {string.Join(", ", parts)}");
    }

    private static readonly string[] DiagnosticsTypes =
    {
        "RF4.Client.StartSceneController",
        "RF4.Client.LoadingSceneController",
        "RF4.Client.LoginSceneController",
        "RF4.Client.GameLevelLoader",
        "RF4.Client.UI.UIController",
        "RF4.Client.UI.RUISplashWidget",
        "RF4.Client.UI.RUIMediaPlayerDialog",
        "RF4.Client.UI.RUILoginGeneralPanel",
    };

    private void TickSplash()
    {
        if (!_skipToLogin || _sceneFinished)
        {
            return;
        }
        var now = _clock.ElapsedMilliseconds;
        if (now < 300 || now < _nextScenePoll) return;
        _nextScenePoll = now + 50;
        if (now - _sceneRequestedAt >= 15000)
        {
            _sceneFinished = true;
            _context.Logger.Warn($"Skip intro 等待 {_targetScene} 超时，保留原开场流程。");
            return;
        }
        // 延迟加载或重载 Mod 时不能把已进入游戏的玩家拉回登录页。
        if (!IsSceneLoaded("start_scene"))
        {
            if (_sceneRequested) _sceneFinished = true;
            return;
        }
        if (!_sceneRequested)
        {
            // isLoaded becomes true before RF4's GameLevelLoader finishes activating
            // start_scene. Unloading it in that gap breaks the pending activation.
            if (!IsStartSceneActive()) return;
            if (_targetScene is "start_scene" or "root_scene")
            {
                _sceneFinished = true;
                _context.Logger.Warn($"Skip intro 目标场景 {_targetScene} 无效，保留原开场流程。");
                return;
            }
            if (IsSceneLoaded(_targetScene) || RequestLoginScene(now))
            {
                _sceneRequested = true;
                _sceneRequestedAt = now;
            }
            return;
        }

        if (!IsSceneLoaded(_targetScene))
        {
            _targetReadyLastPoll = false;
            return;
        }
        // Update runs before the game's coroutine resumes. Let that coroutine
        // finish restoring the previous scene before we request its unload.
        if (!_targetReadyLastPoll)
        {
            _targetReadyLastPoll = true;
            return;
        }

        _sceneFinished = true;
        _sceneActivated = SwitchActiveScene(now);
    }

    // 用游戏自己的 GameLevelLoader 加载 login_scene（不走开场视频流程）。
    private bool RequestLoginScene(long now)
    {
        try
        {
            var controllers = _context.Interop.FindObjects("RF4.Client.GameController", includeInactive: true);
            foreach (var controller in controllers)
            {
                if (_context.Interop.GetMember(controller, "m_levelLoader") is not { } loader)
                {
                    continue;
                }
                var method = loader.GetType()
                    .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    .FirstOrDefault(m => m.Name.Equals("dbdpnlcfbmb", StringComparison.Ordinal) &&
                                         m.GetParameters().Length == 3);
                if (method is null)
                {
                    continue;
                }
                method.Invoke(loader, new object?[] { _targetScene, null, null });
                _context.Logger.Info($"Skip intro +{now}ms 已请求加载 {_targetScene}。");
                return true;
            }
        }
        catch (Exception ex)
        {
            if (_debug)
            {
                _context.Logger.Warn($"[debug] 请求加载 {_targetScene} 失败: {Unwrap(ex).Message}");
            }
        }
        return false;
    }

    private static bool IsStartSceneActive()
    {
        try
        {
            var manager = AccessTools.TypeByName("UnityEngine.SceneManagement.SceneManager");
            var active = manager?.GetMethod("GetActiveScene", Type.EmptyTypes)?.Invoke(null, null);
            return active?.GetType().GetProperty("name")?.GetValue(active) is "start_scene";
        }
        catch
        {
            // Keep the original flow if the active scene cannot be queried.
            return false;
        }
    }

    private static bool IsSceneLoaded(string sceneName)
    {
        try
        {
            var manager = AccessTools.TypeByName("UnityEngine.SceneManagement.SceneManager");
            var sceneType = AccessTools.TypeByName("UnityEngine.SceneManagement.Scene");
            var getScene = manager?.GetMethod("GetSceneByName", new[] { typeof(string) });
            var isLoaded = sceneType?.GetProperty("isLoaded");
            if (getScene is null || isLoaded is null)
            {
                return false;
            }
            var scene = getScene.Invoke(null, new object[] { sceneName });
            return scene is not null && isLoaded.GetValue(scene) is true;
        }
        catch
        {
            return false;
        }
    }

    // 把 login_scene 设为活动场景并卸载 start_scene：开场 UI、提示页、视频对话框随场景消失。
    private bool SwitchActiveScene(long now)
    {
        try
        {
            var manager = AccessTools.TypeByName("UnityEngine.SceneManagement.SceneManager");
            if (manager is null)
            {
                _context.Logger.Warn("Skip intro 未找到 SceneManager，保留原开场流程。");
                return false;
            }

            var sceneType = AccessTools.TypeByName("UnityEngine.SceneManagement.Scene");
            if (_debug) LogLoadedScenes(manager, sceneType, now);
            var getScene = manager.GetMethod("GetSceneByName", new[] { typeof(string) });
            var setActive = sceneType is null ? null : manager.GetMethod("SetActiveScene", new[] { sceneType });
            var unload = manager.GetMethod("UnloadSceneAsync", new[] { typeof(string) });

            var scene = getScene?.Invoke(null, new object[] { _targetScene });
            if (scene is null || unload is null || setActive?.Invoke(null, new[] { scene }) is not true)
            {
                _context.Logger.Warn($"Skip intro 无法切换到 {_targetScene}，保留 start_scene。");
                return false;
            }
            if (unload.Invoke(null, new object[] { "start_scene" }) is null)
            {
                _context.Logger.Warn("Skip intro 未能提交 start_scene 卸载请求。");
                return false;
            }
            _context.Logger.Info($"Skip intro +{now}ms 已激活 {_targetScene}，已请求卸载 start_scene。");
            return true;
        }
        catch (Exception ex)
        {
            _context.Logger.Warn($"Skip intro 切换登录场景失败: {Unwrap(ex).Message}");
            return false;
        }
    }

    private void LogLoadedScenes(Type manager, Type? sceneType, long now)
    {
        try
        {
            var sceneCount = manager.GetProperty("sceneCount", BindingFlags.Static | BindingFlags.Public);
            var count = sceneCount is null ? -1 : Convert.ToInt32(sceneCount.GetValue(null));
            var getAt = manager.GetMethod("GetSceneAt", new[] { typeof(int) });
            var names = new List<string>();
            if (getAt is not null && sceneType is not null)
            {
                var nameProperty = sceneType.GetProperty("name");
                for (var index = 0; index < count; index++)
                {
                    var scene = getAt.Invoke(null, new object[] { index });
                    names.Add(nameProperty?.GetValue(scene) as string ?? "?");
                }
            }
            _context.Logger.Info($"[debug] +{now}ms 已加载场景: count={count} [{string.Join(", ", names)}]");
        }
        catch (Exception ex)
        {
            _context.Logger.Warn($"[debug] 读取场景列表失败: {Unwrap(ex).Message}");
        }
    }

    private static Exception Unwrap(Exception ex) =>
        ex is TargetInvocationException { InnerException: not null } invocation
            ? invocation.InnerException!
            : ex;

    private void Handle(object player)
    {
        var isAvPro = (player.GetType().FullName ?? string.Empty)
            .Contains("AVProVideo", StringComparison.Ordinal);

        string? name;
        try
        {
            name = isAvPro ? ReadAvProMediaPath(player) : ReadVideoPlayerName(player);
        }
        catch (Exception ex)
        {
            if (_debug)
            {
                _context.Logger.Warn($"Skip intro 读取视频地址失败: {ex.Message}");
            }
            return;
        }

        if (!Matches(name))
        {
            if (_debug)
            {
                _context.Logger.Info($"[debug] 非开场视频，放行: {name ?? "(未知)"}");
            }
            return;
        }

        if (isAvPro)
        {
            SkipAvPro(player, name);
        }
        else
        {
            SkipVideoPlayer(player, name);
        }
    }

    private void SkipVideoPlayer(object player, string? name)
    {
        // 关掉循环，避免极速播放后重播。
        TryWriteProperty(player, "isLooping", false);
        if (!TryWriteProperty(player, "playbackSpeed", _fastForwardSpeed))
        {
            WarnOnce("无法写入 VideoPlayer.playbackSpeed，开场视频未被快进。");
            return;
        }
        Report(name);
    }

    private void SkipAvPro(object player, string? name)
    {
        var control = TryReadProperty(player, "Control", out var controlObject) ? controlObject : null;
        var durationMs = TryReadDurationMs(player);
        var acted = false;
        if (control is not null && durationMs > 0)
        {
            acted = TryInvoke(control, "Seek", durationMs - 1.0);
        }
        if (!acted && control is not null)
        {
            acted = TryInvoke(control, "SetPlaybackRate", _fastForwardSpeed);
        }
        if (!acted)
        {
            WarnOnce("无法控制 AVPro MediaPlayer（Seek/SetPlaybackRate 均失败），开场视频未被快进。");
            return;
        }
        Report(name);
    }

    private void Report(string? name)
    {
        _skipped++;
        if (!_firstHitLogged)
        {
            _firstHitLogged = true;
            _context.Logger.Info($"Skip intro 命中开场视频，已快进跳过: {name}");
            _context.Ui.Notify("已跳过开场动画", 4);
        }
        else if (_debug)
        {
            _context.Logger.Info($"[debug] 已快进第 {_skipped} 个开场视频: {name}");
        }
    }

    private void WarnOnce(string message)
    {
        if (_actionFailedLogged)
        {
            return;
        }
        _actionFailedLogged = true;
        _context.Logger.Warn($"Skip intro: {message}");
    }

    private bool Matches(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return false;
        }
        foreach (var pattern in _patterns)
        {
            if (name!.IndexOf(pattern, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }
        }
        return false;
    }

    private bool IsPlaying(object player)
    {
        return TryReadProperty(player, "isPlaying", out var playing)
            ? SafeToBool(playing)
            : TryReadProperty(player, "IsPlaying", out var avPlaying) && SafeToBool(avPlaying);
    }

    private static bool SafeToBool(object? value)
    {
        try
        {
            return value is not null && Convert.ToBoolean(value, CultureInfo.InvariantCulture);
        }
        catch
        {
            return false;
        }
    }

    // ---- 播放器信息读取 ----

    // VideoPlayer：优先 url；为空（Resources 里的 VideoClip）时退回 clip.name。
    private static string? ReadVideoPlayerName(object player)
    {
        if (TryReadProperty(player, "url", out var url) && url is string urlText && urlText.Length > 0)
        {
            return urlText;
        }
        if (TryReadProperty(player, "clip", out var clip) && clip is not null && clip is not string)
        {
            if (TryReadProperty(clip, "name", out var clipName) && clipName is string nameText)
            {
                return nameText;
            }
        }
        return null;
    }

    // AVPro：MediaPath 是值类型结构体，Path 可能是属性也可能是字段。
    private static string? ReadAvProMediaPath(object player)
    {
        if (!TryReadProperty(player, "MediaPath", out var mediaPath) || mediaPath is null)
        {
            return null;
        }
        if (TryReadProperty(mediaPath, "Path", out var path) && path is string text && text.Length > 0)
        {
            return text;
        }
        var field = mediaPath.GetType().GetField(
            "Path", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        return field?.GetValue(mediaPath) as string;
    }

    private static double TryReadDurationMs(object player)
    {
        // AVPro：MediaPlayer.Info.GetDurationMs()，其次 Control.GetDurationMs()。
        if (TryReadProperty(player, "Info", out var info) && info is not null)
        {
            var value = TryInvokeDouble(info, "GetDurationMs");
            if (value > 0)
            {
                return value;
            }
        }
        if (TryReadProperty(player, "Control", out var control) && control is not null)
        {
            return TryInvokeDouble(control, "GetDurationMs");
        }
        return -1;
    }

    // ---- 反射工具 ----

    private static bool TryReadProperty(object target, string propertyName, out object? value)
    {
        value = null;
        try
        {
            var property = target.GetType().GetProperty(
                propertyName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (property is null || !property.CanRead || property.GetIndexParameters().Length > 0)
            {
                return false;
            }
            value = property.GetValue(target);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryWriteProperty(object target, string propertyName, object value)
    {
        try
        {
            var property = target.GetType().GetProperty(
                propertyName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (property is null || !property.CanWrite || property.GetIndexParameters().Length > 0)
            {
                return false;
            }
            var converted = Convert.ChangeType(value, property.PropertyType, CultureInfo.InvariantCulture);
            property.SetValue(target, converted);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryInvoke(object target, string methodName, params object[] arguments)
    {
        try
        {
            foreach (var method in target.GetType().GetMethods(
                         BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (!method.Name.Equals(methodName, StringComparison.Ordinal))
                {
                    continue;
                }
                var parameters = method.GetParameters();
                if (parameters.Length != arguments.Length)
                {
                    continue;
                }
                var converted = new object[arguments.Length];
                var ok = true;
                for (var i = 0; i < arguments.Length; i++)
                {
                    try
                    {
                        converted[i] = Convert.ChangeType(
                            arguments[i], parameters[i].ParameterType, CultureInfo.InvariantCulture);
                    }
                    catch
                    {
                        ok = false;
                        break;
                    }
                }
                if (!ok)
                {
                    continue;
                }
                try
                {
                    method.Invoke(target, converted);
                    return true;
                }
                catch
                {
                }
            }
        }
        catch
        {
        }
        return false;
    }

    private static double TryInvokeDouble(object target, string methodName)
    {
        try
        {
            foreach (var method in target.GetType().GetMethods(
                         BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (!method.Name.Equals(methodName, StringComparison.Ordinal) ||
                    method.GetParameters().Length != 0 ||
                    method.ReturnType == typeof(void))
                {
                    continue;
                }
                var result = method.Invoke(target, null);
                if (result is not null)
                {
                    return Convert.ToDouble(result, CultureInfo.InvariantCulture);
                }
            }
        }
        catch
        {
        }
        return -1;
    }
}
