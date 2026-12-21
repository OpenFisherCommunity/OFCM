using RF4.Client.FishingScene;
using Rf4.Ofcm.Core;
using Rf4.Ofcm.Api;
using UnityEngine;
using UnityEngine.InputSystem;
using Object=UnityEngine.Object;
using System.Text.Json;

namespace Rf4.Ofcm.BepInEx;

// One local driver, any number of independently authored parking places.
// A parked skiff is a solid fishing deck; mounts never change home or save
// an official vehicle id. Only completed RPCs are consumed on Unity's thread.
internal sealed class WaterFleet : IDisposable
{
    internal const float ExitSpeed = .78f;
    private static WaterFleet? _instance;
    private readonly Action<string> _say, _log;
    private readonly Func<string,string,CancellationToken,Task<ModRpcResult>> _send;
    private readonly MapContentDefinition _map;
    private readonly WaterChart _chart;
    private readonly List<Object> _owned=new();
    private readonly List<WaterRig> _rigs=new();
    private readonly Vector3 _landing;
    private WaterHelm? _input;
    private GameObject? _crest, _simple, _current;
    private RF4.Client.Water.WaterbodyController? _surface;
    private WaterRig? _moving;
    private readonly WaterRideState<WaterRig> _ride = new();
    private WaterRig? _surveyed;
    private int _lineFrame=-1;
    private long _nextLineError;
    private Vector3 _ashore;
    private bool _canLand;
    private long _nextSurvey;
    private readonly NativeBoardingPrompt _boarding;
    private readonly WaterMotorAudio _sound;
    private IWaterRider? _rider;
    private float _brakeTime;
    private Vector2 _axes;
    private Vector3 _outward;
    private bool _atEdge;
    private bool _brake,_disposed;
    private long _renew,_valid,_nextScan;
    private Task<ModRpcResult>? _request;
    private CancellationTokenSource? _deadline;
    internal bool Occupied => _moving!=null || (_ride.Requested!=null && _ride.Action=="drive");

    internal WaterFleet(MapContentDefinition map,WaterChart chart,GameObject root,Vector3 landing,
        IModRpcTransport rpc,string owner,Action<string> say, Action<string> log)
    {
        _send=(action,vehicle,ct)=>rpc.CallAsync(owner,"ofcm.map.teleport",
            JsonSerializer.Serialize(new {mapId=map.Id,spot=0,visit=action,vehicle}),ct);
        _chart=chart;
        _map=map;
        _say=say;
        _boarding=new NativeBoardingPrompt(log);
        _sound=new WaterMotorAudio(log);
        _log=log;
        _landing=landing;
        try
        {
            foreach(var item in WaterTransport.Read(map,chart))
            {
                var node=root.transform.Find(item.Node);
                if(!node) throw new InvalidDataException("缺少载具节点："+item.Node);
                if(item.IsBoat) _input??=new WaterHelm();
                _rigs.Add(new WaterRig(node.gameObject,item,_owned));
            }
            if(_rigs.Count>0)
            {
                _instance=this;
                _log($"Water vehicles: {map.Id} stations={_rigs.Count}.");
            }
        }
        catch {Dispose();throw;}
    }

    internal void WatchSurface(NativeWaterShell water)
    {
        if (_input == null) return;
        _crest = water.Crest?.gameObject;
        _simple = water.Simple?.gameObject;
        _surface = water.Controller;
        _current = ActiveSurface();
    }

    private GameObject? ActiveSurface()
    {
        if (!_crest) return _simple && _simple!.activeInHierarchy ? _simple : null;
        if (!_simple) return _crest!.activeInHierarchy ? _crest : null;
        // 25034 WaterbodyController.iacjdibjnab can switch renderers and
        // triggers without disabling p_water2. Both roots remain active then.
        if (_crest!.activeInHierarchy != _simple!.activeInHierarchy)
            return _crest.activeInHierarchy ? _crest : _simple;
        if (!_crest.activeInHierarchy || !_surface) return null;
        var chosen = _surface!.ejmefkcbijj?.TryCast<Component>()?.gameObject;
        return chosen == _crest || chosen == _simple ? chosen : null;
    }

    // A quality change disables the previous water system before the next
    // physics trigger. BodyEnvironment retains that sampler even when parked.
    private void RefreshSurface()
    {
        var current = ActiveSurface();
        if (current == null || _current == current) return;
        var water = current.GetComponent<RF4.Client.Water.Water5_Interface>()?.Cast<hfkdhnphnka>()
            ?? current.GetComponent<RF4.Client.Water.Water5_Interface49>()?.Cast<hfkdhnphnka>()
            ?? current.GetComponent<RF4.Client.Water.Water4_Interface>()?.Cast<hfkdhnphnka>()
            ?? current.GetComponent<RF4.Client.Water.Water2>().Cast<hfkdhnphnka>();
        foreach (var rig in _rigs)
        {
            if (!rig.Spec.IsBoat || !rig.Root) continue;
            foreach (var sample in rig.Root.GetComponentsInChildren<RF4.Client.BodyPhysics.BodyEnvironment>(true))
                sample.OnWaterTriggerEnter(water);
        }
        _current = current;
        _log("Boat surface: " + current.name);
    }

    private void Send(string action,WaterRig rig)
    {
        // All entry points share this gate, including a nearby second vehicle.
        if (!_ride.TryBegin(action, rig)) return;
        _deadline?.Dispose();
        _deadline=new CancellationTokenSource(TimeSpan.FromSeconds(6));
        _request=_send(action,rig.Spec.Node,_deadline.Token);
    }

    private bool Within(WaterRig r)
    {
        if(_rider==null || !_rider.Present || !r.Ready) return false;
        return r.CanBoard(_rider.Position);
    }

    private void Acknowledge(Task<ModRpcResult> task)
    {
        var rig=_ride.Requested!;
        _request=null;
        _ride.Complete();
        var result=task.GetAwaiter().GetResult();
        if (_ride.Action=="park")
        {
            if(!result.Ok) _log("Water parking: "+result.Error);
            return;
        }
        if (!result.Ok && result.Error is { } ticketError &&
            (ticketError.Contains("no_ticket") || ticketError.Contains("water_ticket_activation_failed")))
        {
            if (_moving != null) Stop(true);
            _say(ticketError.Contains("no_ticket")
                ? (rig.Spec.IsBoat ? "请到售票处购买船票。" : "请到售票处购买摩托车票。")
                : "未能激活票据，请到售票处检查有效期。");
            return;
        }
        if (!result.Ok)
        {
            if(_moving!=null) Stop(true);
            var reason = result.Error ?? "";
            _say(reason.Contains("retrieve_rig_first")
                ? (rig.Spec.IsBoat ? "请按 0 插竿，处理完渔获后再驾驶。" : "请先收起钓组，处理完渔获后再驾驶。")
                : reason.Contains("water_vehicle_inactive") ? "驾驶会话已结束，请重新登乘。" : "驾驶位暂时不可用。");
            return;
        }
        using var doc=JsonDocument.Parse(result.ResultJson);
        var a=doc.RootElement;
        if(!a.GetProperty("active").GetBoolean() ||
            a.GetProperty("mapId").GetString()!=_map.Id ||
            a.GetProperty("level").GetString()!=WaterRoutes.Location(_map) ||
            a.GetProperty("vehicle").GetString()!=rig.Spec.Node)
            throw new InvalidDataException("驾驶回执不匹配");
        _valid=Environment.TickCount64+9500;
        _renew=Environment.TickCount64+4000;
        if(_moving!=null) return;
        if(!_ride.Focused || !Within(rig) || !_rider!.Available)
        {
            Send("park",rig);
            return;
        }
        _moving=rig;
        _ride.Deck=null;
        _atEdge=false;
        _boarding.Hide();
        _brakeTime=0;
        _axes=Vector2.zero;
        rig.Start(_rider);
        _sound.Start(rig);
    }

    // Unity can run FixedUpdate before the next keyboard sample on resume.
    // Discard the old turn/throttle immediately, without clearing a real brake.
    internal static void SuspendInput()
    {
        if (_instance is not { } f) return;
        f._ride.SampleFocus(false);
        if (f._moving is not { } rig) return;
        f._axes=Vector2.zero;
        f._brakeTime=0;
        f._brake |= !rig.Trolling;
    }

    internal void Tick(bool ready)
    {
        if (_disposed || _rigs.Count==0) return;
        try
        {
            var now=Environment.TickCount64;
            if(_moving==null && (_rider==null || !_rider.Present) && now>=_nextScan)
            {
                _nextScan=now+600;
                var player=Object.FindObjectOfType<Fisher>();
                if(player) _rider=new WaterRider(player);
            }
            var keyboard=Keyboard.current;
            // NGUI can keep the cursor locked while the HUD chat edits text.
            // Leave typed WASD/E/J/0 and the rescue chord to the input field.
            var available=ready && keyboard!=null && HasDriveFocus();
            // Ignore the keyboard state sync on the first frame back. Holding
            // J in another window must not toggle a live governor on return.
            var focus=_ride.SampleFocus(available);
            var axes=Vector2.zero;
            bool brake=false,interact=false;
            if(focus)
            {
                axes=new Vector2((keyboard!.dKey.isPressed?1:0)-(keyboard.aKey.isPressed?1:0),
                    (keyboard.wKey.isPressed?1:0)-(keyboard.sKey.isPressed?1:0));
                brake=keyboard.spaceKey.isPressed;
                interact=keyboard.eKey.wasPressedThisFrame;
            }
            if (_moving!=null && brake && keyboard!.rKey.isPressed)
            {
                _brakeTime+=Time.unscaledDeltaTime;
                if(_brakeTime>=2.5f) {Rescue(_moving);return;}
            }
            else _brakeTime=0;
            if(focus && _rider is WaterRider rider && rider.Present && TryPut(rider.Avatar))interact=false;
            Drive(ready,focus,interact,axes,brake);
            // Physics has advanced by Update. Move the controller before
            // Fisher.LateUpdate, camera tracking and fishing-line rendering.
            if(_moving is { } rig && _rider?.Present==true)_rider.Follow(rig);
        }
        catch(Exception e) {Fail(e);}
    }

    internal static WaterRig? FindBoat(BoatController helm)
    {
        if(_instance is not { } f || !helm)return null;
        foreach(var rig in f._rigs)
            if(rig.IsHelm(helm))return rig;
        return null;
    }

    private static bool HasDriveFocus() => Application.isFocused &&
        (!Cursor.visible || (int)Cursor.lockState==1) && !global::UICamera.inputHasFocus;

    private int _putFrame=-1;
    internal static bool TryPut(Fisher fisher)
    {
        var keys=Keyboard.current;
        if(_instance is not { } f || !f._ride.Focused || !HasDriveFocus() || keys==null ||
            !(keys.digit0Key.wasPressedThisFrame || keys.numpad0Key.wasPressedThisFrame) ||
            f._rider is not WaterRider rider || !rider.Present || rider.Avatar.Pointer!=fisher.Pointer)
            return false;
        if(f._putFrame==Time.frameCount)return true;
        var boat=f._moving;
        if(boat==null)
        {
            if(f._ride.Requested!=null && f._ride.Action!="park")return false;
            foreach(var rig in f._rigs)
                if(rig.Ready && rig.OnDeck(rider.Position)){boat=rig;break;}
        }
        if(boat==null || !boat.Spec.IsBoat || fisher.nkomakpomgp==null)return false;
        f._putFrame=Time.frameCount;
        try
        {
            if(boat.TryRack(rider,f._say))return true;
            f._putFrame=-1;
            return false;
        }
        catch(Exception e)
        {
            f._log("Water rod rest: "+e);
            f._say("本次插竿失败，请稍后重试。");
            return true;
        }
    }

    private void OnDeck(WaterRig boat, bool interact, long now)
    {
        _ride.Deck=boat;
        var player=_rider!;
        if (player is WaterRider actual && actual.Avatar.nkomakpomgp!=null && !interact && boat.FreeSocket()!=null)
        {
            _boarding.Show(boat.Spec.Name,true,"0 - 自动插竿");
            return;
        }
        var feet=player.Position;
        var camera=Camera.main;
        var view=camera ? camera.transform.forward : boat.Pose.forward;
        // Throttle the HUD survey, but always test the current heading and
        // obstructions again when E is pressed, including after a turn.
        if (interact || _surveyed!=boat || now>=_nextSurvey)
        {
            _surveyed=boat;
            _nextSurvey=now+120;
            _canLand=global::Ofcm.Water.WaterLanding.TryExit(
                boat.Pose.parent,boat.Pose,true,feet,view,out _ashore);
        }
        var helm=boat.DriverPlace.transform.position-feet;
        helm.y=0;
        var heading=new Vector3(view.x,0,view.z).normalized;
        float aim=helm.sqrMagnitude<.09f ? 1f : Vector3.Dot(heading,helm.normalized);
        var action=WaterDisembark.Choose(_canLand,aim,view.y);
        var label=action switch
        {
            WaterDisembark.Action.Ashore => "E - 下船",
            WaterDisembark.Action.Helm => "E - 继续驾驶",
            _ => "面向码头或驾驶位"
        };
        if (!_boarding.Show(boat.Spec.Name,true,label) || !interact) return;
        if (action==WaterDisembark.Action.Ashore)
        {
            _boarding.Hide();
            _surveyed=null;
            player.StepAshore(_ashore,new Vector3(0,Mathf.Atan2(heading.x,heading.z)/Mathf.Deg2Rad,0));
            _ride.Deck=null;
        }
        else if (action==WaterDisembark.Action.Helm)
        {
            if (_ride.Requested!=null) return;
            if (!player.Available) _say(boat.FreeSocket() != null ? "请按 0 插竿或收起钓具，再按 E 驾驶。" : "请先收起钓具，再按 E 驾驶。");
            else { _boarding.Hide(); Send("drive",boat); }
        }
        else _say("请靠近无护栏的码头或连廊，面向落脚处按 E 下船。");
    }

    private void Drive(bool ready,bool focus,bool interact,Vector2 axes,bool brake)
    {
        // Keep deck ownership across focus loss, pending RPCs and exceptions.
        // A player may also walk off the deck without pressing E.
        if (_ride.Deck is { } deck && _rider?.Present==true && deck.Ready && !deck.OnDeck(_rider.Position))
            _ride.Deck=null;
        var now=Environment.TickCount64;
        if(_request?.IsCompleted==true)
        {
            // A renewal keeps the same driver. Do not swallow a dismount
            // pressed during that tick. New or rejected seats still consume E.
            var driver = _moving;
            Acknowledge(_request);
            if ((driver == null && _ride.Action!="park") || driver != _moving) interact=false;
        }
        if(_moving is not { } rig)
        {
            if(!focus || _rider?.Present!=true || (_ride.Requested!=null && _ride.Action!="park"))
            { _boarding.Hide(); return; }
            // A neighbouring boat may be closer to the fisher than the
            // centre of the long hull they are actually standing on.
            var feet=_rider.Position;
            WaterRig? near=null;
            float closest=float.MaxValue;
            foreach(var candidate in _rigs)
            {
                if(!candidate.Ready || !candidate.CanBoard(feet)) continue;
                if(candidate.OnDeck(feet)) { OnDeck(candidate,interact,now); return; }
                float distance=(candidate.Pose.position-feet).sqrMagnitude;
                if(distance<closest) { closest=distance; near=candidate; }
            }
            _surveyed=null;
            if(_ride.Requested!=null) { _boarding.Hide(); return; }
            if(near==null) { _boarding.Hide(); return; }
            if(!_boarding.Show(near.Spec.Name,near.Spec.IsBoat)) return;
            if (interact)
            {
                if(!_rider.Available) _say("先收起手中的钓具，再按 E 驾驶。");
                else { _boarding.Hide(); Send("drive",near); }
            }
            return;
        }
        if (_rider?.Present!=true || !rig.Ready || now>=_valid)
        {
            Stop(true);
            _say("驾驶已中断，已返回码头。");
            return;
        }
        // Keep intent distinct from physics input. Steering and throttle
        // each have their own response and settle in the fixed tick.
        _axes=focus?axes:Vector2.zero;
        _brake=WaterDriveInput.NeedsBrake(ready,focus,rig.Trolling,brake);
        if(focus) _boarding.Drive(rig,_axes.y); else _boarding.Hide();
        if(focus && !interact && rig.Spec.IsBoat && !brake && axes.y>=0 && Keyboard.current!.jKey.wasPressedThisFrame)
            _say(rig.ToggleTrolling() ? "已开启慢速拖钓。再次按 J 关闭。" : "已关闭慢速拖钓。");
        if(interact)
        {
            if(rig.Speed>ExitSpeed) _say("请先按空格减速，停稳后按 E 离开。");
            else Stop(false);
        }
        if(_moving!=null && _request==null && now>=_renew) Send("renew",rig);
    }

    internal static void Step()
    {
        if(_instance is not { } f) return;
        try
        {
            f.RefreshSurface();
            foreach(var r in f._rigs)
            {
                if(r!=f._moving)
                {
                    r.Step(false,Vector2.zero,true);
                    continue;
                }
                if (r.Unsafe(f._chart))
                {
                    f.Rescue(r);
                    break;
                }
                var p=r.Pose.position;
                var v=r.Body.velocity;
                var intent=r.Pose.forward*WaterDriveInput.TravelIntent(r.Trolling,f._axes.y);
                bool risk=WaterTransport.NeedsBrake(f._chart,p.x,p.z,v.x,v.z,intent.x,intent.z);
                if (risk && !f._atEdge)
                {
                    f._atEdge=true;
                    f._outward=(v.sqrMagnitude>1f?v:intent).normalized;
                    f._say("接近水域边界，已减速。请向内行驶。");
                }
                // Do not alternate throttle and brake every time the predicted
                // stopping distance shrinks. Let go or reverse after slowing.
                if (f._atEdge && !risk && r.Speed<.85f && Vector3.Dot(intent,f._outward)<.05f)
                    f._atEdge=false;
                r.Step(true,f._axes,f._brake || f._atEdge);
            }
        }
        catch(Exception e){f.Fail(e);}
    }
    internal static void BeforeRender()
    {
        if(_instance is not { } f || (f._moving??f._ride.Deck) is not { } boat ||
           !boat.Spec.IsBoat || f._rider is not WaterRider rider || !rider.Present ||
           f._lineFrame==Time.frameCount)return;
        f._lineFrame=Time.frameCount;
        try
        {
            boat.AlignLines(rider.Avatar,f._log);
        }
        catch(Exception ex)
        {
            // A rig may be disposed during a tackle change. Rendering must
            // never evict a driver or abandon a valid rental.
            long now=Environment.TickCount64;
            if(now>=f._nextLineError)
            {
                f._nextLineError=now+15000;
                f._log("Water guide refresh: "+ex.Message);
            }
        }
    }

    internal static void Seat()
    {
        if(_instance is not { } f) return;
        try
        {
            f.RefreshSurface();
            if(f._moving is { } rig && f._rider?.Present==true)
            {
                rig.Instruments();
                f._sound.Update(rig);
                f._rider.PoseHands(rig);
            }
            // The 25034 player strips BeforeRenderHelper.RegisterCallback
            // and UnregisterCallback. Use the existing OFCM LateUpdate, also
            // for anglers on a parked deck. Never subscribe during boarding.
            BeforeRender();
        }
        catch(Exception e){f.Fail(e);}
    }

    private void Rescue(WaterRig rig)
    {
        Stop(true);
        rig.Reset();
        _say("载具已回到停放点，角色已返回码头。");
    }

    private void Stop(bool forced)
    {
        if (_moving is not { } rig) return;
        var exit=_landing;
        if(!forced && rig.Spec.IsBoat)
        {
            exit=rig.Deck;
            _surveyed=null;
        }
        else if(!forced && !rig.FindExit(out exit))
        {
            _say("两侧空间不足，请移到空地，或按住空格和 R 回收载具。");
            return;
        }
        _boarding.Hide();
        _sound.Stop();
        _moving=null;
        _axes=Vector2.zero;
        _request=null;
        _deadline?.Cancel();
        _ride.Complete();
        _ride.Deck=!forced && rig.Spec.IsBoat ? rig : null;
        try {rig.Park();}
        finally
        {
            try { _rider?.Leave(exit,forced?Vector3.zero:new Vector3(0,rig.Pose.eulerAngles.y,0)); }
            finally { Send("park",rig); }
        }
    }

    private void Fail(Exception ex)
    {
        _log("Water transport: "+ex);
        Dispose();
        _say("本次行程的载具已停用，步行和垂钓仍可使用。");
    }

    public void Dispose()
    {
        if(_disposed) return;
        _disposed=true;
        if(_instance==this) _instance=null;
        try
        {
            if(_moving!=null) Stop(true);
            else if(_ride.Requested!=null && _ride.Action=="drive")
            {
                var pending=_ride.Requested;
                _deadline?.Cancel();
                _ride.Complete();
                Send("park",pending);
            }
        }
        catch(Exception ex){_log("Water seat: "+ex.Message);}
        try { _ride.RecoverDeck(() => _rider?.StepAshore(_landing,Vector3.zero)); }
        catch(Exception ex){_log("Water deck: "+ex.Message);}
        _boarding.Dispose();
        _sound.Dispose();
        _deadline?.Dispose();
        foreach(var rig in _rigs)
            if(rig.Root) rig.Root.SetActive(false);
        _input?.Dispose();
        foreach(var resource in _owned)
            if(resource) Object.Destroy(resource);
    }
}
