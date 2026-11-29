using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.MapTeleportSample;

// 地图传送示例 mod。
//
// 三条传送路径：
//   1. 钓点级（POI 带 properties.spot）→ RPC `ofcm.map.teleport {mapId, spot}`：
//      gateway 校验归属后经隧道交给 gameserver `TeleportOfcmPlayer` 免旅费落位，
//      并回推 SSE 触发宿主场景切换；场景加载完成（SceneChangedEvent，主线程）
//      后再把本地玩家移动到 POI 坐标。服务端只提交权威位置，客户端从不上报
//      "传送成功"。
//   2. 任意坐标（POI 无 spot）→ 客户端本地写玩家 transform；服务端通过 3/9
//      位置上报自然同步（RF4 的世界位置本来就由客户端上报）。
//   3. 游戏地图点击 → MapClickHook（Harmony + 运行时类型探测）截获世界坐标后
//      走路径 2。混淆类型名需要实机迭代：`!tp-probe` 把候选 dump 到日志，
//      settings 的 clickTypeName / clickMethodName / playerTypeName 用于钉名。
//
// 线程约定：interop 只能在 Unity 主线程调用。聊天命令的同步段（首个 await 之
// 前）、Harmony prefix、SceneChangedEvent 处理器都在主线程上；await 之后的代码
// 一律不碰 interop，位置写入分别安排在上述三处主线程同步段执行。
public sealed class MapTeleportMod : Rf4ModBase
{
    public const string MapContentId = "community.ofcm.map-teleport.lake";
    public const string MapKey = "level_001_lake";
    public const string MapSceneName = "loc1_01";

    private IModContext? _context;
    private MapClickHook? _clickHook;
    private readonly List<MapPointOfInterestDefinition> _pointsOfInterest = new();
    private PendingArrival? _pendingArrival;

    private sealed record PendingArrival(double X, double Y, double Z, string DisplayName);

    public override void OnLoad(IModContext context)
    {
        _context = context;
        _pointsOfInterest.AddRange(context.Maps.GetPointsOfInterest(MapContentId));
        context.Events.Subscribe<SceneChangedEvent>(OnSceneChanged);
        context.Events.Subscribe<MapTeleportRequestedEvent>(OnMapTeleportRequested);
        context.Chat.Register(
            "tp",
            OnTeleportCommand,
            description: "OFCM map teleport: list / jump to declared points, probe click targets.",
            usage: "!tp [id|序号] · !tp-probe");
        _clickHook = new MapClickHook(context, OnWorldClicked);
        _clickHook.TryInstall();
        context.Logger.Info(
            $"Map teleport sample loaded: {MapContentId} with {_pointsOfInterest.Count} teleport POI(s).");
    }

    public override void OnShutdown()
    {
        _clickHook?.Uninstall();
        if (_context is not null)
        {
            _context.Logger.Info("Map teleport sample shutting down.");
        }
    }

    // ---- 聊天命令（主线程同步段：坐标写入在这里直接执行）----

    private ChatCommandResult OnTeleportCommand(ChatCommandContext command)
    {
        if (_context is null)
        {
            return ChatCommandResult.NotHandled;
        }
        if (command.Arguments.Count > 0 &&
            command.Arguments[0].Equals("probe", StringComparison.OrdinalIgnoreCase))
        {
            MapClickHook.RunProbe(_context);
            return ChatCommandResult.HandledLocal("探测结果已写入日志（probe dump in log）");
        }
        if (command.Arguments.Count == 0)
        {
            _context.Ui.Notify(ListTeleportPoints(), 10);
            return ChatCommandResult.HandledLocal();
        }
        var poi = ResolvePointOfInterest(command.Arguments[0]);
        if (poi is null)
        {
            _context.Ui.Notify($"未找到传送点：{command.Arguments[0]}。{ListTeleportPoints()}", 8);
            return ChatCommandResult.HandledLocal();
        }
        if (poi.Properties.TryGetValue("spot", out var spotRaw) && int.TryParse(spotRaw, out var spot) && spot >= 0)
        {
            _ = TeleportToSpotAsync(_context, poi, spot);
            return ChatCommandResult.HandledLocal($"请求权威传送：{poi.DisplayName}（钓点 {spot}）…");
        }
        // 任意坐标：同步段内直接写本地位置（主线程）。
        var moved = PlayerPositionWriter.TryWrite(
            _context, poi.PositionX, poi.PositionY, poi.PositionZ, out var error);
        if (moved)
        {
            _context.Ui.Notify($"已传送到 {poi.DisplayName}（本地坐标移动）", 4);
        }
        else
        {
            _context.Logger.Warn($"本地位置写入失败: {error}");
            _context.Ui.Notify($"本地传送失败：{error}", 6);
        }
        return ChatCommandResult.HandledLocal();
    }

    private string ListTeleportPoints()
    {
        if (_pointsOfInterest.Count == 0)
        {
            return "本 mod 未声明传送点";
        }
        var lines = _pointsOfInterest.Select((poi, index) =>
            $"[{index + 1}] {poi.Id} · {poi.DisplayName}" +
            (poi.Properties.TryGetValue("spot", out var spot) ? $"（钓点 {spot}）" : "（本地坐标）"));
        return "!tp <id|序号> 传送。" + Environment.NewLine + string.Join(Environment.NewLine, lines);
    }

    private MapPointOfInterestDefinition? ResolvePointOfInterest(string key)
    {
        if (int.TryParse(key, out var index) && index >= 1 && index <= _pointsOfInterest.Count)
        {
            return _pointsOfInterest[index - 1];
        }
        return _pointsOfInterest.FirstOrDefault(poi =>
            poi.Id.Equals(key.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    // ---- 路径 1：权威钓点传送 ----

    private static async Task TeleportToSpotAsync(IModContext context, MapPointOfInterestDefinition poi, int spot)
    {
        try
        {
            var result = await context.Rpc.CallAsync(
                "ofcm.map.teleport",
                $$"""{"mapId":"{{MapContentId}}","spot":{{spot}}}""");
            if (!result.Ok)
            {
                context.Logger.Warn($"Authoritative teleport failed: {result.Error}");
                context.Ui.Notify($"权威传送失败：{result.Error}", 6);
                return;
            }
            // gateway 已回推 ofcm.map.teleport SSE，宿主负责场景切换；
            // 场景加载完成后的 SceneChangedEvent 会把玩家放到 POI 坐标上。
            context.Logger.Info($"Authoritative teleport committed: {result.ResultJson}");
        }
        catch (Exception ex)
        {
            context.Logger.Warn($"Authoritative teleport error: {ex.Message}");
            context.Ui.Notify("权威传送不可用（未完成私服内容协商？）", 6);
        }
    }

    // ---- 事件（均为宿主主线程派发）----

    private void OnSceneChanged(SceneChangedEvent evt)
    {
        if (_context is null || _pendingArrival is null)
        {
            return;
        }
        if (!evt.Scene.Name.Equals(MapSceneName, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }
        var arrival = _pendingArrival;
        _pendingArrival = null;
        var moved = PlayerPositionWriter.TryWrite(
            _context, arrival.X, arrival.Y, arrival.Z, out var error);
        if (moved)
        {
            _context.Ui.Notify($"已抵达 {arrival.DisplayName}", 4);
        }
        else
        {
            _context.Logger.Warn($"到达后位置写入失败: {error}");
        }
    }

    private void OnMapTeleportRequested(MapTeleportRequestedEvent evt)
    {
        if (_context is null || !evt.MapId.Equals(MapContentId, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }
        // 记住本次权威传送的目标坐标：宿主完成场景切换后由 OnSceneChanged 写入。
        int? spot = null;
        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(evt.PayloadJson);
            if (document.RootElement.TryGetProperty("spot", out var spotValue) &&
                spotValue.TryGetInt32(out var parsed))
            {
                spot = parsed;
            }
        }
        catch (System.Text.Json.JsonException)
        {
            // 旧版回显 payload 没有 spot：只做场景切换，不做落点写入。
        }
        var poi = _pointsOfInterest.FirstOrDefault(p =>
            spot.HasValue &&
            p.Properties.TryGetValue("spot", out var spotRaw) &&
            int.TryParse(spotRaw, out var poiSpot) && poiSpot == spot.Value);
        if (poi is not null)
        {
            _pendingArrival = new PendingArrival(
                poi.PositionX, poi.PositionY, poi.PositionZ, poi.DisplayName);
        }
    }

    // ---- 路径 3：游戏地图点击（Harmony prefix，主线程）----

    private void OnWorldClicked(double x, double z)
    {
        if (_context is null)
        {
            return;
        }
        // 只保留 x/z，y 取玩家当前高度，避免把玩家钉进地形或抛到空中。
        var moved = PlayerPositionWriter.TryWriteXZ(_context, x, z, out var error);
        if (moved)
        {
            _context.Ui.Notify($"已传送到点击位置 ({x:F1}, {z:F1})", 3);
        }
        else
        {
            _context.Logger.Warn($"地图点击传送失败: {error}");
        }
    }
}
