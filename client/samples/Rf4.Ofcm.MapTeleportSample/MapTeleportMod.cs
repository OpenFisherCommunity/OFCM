using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.MapTeleportSample;

// 地图传送示例 mod（纯客户端实现）。
//
// 角色的可见位置是客户端内存数据（服务端通过 3/9 位置上报自然跟随），
// 因此传送 = 客户端内存操作：调用 Fisher（玩家实体）自带的放置 API
// oaihfdcbafc(Vector3 position, Vector3 euler)，与游戏切图后放置玩家的
// 行为完全一致（反编译 RF4.Client.FishingScene.Fisher 可见）。
//
// 入口：
//   1. `!tp save <名字>`：把当前位置存为书签（真实坐标来自游戏本身）；
//      `!tp <名字>` 回到书签；`!tp list` 列出；`!tp del <名字>` 删除。
//   2. 游戏纸图点击 → MapClickHook postfix 捕获 RUIPaperMapWidget.
//      ogigapphnhg(Vector2)→Vector3 的转换结果（游戏自己的屏幕点→世界坐标，
//      含地形 y），把角色直接放到点击位置——坐标永远来自游戏本身，
//      不手写任何"演示坐标"（编造坐标会落到湖外，小地图显示 -5:06）。
//
// 线程约定：interop 只能在 Unity 主线程调用（聊天命令同步段、Harmony postfix）。
public sealed class MapTeleportMod : Rf4ModBase
{
    private IModContext? _context;
    private MapClickHook? _clickHook;
    private readonly Dictionary<string, (double X, double Y, double Z)> _bookmarks =
        new(StringComparer.OrdinalIgnoreCase);
    private bool _inSession;
    private int _visit;

    private void ResetVisit()
    {
        _visit++;
        _bookmarks.Clear();
        _clickHook?.ResetHover();
    }

    public override void OnSessionStarted(ISessionContext session)
    {
        ResetVisit();
        _inSession = session.IsPrivateServer;
        if (_inSession) _clickHook?.TryInstall();
    }

    public override void OnSessionEnded(ISessionContext session)
    {
        _inSession = false;
        ResetVisit();
    }

    public override void OnLoad(IModContext context)
    {
        _context = context;
        context.Chat.Register(
            "tp",
            OnTeleportCommand,
            description: "OFCM map teleport: save/current-position bookmarks and paper-map click teleport.",
            usage: "!tp save <名字> · !tp <名字> · !tp list · !tp del <名字>");
        _clickHook = new MapClickHook(context, OnWorldClicked);
        context.Events.Subscribe<SceneChangedEvent>(_ => ResetVisit());
        context.Chat.Register("tp-probe", _ =>
        {
            MapClickHook.RunProbe(context);
            return ChatCommandResult.HandledLocal();
        }, description: "List available paper map widgets.");
        context.Logger.Info("Map teleport sample loaded (Fisher.oaihfdcbafc placement).");
    }

    public override void OnShutdown()
    {
        _inSession = false;
        ResetVisit();
        _clickHook?.Uninstall();
        _clickHook = null;
        _context = null;
    }

    // ---- 聊天命令（主线程同步段：位置写入在这里直接执行）----

    private ChatCommandResult OnTeleportCommand(ChatCommandContext command)
    {
        if (_context is null)
        {
            return ChatCommandResult.NotHandled;
        }
        if (!_inSession)
            return ChatCommandResult.HandledLocal("请先进入单机水域，再使用地图传送。");
        var args = command.Arguments;
        if (args.Count == 0 || args[0].Equals("list", StringComparison.OrdinalIgnoreCase))
        {
            _context.Ui.Notify(ListBookmarks(), 10);
            return ChatCommandResult.HandledLocal();
        }
        if (args[0].Equals("save", StringComparison.OrdinalIgnoreCase))
        {
            if (args.Count < 2)
            {
                _context.Ui.Notify("用法：!tp save <名字>", 6);
                return ChatCommandResult.HandledLocal();
            }
            return SaveBookmark(args[1]);
        }
        if (args[0].Equals("del", StringComparison.OrdinalIgnoreCase))
        {
            if (args.Count < 2 || !_bookmarks.Remove(args[1]))
            {
                _context.Ui.Notify($"书签不存在：{(args.Count > 1 ? args[1] : "(空)")}", 6);
                return ChatCommandResult.HandledLocal();
            }
            _context.Ui.Notify($"已删除书签 {args[1]}", 4);
            return ChatCommandResult.HandledLocal();
        }

        var name = args[0];
        if (!_bookmarks.TryGetValue(name, out var target))
        {
            _context.Ui.Notify($"书签不存在：{name}。{ListBookmarks()}", 8);
            return ChatCommandResult.HandledLocal();
        }
        var moved = PlayerPositionWriter.TryWrite(
            _context, target.X, target.Y, target.Z, out var error);
        if (moved)
        {
            _context.Ui.Notify($"已传送到书签 {name}", 4);
        }
        else
        {
            _context.Logger.Warn($"本地传送失败: {error}");
            _context.Ui.Notify($"本地传送失败：{error}", 6);
        }
        return ChatCommandResult.HandledLocal();
    }

    private ChatCommandResult SaveBookmark(string name)
    {
        if (_context is null) return ChatCommandResult.NotHandled;
        var current = PlayerPositionWriter.ReadCurrentPosition(_context, out var error);
        if (current is null)
        {
            _context.Logger.Warn($"读取当前位置失败: {error}");
            _context.Ui.Notify($"读取当前位置失败：{error}", 6);
            return ChatCommandResult.HandledLocal();
        }
        _bookmarks[name] = current.Value;
        _context.Ui.Notify(
            $"书签 {name} 已保存：({current.Value.X:F1}, {current.Value.Y:F1}, {current.Value.Z:F1})", 5);
        return ChatCommandResult.HandledLocal();
    }

    private string ListBookmarks()
    {
        if (_bookmarks.Count == 0)
        {
            return "暂无书签。用法：!tp save <名字> 保存当前位置；打开纸图点击任意位置也可直接传送。";
        }
        var lines = _bookmarks.Select(kv =>
            $"{kv.Key}  ({kv.Value.X:F1}, {kv.Value.Y:F1}, {kv.Value.Z:F1})");
        return "书签：" + Environment.NewLine + string.Join(Environment.NewLine, lines);
    }

    // ---- 纸图点击（Harmony postfix，主线程）：任意坐标直接传送 ----

    private void OnWorldClicked(double mapX, double mapZ)
    {
        if (!_inSession || _context is null) return;
        var visit = _visit;
        // 地图坐标 → 物理（世界）坐标换算：物理 (x, z) 在地图上显示为
        // (x/5, z/5)——实测传送物理 (-25, 30) 时小地图显示 "-5:06"，
        // 实测点 (90, 116) 落地物理 (450, 580) 后显示 "90:116"，两例一致：
        // world = (mapX * 5, mapZ * 5)，Z 轴不取反。
        var worldX = mapX * 5.0;
        var worldZ = mapZ * 5.0;
        // 确认弹窗：用户在超时前点"确认传送"才执行放置（回调在主线程）。
        // 地图是二维平面，Y 取角色当前高度。
        _context.Ui.Confirm(
            "地图传送",
            $"传送到点击位置？\n地图 ({mapX:F0}, {mapZ:F0}) → 世界 ({worldX:F1}, {worldZ:F1})",
            () =>
            {
                if (!_inSession || _visit != visit || _context is null) return;
                // 落地高度 = max(当前高度, 目标地形高度 + 0.5)：
                //   - 传到高处：站在目标地面之上；
                //   - 传到低处/水面：悬空（不拒绝任何位置，游戏允许悬停）；
                //   - 永不低于地面，避免掉进地底触发强制回收。
                var current = PlayerPositionWriter.ReadCurrentPosition(_context, out _);
                var currentY = current?.Y ?? 0;
                var hasGround = PlayerPositionWriter.TrySampleGroundHeight(
                    _context, worldX, worldZ, out var groundY, out _);
                var targetY = hasGround ? Math.Max(currentY, groundY + 0.5) : currentY;
                var moved = PlayerPositionWriter.TryWrite(_context, worldX, targetY, worldZ, out var error);
                if (moved)
                {
                    _context.Ui.Notify($"已传送到 ({worldX:F1}, {targetY:F1}, {worldZ:F1})", 3);
                }
                else
                {
                    _context.Logger.Warn($"地图点击传送失败: {error}");
                    _context.Ui.Notify($"地图点击传送失败：{error}", 6);
                }
            },
            10);
    }
}
