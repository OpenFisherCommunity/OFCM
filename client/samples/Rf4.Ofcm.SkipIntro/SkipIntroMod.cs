using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.SkipIntro;

// 跳过开机开场：白屏 → 光敏提示 → Logo 视频，直接进入登录界面。
//
// 由 Update 补丁在开场场景就绪后请求加载目标场景，激活成功后才卸载开场场景。
//
// 请求失败时自动回退：开场照常播放，但对命中 OP_logo 的播放器 Play() 做快进，
// 保证不会卡在等视频结束。
//
// 纯反射实现，无编译期 Unity / AVPro 引用；interop 未就绪时跳过并在 GameReady 后重试。
public sealed class SkipIntroMod : Rf4ModBase
{
    private IModContext? _context;
    private VideoIntroSkipHook? _hook;

    public override void OnLoad(IModContext context)
    {
        _context = context;
        _hook = new VideoIntroSkipHook(context);
        // mod 可能在启动视频已开始后才加载，安装完先补扫一遍正在播的视频。
        _hook.TryInstall();
        _hook.SweepPlayingVideos();

        context.Chat.Register(
            "skipintro",
            _ =>
            {
                context.Ui.Notify(_hook?.Describe() ?? "跳过开场：hook 未安装", 8);
                return ChatCommandResult.HandledLocal();
            },
            description: "OFCM skip-intro: show hook status and skip counters.",
            usage: "!skipintro");
    }

    public override void OnGameReady()
    {
        // BepInEx 插件早期加载时 interop 可能尚未就绪，这里补装一次。
        _hook?.TryInstall();
        _hook?.SweepPlayingVideos();
    }

    public override void OnShutdown()
    {
        _hook?.Uninstall();
        _hook = null;
        _context?.Logger.Info("Skip intro mod unloaded.");
    }
}
