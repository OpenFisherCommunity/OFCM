using System.Net;
using HarmonyLib;
using Rf4.Ofcm.Api;
using UnityEngine.SceneManagement;

namespace Rf4.Ofcm.VisibleAnglers;

public sealed partial class VisibleAnglersMod : Rf4ModBase
{
    private static VisibleAnglersMod? _active;
    private IModContext _context = null!;
    private Harmony? _hook;
    private bool? _privateSession;
    private bool _privateLaunch;
    private string _status = "等待 OFCM 主线程";
    private int _peers = -1, _rendered = -1, _bones = -1;
    private long _nextDiagnostic;
    private string _equipment = "";
    private Task<(IPAddress Server, IPAddress[] Links)>? _discovery;
    private string _scene = "";
    private long _nextSample, _previous, _retry, _missingSince;
    private LocalAngler _local = new();
    private Pose? _pose;
    private Room? _room;
    private readonly Dictionary<Guid, AnglerView> _views = new();
    private readonly List<Guid> _remove = new();
    private IDisposable? _command;
    private Wardrobe? _art;

    public override void OnLoad(IModContext context)
    {
        _context = context;
        _privateLaunch = Environment.GetEnvironmentVariable("RF4_OFCM_PRIVATE_SERVER_ONLY") == "1";
        var tick = AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(a => a.GetName().Name == "Rf4.Ofcm.Core")
            ?.GetType("Rf4.Ofcm.Core.OfcmHost")?.GetMethod("Tick", Type.EmptyTypes)
            ?? throw new MissingMethodException("OFCM 主线程 Tick 不可用。");
        _hook = new Harmony(context.ModId);
        _hook.Patch(tick, postfix: new HarmonyMethod(typeof(VisibleAnglersMod), nameof(Frame)));
        _active = this;
        InstallFeed(_hook);
        _command = context.Chat.Register("near", _ => ChatCommandResult.HandledLocal(
            _room == null || !_pose.HasValue ? $"多人可见 · {_status}" :
            $"多人可见 · {_scene} · 本人 {_pose?.Vehicle?.Label ?? Pose.Label(_pose?.Action ?? Activity.Idle)} · 灯 {(_pose?.Torch != null ? "开" : "关")} · 鱼 {_pose?.Rig?.Items.Count(p => p.Kind == GearKind.Fish) ?? 0} · 骨骼 {_local.BoneCount}/{Skeleton.Gear} · 同图 {_room.Peers.Count} 人 · 附近 {_views.Count} 人 · 公屏发 {_feed.Sent} 显 {_feed.Shown}"));
    }

    public override void OnSessionStarted(ISessionContext session)
    {
        Reset();
        _privateSession = session.IsPrivateServer;
        if (!session.IsPrivateServer) _status = "非私服会话，未启用";
    }

    private static void Frame()
    {
        var self = _active;
        if (self == null || Environment.TickCount64 < self._retry) return;
        // OFCM 0.8 does not project Il2CppSystem.Guid. Its session callback can
        // be absent even after login. Keep the OFCM launch gate, a live player,
        // a water scene and both private address checks mandatory in that case.
        if (!Room.CanProbe(self._privateLaunch, self._privateSession))
        {
            self._status = "未确认私服环境";
            return;
        }
        try { self.Update(); }
        catch (Exception error)
        {
            self._retry = Environment.TickCount64 + 5000;
            self._status = $"{self._status} · {error.GetBaseException().GetType().Name}，5 秒后重试";
            self._context.Logger.Warn("多人可见 · " + self._status, error.GetBaseException());
            self.Reset();
        }
    }

    private void Update()
    {
        var now = Environment.TickCount64;
        var scene = SceneManager.GetActiveScene().name ?? "";
        if (scene != _scene)
        {
            Reset();
            _scene = scene;
        }
        if (!scene.StartsWith("level_", StringComparison.Ordinal))
        {
            _status = $"等待进入水域 · {scene}";
            return;
        }
        _status = "检查局域网模拟器地址";
        _discovery ??= Task.Run(Room.Discover);
        if (!_discovery.IsCompleted) return;
        var links = _discovery.GetAwaiter().GetResult();
        _status = $"等待本机钓手 · {scene}";
        if (now >= _nextSample)
        {
            _nextSample = now + 50;
            if (!_local.Read(_context, scene, now, out var p))
            {
                _pose = null;
                if (_missingSince == 0) _missingSince = now;
                if (now - _missingSince > 500)
                {
                    Reset();
                    _retry = now + 500;
                }
                return;
            }
            _missingSince = 0;
            _pose = p with { Notices = _feed.Current(now) };
        }
        if (_pose is not Pose local) return;
        if (_room == null)
        {
            _status = "加入 UDP 组播";
            _room = new Room(scene, links.Server, links.Links);
            var source = _privateSession == true ? "OFCM 会话" : "OFCM 0.8 水域探测";
            _context.Logger.Info($"多人可见已启动 · {source} · {scene} · UDP 42741");
        }
        _status = "收发局域网姿态";
        _room.Tick(local, now);
        ShowFeed(now);
        _status = "显示原版人物";
        _art?.Step();
        var dt = (now - _previous) / 1000f;
        _previous = now;
        _remove.Clear();
        foreach (var id in _views.Keys)
            if (!_room.Peers.TryGetValue(id, out var peer) || !Near(peer.Pose, local)) _remove.Add(id);
        foreach (var id in _remove)
        {
            _views[id].Dispose();
            _views.Remove(id);
        }
        foreach (var (id, peer) in _room.Peers)
        {
            if (!Near(peer.Pose, local)) continue;
            if (!_views.TryGetValue(id, out var view))
                _views[id] = view = new AnglerView(_art ??= new Wardrobe());
            view.Draw(peer.Pose, local, dt);
        }
        if (now >= _nextDiagnostic)
        {
            _nextDiagnostic = now + 1000;
            var rendered = _views.Values.Count(v => v.HasBody);
            var equipment = $"本机 {_local.GearDescription} · 远端 " +
                string.Join(" / ", _views.Values.Select(v => v.GearDescription));
            if (equipment != _equipment)
            {
                _equipment = equipment;
                _context.Logger.Info("多人可见 · " + equipment);
            }
            if (_peers != _room.Peers.Count || _rendered != rendered || _bones != _local.BoneCount)
            {
                _peers = _room.Peers.Count;
                _rendered = rendered;
                _bones = _local.BoneCount;
                _context.Logger.Info($"多人可见 · 骨骼 {_bones}/{Skeleton.Gear} · 同图 {_peers} · 显示 {_rendered}");
            }
        }
    }

    private static bool Near(Pose other, Pose local) =>
        (other.Position - local.Position).LengthSquared() <= (other.Vehicle != null ? 220 * 220 : 100 * 100);

    private void Reset()
    {
        _room?.Dispose();
        _room = null;
        foreach (var view in _views.Values) view.Dispose();
        _views.Clear();
        _art?.Dispose();
        _art = null;
        _scene = "";
        _local = new LocalAngler();
        _feed = new FishingFeed();
        _captured.Clear(); _warned = false;
        _discovery = null;
        _pose = null;
        _nextSample = _missingSince = _nextDiagnostic = 0;
        _peers = _rendered = _bones = -1;
    }

    public override void OnSessionEnded(ISessionContext session)
    {
        _privateSession = false;
        _status = "会话已结束";
        Reset();
    }

    public override void OnShutdown()
    {
        _active = null;
        _hook?.UnpatchSelf();
        _command?.Dispose();
        Reset();
    }
}
