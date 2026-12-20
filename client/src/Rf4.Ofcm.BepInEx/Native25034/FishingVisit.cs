using System.Text.Json;
using Rf4.Ofcm.Api;
using Rf4.Ofcm.Core;
using RF4.Client.FishingScene;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Rf4.Ofcm.BepInEx;

internal sealed partial class BepInExAssetService
{
    internal void PreparePrimary(MapContentDefinition map)
    {
        if (!WaterRoutes.IsIndependent(map) || map.SceneName != map.MapKey ||
            !TryPrepareMapScene(map.SceneName))
            throw new InvalidDataException("独立场景尚未装配，请在 Hub 重新准备世界。");
        if (!EnsureMapFish(map)) throw new InvalidDataException("无法准备鱼种资源");
    }

    internal void PrepareVisit(MapContentDefinition map)
    {
        if (string.IsNullOrWhiteSpace(map.AssetBundleFile) || string.IsNullOrWhiteSpace(map.SceneAssetPath)
            || !TryGetBundle(map.Id, out var bundle) || bundle == null ||
            !ReadScenePaths(map, bundle).Contains(map.SceneAssetPath,StringComparer.OrdinalIgnoreCase) ||
            !string.Equals(Path.GetFileNameWithoutExtension(map.SceneAssetPath),map.SceneName,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("地图资源与声明不符");
        if (!EnsureMapFish(map)) throw new InvalidDataException("无法准备鱼种资源");
    }
}

// Keep the client avatar (including the held rig) and its departure pose
// together. Neither the server receipt nor a re-opened selector changes it.
internal sealed record WaterPlayer(Vector3 Position, Vector3 Facing,
    Func<bool> Present, Action<Vector3, Vector3> Move)
{
    internal static WaterPlayer Capture()
    {
        var player = Object.FindObjectOfType<Fisher>();
        if (!player) throw new InvalidOperationException("请先进入游戏中的湖区");
        return new WaterPlayer(player.hakkalidinh, new Vector3(0, player.transform.eulerAngles.y, 0),
            () => player, (position, facing) =>
            {
                player.oaihfdcbafc(position, facing);
                Physics.SyncTransforms();
            });
    }
}

// Single Unity-thread state machine. An additive scene must be ready and a real
// floor found before the server switches the player's roster. RPC is never
// awaited on Unity's thread, and task continuations never call Unity APIs.
internal sealed class FishingVisit : IDisposable
{
    // Read from Unity 2022.3, not the interop assembly's null Constant rows.
    private const LoadSceneMode Additive = (LoadSceneMode)1;
    private const QueryTriggerInteraction IgnoreTriggers = (QueryTriggerInteraction)1;
    private readonly BepInExAssetService _assets;
    private readonly IModRpcTransport _rpc;
    private readonly Action<string> _say;
    private readonly Action<string> _log;
    private readonly IContentCatalog _catalog;
    private MapContentDefinition? _map;
    private string _owner="";
    private Vector3 _landing;
    private WaterPlayer? _player;
    private bool HasPlayer => _player?.Present() == true;
    private AsyncOperation? _operation;
    private Task<ModRpcResult>? _call;
    private CancellationTokenSource? _deadline;
    private bool _ready, _entered, _ownsScene;
    private string _action="";
    private long _check, _sync;
    private int _shore;
    private bool InScene => SceneManager.GetActiveScene().handle == _shore;
    private const long SyncPeriod = 30000;
    private bool _detached;

    internal FishingVisit(IContentCatalog catalog, BepInExAssetService assets, IModRpcTransport rpc, Action<string> say, Action<string> log)
    {
        _catalog=catalog;_assets=assets;_rpc=rpc;_say=say;_log=log;
    }

    internal WaterLoading? Loading { get; private set; }
    private AsyncOperation? _unloading;
    private int? _retiring;
    internal bool IsReturningScene(int handle) =>
        _retiring == handle && _shore != handle && SceneManager.GetActiveScene().handle == _shore;

    private AsyncOperation Release(Scene scene)
    {
        _retiring=scene.handle;
        try { return SceneManager.UnloadSceneAsync(scene) ?? throw new InvalidOperationException("场景无法卸载"); }
        catch { _retiring=null; throw; }
    }
    private bool _presenting;
    private bool _departing;
    private Action? _close;
    internal bool Busy => Loading != null || _operation != null || _unloading != null || _call != null;
    internal string? Active => _primary?.Id ?? (_entered ? _map?.Id : null);
    internal string? OriginKey => _entered ? _map?.Properties.GetValueOrDefault("hostLevel") : null;
    internal bool OwnsUnload(int handle) => _retiring==handle;
    internal bool MaySelect(MapContentDefinition map) => !_entered || _map?.Id==map.Id || WaterRoutes.IsIndependent(map);
    internal IslandWorld? World { get; private set; }
    private MapContentDefinition? _primary;
    private int? _settled, _retired;

    internal bool CanDepart()
    {
        if (_action=="status" && _call!=null) { _deadline?.Cancel(); _call=null; }
        if (World?.Driving==true) { _say("请先停稳，按 E 离开驾驶位。"); return false; }
        if (Busy) { _say("正在切换钓场，请稍候。");return false; }
        return true;
    }

    internal void PrepareScene(MapContentDefinition map) => _assets.PreparePrimary(map);

    internal bool PreparePrimary(MapContentDefinition map)
    {
        if (!CanDepart() || !_ready) return false;
        _assets.PreparePrimary(map);
        return true;
    }

    private void ReleasePrimary()
    {
        _primary=null;
        var previous=World;
        World=null;
        previous?.Dispose();
    }

    // The stock loader owns every primary scene. Observe only the committed
    // destination; never load another scene or replay movement on entry.
    internal void HandoffToGame()
    {
        _retired=_settled;
        ReleasePrimary();
        if (_entered) { _deadline?.Cancel(); Clear(); }
    }

    private void BindPrimary()
    {
        var scene=SceneManager.GetActiveScene();
        if (scene.handle==_settled || scene.handle==_retired || !scene.isLoaded) return;
        ReleasePrimary();
        _retired=null;
        var map=_catalog.Maps.SingleOrDefault(m=>WaterRoutes.IsIndependent(m) && m.SceneName==scene.name);
        if (map==null) { _settled=scene.handle; return; }
        if (!_ready || !Object.FindObjectOfType<Fisher>()) return;
        _settled=scene.handle;
        _log($"Water arriving {scene.name}, handle={scene.handle} path={scene.path}");
        try
        {
            _assets.PreparePrimary(map);
            if (!_catalog.TryGet(map.Id,out var record) || record==null)
                throw new InvalidDataException("水域已移除");
            var marker=map.Properties.GetValueOrDefault("landing","Land");
            var root=scene.GetRootGameObjects().Single(o=>o.transform.Find(marker)!=null);
            var landing=root.transform.Find(marker).position;
            using var data=JsonDocument.Parse(map.DataJson);
            var spawn=data.RootElement.GetProperty("spawn").GetProperty("position");
            var declared=new Vector3(spawn[0].GetSingle(),spawn[1].GetSingle(),spawn[2].GetSingle());
            if (!((landing-declared).sqrMagnitude<=.01f))
                throw new InvalidDataException("地图出生点与数据包不符");
            World=new IslandWorld(map,scene,root,_assets,_log);
            World.Activate();
            World.BindFleet(landing,_rpc,record.OwnerModId,_say);
            _primary=map;
        }
        catch(Exception ex)
        {
            ReleasePrimary();
            _log("Water arrival error: "+ex);
            _say("水域初始化失败："+ex.GetBaseException().Message);
            return;
        }
        if (WaterStopLayout.Enabled(map))
            _say($"已到达{map.DisplayName}。走近并看向救生圈或车站牌，按 F 选择目的地。");
    }

    private Scene SceneNow() => SceneManager.GetSceneByName(_map!.SceneName);

    internal void Travel(MapContentDefinition map, kaeddljglhl target, Action close, Func<WaterPlayer>? capture = null)
    {
        if (WaterRoutes.IsIndependent(map) || World!=null) return;
        // Only a legacy additive excursion can reach this path.
        if (_action=="status" && _call!=null) { _deadline?.Cancel(); _call=null; }
        if (World?.Driving==true) { _say("请先停稳，按 E 离开驾驶位。"); return; }
        if (Busy) { _say("正在切换钓场，请稍候。"); return; }
        if (!_ready) { _say("等待本地服务端同步水域后再出发。"); return; }
        if (_entered && _map?.Id != map.Id) return;
        try
        {
            if (!_entered)
            {
                if (!_catalog.TryGet(map.Id,out var def) || def==null)
                    throw new InvalidDataException("水域已移除");
                Begin(map,def.OwnerModId,(capture ?? WaterPlayer.Capture)());
            }
            _close=close;
            Loading = new WaterLoading(map, target, _entered, _assets, _log);
            _departing=true;
        }
        catch(Exception ex)
        {
            StopLoading();
            if (!_entered) Clear();
            _say("暂时无法出发："+ex.GetBaseException().Message);
            _log("Water travel: "+ex);
        }
    }

    private void StopLoading()
    {
        Loading?.Dispose();
        Loading=null; _departing=false; _presenting=false; _close=null;
    }

    private void CloseSelector()
    {
        var close=_close;
        _close=null;
        try { close?.Invoke(); } catch(Exception ex) { _log("Selector already closed: "+ex.Message); }
    }

    private void Begin(MapContentDefinition map, string owner, WaterPlayer player)
    {
        var prior=SceneManager.GetSceneByName(map.SceneName);
        if (prior.IsValid() && prior.isLoaded) throw new InvalidOperationException("钓场正在关闭，请稍后重试");
        _map=map;_owner=owner;_action="load";
        _player=player;
        _shore=SceneManager.GetActiveScene().handle;
    }

    private void StartLoading()
    {
        _departing=false;
        if (_entered) { Send("leave"); return; }
        if (!HasPlayer || !_ready || SceneManager.GetActiveScene().handle!=_shore)
            throw new InvalidOperationException("场景或角色不可用");
        var map=_map!;
        Loading!.Progress(.12f,"正在载入水域…");
        _assets.PrepareVisit(map);
        _operation=SceneManager.LoadSceneAsync(map.SceneAssetPath!,Additive);
        if (_operation==null) throw new InvalidDataException("场景无法加载");
        _ownsScene=true;
    }

    private void Send(string action)
    {
        _deadline?.Dispose();
        _deadline=new CancellationTokenSource(TimeSpan.FromSeconds(8));
        _action=action;
        _call=_rpc.CallAsync(_owner,"ofcm.map.teleport",JsonSerializer.Serialize(new { mapId=_map!.Id,spot=0,visit=action }),_deadline.Token);
    }

    private void Clear()
    {
        try
        {
            if (_map!=null && _ownsScene)
            {
                var scene=SceneNow();
                if (scene.IsValid() && scene.isLoaded) _unloading=Release(scene);
            }
        }
        catch(Exception ex) { _log("Island unload: "+ex.Message); }
        _entered=false;_map=null;_player=null;_ownsScene=false;_operation=null;
        _call=null;_deadline?.Dispose();_deadline=null;_detached=false;_close=null;_action="";
    }

    private void Back()
    {
        try
        {
                if (_entered && HasPlayer && SceneManager.GetActiveScene().handle==_shore)
                _player!.Move(_player.Position,_player.Facing);
        }
        finally { Clear(); }
    }

    private void OnLanding()
    {
        var scene=SceneNow();
        if (!scene.IsValid() || !scene.isLoaded || !HasPlayer || !_ready || SceneManager.GetActiveScene().handle!=_shore) throw new InvalidOperationException("场景或角色不可用");
        var marker=_map!.Properties.GetValueOrDefault("landing","Land");
        var root=scene.GetRootGameObjects().FirstOrDefault(o=>o.transform.Find(marker)!=null);
        if (!root) throw new InvalidDataException("缺少登岛位置");
        var landing=root!.transform.Find(marker).position;
        Physics.SyncTransforms();
        if (!Physics.Raycast(landing+Vector3.up*.1f,Vector3.down,out var hit,1.2f,~0,IgnoreTriggers)
            || hit.collider.gameObject.scene.handle!=scene.handle)
            throw new InvalidDataException("登岛位置未找到甲板");
        _landing=hit.point+Vector3.up*.16f;
        _log($"OFCM visit prepared {_map.Id}: scene={scene.name}, y={_landing.y:F2}");
        Loading?.Progress(.78f,"正在确认钓场和钓组…");
        Send("enter");
    }

    private void OnAck(ModRpcResult result)
    {
        if (!result.Ok)
        {
            string reason=result.Error??"无响应";
            _log($"Visit {_map!.Id} {_action}: {reason}");
            StopLoading();
            if (_entered && (reason.Contains("visit_unavailable") || reason.Contains("map_not_found") || reason.Contains("session_not_found")))
            {
                Back();
                _say("服务端已结束本次行程，已返回原岸。");
                return;
            }
            if (_action=="status") return;
            if (_action=="enter" && result.HttpStatusCode==null) CancelRemote();
            if (reason.Contains("retrieve_rig_first")) _say("请先收起钓组，处理完渔获后再切换钓场。");
            else if (reason.Contains("visit_requires_host")) _say("请先回到指定湖区再进入。");
            else if (reason.Contains("visit_level_required")) _say("角色等级还未达到该水域的要求。");
            else _say("切换钓场失败，请稍后重试。");
            if (!_entered) Clear();
            return;
        }
        using var doc=JsonDocument.Parse(result.ResultJson);
        var body=doc.RootElement;
        if (body.GetProperty("mapId").GetString()!=_map!.Id) throw new InvalidDataException("确认的地图不一致");
        bool active=body.GetProperty("active").GetBoolean();
        string? level=body.GetProperty("level").GetString();
        _log($"OFCM visit {_action}: {_map.Id} level={level} active={active}");
        if (!active) {
            if (_action=="enter") throw new InvalidOperationException("服务端尚未确认入岛");
            Loading?.Progress(.82f,"正在恢复原岸…");
            CloseSelector();
            Back();
            _presenting=Loading!=null;
            if (!_presenting) _say("已回到原湖，恢复原钓场鱼种。");
            return;
        }
        if (level!=WaterRoutes.Location(_map) || _action=="leave") throw new InvalidDataException("钓场状态未同步");
        if (!_entered)
        {
            if (!HasPlayer) throw new InvalidOperationException("角色已切换");
            Loading?.Progress(.92f,"正在安放钓具…");
            CloseSelector();
            _entered=true;
            _sync=Environment.TickCount64+SyncPeriod;
            _player!.Move(_landing,Vector3.zero);
            _presenting=Loading!=null;
        }
    }

    internal void Tick(bool ready)
    {
        if (ready && !_ready && _entered) _sync=0;
        _ready=ready;
        try
        {
            BindPrimary();
            World?.Tick(ready && Loading==null);
            if (_unloading is { isDone:true }) { _unloading=null; _retiring=null; }
            if (Loading is { } screen)
            {
                if (screen.Expired || (screen.Presented && !screen.Visible))
                {
                    _log("Water load stopped: timeout or dialog closed: "+_action);
                    StopLoading();
                    if (_entered) { _sync=0; }
                    else if (_operation is {isDone:false}) { _detached=true; }
                    else if (_map!=null) { _deadline?.Cancel(); if (_action=="enter") CancelRemote(); Clear(); }
                    _say("请在水域列表中确认当前位置。");
                    return;
                }
                if (_presenting)
                {
                    if (_unloading != null) return;
                    if (screen.ReadyToReveal())
                    {
                        screen.Finish();
                        StopLoading();
                    }
                    return;
                }
                if (_departing)
                {
                    if (!screen.Presented) return;
                    StartLoading();
                }
            }
            if (_operation!=null)
            {
                if (!_operation.isDone)
                {
                    Loading?.Progress(.12f+.58f*_operation.progress,"正在载入水域…");
                    return;
                }
                _operation=null;
                if (_detached) { Clear();return; }
                OnLanding();
            }
            if (_call is {IsCompleted:true} task)
            {
                _call=null;
                OnAck(task.GetAwaiter().GetResult());
            }
            if (_entered && Environment.TickCount64>=_check)
            {
                _check=Environment.TickCount64+1000;
                if (!HasPlayer || !InScene || !SceneNow().isLoaded) { Detach();return; }
                if (_ready && !Busy && Environment.TickCount64>=_sync)
                {
                    _sync=Environment.TickCount64+SyncPeriod;
                    Send("status");
                }
            }
        }
        catch(Exception ex)
        {
            StopLoading();
            _log("OFCM map visit "+_action+": "+ex.GetBaseException().Message);
            if (!_entered) { if (_action=="enter") CancelRemote();Clear(); }
            else if (_action=="enter") { CancelRemote();Back(); }
            else if (_action=="status") return;
            else if (_action=="leave") { _sync=0; _close=null; }
            _say("钓场切换未完成，请重新打开水域列表确认。");
        }
    }

    private void CancelRemote()
    {
        if (_map==null) return;
        try {
            _= _rpc.CallAsync(_owner,"ofcm.map.teleport",JsonSerializer.Serialize(new { mapId=_map.Id,spot=0,visit="leave" }),CancellationToken.None);
        } catch(Exception ex) { _log("Visit ended locally: "+ex.Message); }
    }
    internal void Detach()
    {
        StopLoading();
        ReleasePrimary();
        _settled=null;
        _retired=null;
        if (_map==null) return;
        _deadline?.Cancel();
        if (_operation!=null && !_operation.isDone) { _detached=true;return; }
        CancelRemote();
        Back();
    }
    public void Dispose()=>Detach();
}
