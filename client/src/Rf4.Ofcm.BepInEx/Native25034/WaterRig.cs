using RF4.Client.FishingScene;
using Rf4.Ofcm.Core;
using UnityEngine;
using WheelsSystem;

namespace Rf4.Ofcm.BepInEx;

// A water pack supplies the visible meshes, wheel centres and seat marker.
// All component references, hinges and tuning stay in this version adapter.
internal sealed class WaterRig
{
    internal WaterVehicle Spec { get; }
    internal GameObject Root { get; }
    internal Transform Pose => Root.transform;
    internal readonly Rigidbody Body;
    internal readonly phmgbolhlai Station;
    internal readonly Vector3 Home;
    private readonly QuadBike? _quad;
    private readonly BoatController? _helm;
    private readonly Transform? _motor, _port, _starboard, _deck;
    private readonly Transform? _needle;
    private readonly Transform? _lamps;
    private readonly Quaternion _initial;
    internal readonly BoatPlaceController DriverPlace;
    private readonly Transform? _frontTyre, _rearTyre, _sideStand, _wheel, _fork;
    private readonly Vector3 _frontOffset,_forkAxis;
    private readonly float _frontRadius,_rearRadius;
    private readonly Quaternion _forkRest,_frontRest,_rearRest;
    private float _rearSpin;
    internal WaterMotorSound.Mix Sound {get; private set;}
    private WaterDriveInput _controls;
    private float _spin;
    private bool _parked;
    private int _started;
    internal bool Trolling { get; private set; }
    internal bool ToggleTrolling() =>
        Trolling=WaterDriveInput.ToggleTrolling(Trolling,Spec.IsBoat,_parked);

    internal WaterRig(GameObject obj, WaterVehicle spec, List<UnityEngine.Object> owned)
    {
        Root=obj;
        Spec=spec;
        Home=Pose.position;
        _initial=Pose.rotation;
        if (Root.activeSelf || Pose.lossyScale!=Vector3.one ||
            !Pose.Find("Seat") || Root.GetComponentInChildren<Rigidbody>(true) ||
            Root.GetComponentInChildren<Collider>(true) ||
            Math.Abs(Home.x-spec.X)>.03 || Math.Abs(Home.z-spec.Z)>.03 ||
            Mathf.Abs(Mathf.DeltaAngle(Pose.eulerAngles.y,(float)spec.Yaw))>.1f)
            throw new InvalidDataException("载具节点与声明不匹配："+spec.Node);
        _frontTyre=Pose.Find("FrontTyre");
        _rearTyre=Pose.Find("RearTyre");
        _fork=Pose.Find("Bars");
        if (_frontTyre && _rearTyre && _fork)
        {
            _frontOffset=_frontTyre!.localPosition-_fork!.localPosition;
            var axisPoint=Pose.Find("SteeringAxis");
            var axis=axisPoint?_fork.localPosition-axisPoint.localPosition:Vector3.up;
            _forkAxis=axis.sqrMagnitude>.0001f?axis.normalized:Vector3.up;
            _forkRest=_fork.localRotation;
            _frontRest=_frontTyre.localRotation;
            _rearRest=_rearTyre!.localRotation;
            _frontRadius=NativeQuad.Radius(Pose,true);
            _rearRadius=NativeQuad.Radius(Pose,false);
        }
        _sideStand=Pose.Find("SideStand");
        _wheel=Pose.Find("HelmWheel");
        _needle=Pose.Find((spec.IsBoat?"":"Bars/")+"OFCM_Kph60/Needle");
        _lamps=Pose.Find(global::Ofcm.Water.WaterFixtures.Vehicle);
        if (_lamps) IslandWorld.ConfigureLamps(_lamps!, true);
        if (spec.IsBoat)
        {
            _helm=NativeSkiff.Attach(obj,owned);
            _motor=Pose.Find("Motor");
            _port=Pose.Find("MotorPort");
            _starboard=Pose.Find("MotorStarboard");
            _deck=Pose.Find("BowDeck");
            Station=_helm.Cast<phmgbolhlai>();
        }
        else
        {
            for(int i=0;i<4;i++)
                if(!Pose.Find("Wheel"+i)) throw new InvalidDataException("缺少车轮："+spec.Node);
            if(!Pose.Find("Bars")) throw new InvalidDataException("缺少车把："+spec.Node);
            _quad=NativeQuad.Attach(obj,owned);
            Station=obj.GetComponent<QuadController>().Cast<phmgbolhlai>();
        }
        DriverPlace=Pose.Find(spec.IsBoat?"fisher_place":"place").GetComponent<BoatPlaceController>();
        Body=obj.GetComponent<Rigidbody>();
        Root.SetActive(true);
    }

    internal Vector3 Deck => _deck ? _deck!.position : Pose.TransformPoint(new Vector3(0,.52f,1.02f));

    internal bool CanBoard(Vector3 position) =>
        global::Ofcm.Water.WaterLanding.InReach(Pose,Spec.IsBoat,position);

    internal bool OnDeck(Vector3 position)
    {
        if (!_parked || !Spec.IsBoat) return false;
        var local=Pose.InverseTransformPoint(position);
        return WaterDisembark.OnDeck(_deck,local.x,local.y,local.z);
    }

    internal bool IsHelm(BoatController helm) => _deck && _helm && _helm!.Pointer==helm.Pointer;

    internal RodRestController? FreeSocket()
    {
        var slots=_helm?.hcjcjihfpmc;
        if(slots==null || slots.Length!=2)return null;
        var a=slots[0];
        var b=slots[1];
        return WaterDriveInput.Socket(a && a.gkdfppajgip==null,b && b.gkdfppajgip==null) switch
        {
            0 => a, 1 => b, _ => null
        };
    }

    internal bool TryRack(WaterRider rider,Action<string> say)
    {
        if (!_helm || !_deck || !Ready) return false;
        var fisher=rider.Avatar;
        if (!fisher || fisher.nkomakpomgp==null) return false;
        if (_parked ? fisher.eaacbfpjnjb!=null || !OnDeck(rider.Position)
                    : fisher.eaacbfpjnjb?.Pointer!=Station.Pointer) return false;
        var target=FreeSocket();
        if (!target)
        {
            say("两侧套筒已满，请先取回一根钓竿。");
            return true;
        }
        // While driving the fisher already owns this station. On deck, attach
        // just for the stock synchronous put action, without taking the helm
        // or changing the array of occupied slots that native pickup needs.
        bool temporary=_parked;
        try
        {
            if(temporary) fisher.eaacbfpjnjb=Station;
            // Match the single-argument transition used by Fisher.cmihecdgfob.
            // It creates the next state. Passing a null factory to the other
            // overload tears down the held rod's input handlers and then throws,
            // leaving the old state installed when the rod is picked up again.
            if(fisher.bkogjoccamj(false) && target!.gkdfppajgip!=null &&
               fisher.nkomakpomgp==null)
                fisher.dbbehfcnblj((gaimmofgcop)0);
        }
        finally
        {
            if(temporary && fisher.eaacbfpjnjb?.Pointer==Station.Pointer)
                fisher.eaacbfpjnjb=null;
        }
        say(target!.gkdfppajgip!=null
            ? (temporary ? "已插竿。回到驾驶位后按 J 慢速拖钓。" : "已插竿。按 J 开关慢速拖钓。")
            : "当前钓组无法插竿，请先完成抛投。");
        return true;
    }

    internal void AlignLines(Fisher fisher,Action<string> log)
    {
        if(!_deck || !_helm)return;
        float shift=Align(fisher.nkomakpomgp);
        var slots=_helm!.hcjcjihfpmc;
        if(slots!=null && slots.Length==2)
            foreach(var slot in slots)
                if(slot)shift=Mathf.Max(shift,Align(slot.gkdfppajgip));
        if(shift>.0016f && !_lineReported)
        {
            _lineReported=true;
            log($"Water line: {Spec.Node} corrected guide drift {Mathf.Sqrt(shift):F3} m, parked={_parked}.");
        }
    }

    private bool _lineReported;
    private static float Align(oljcomcodha? gear)
    {
        // 25034 RodReelRigFishingSet.hhjcnhigngh first copies the guide
        // cache backwards, then appends the optional clip and free strand.
        // The physics cache predates the latest camera/hand and hull motion.
        // Re-anchor only displaced guide vertices, never the solver, lure,
        // line length, free strand, or another player's representation.
        var set=gear?.TryCast<RodReelRigFishingSet>();
        if(!set || !set!.gameObject.activeInHierarchy)return 0;
        var line=set.cdclcibllhf;
        if(!line || !line.useWorldSpace || !line.enabled)return 0;
        var rod=set.GetComponentInChildren<Rod>(false);
        if(!rod)return 0;
        var guides=rod.ammlbapcccj;
        var cached=rod.cafdpipcaho;
        if(guides==null || cached==null || cached.Length>line.positionCount)return 0;
        int count=guides.Length,points=cached.Length;
        int a=rod.jgokodknpnk,b=rod.jpoaegcooca;
        float largest=0;
        for(int i=0;i<count;i++)
        {
            int vertex=WaterDriveInput.GuidePoint(i,count,points,a,b);
            if(vertex<0)return 0;
            var ring=guides[i];
            if(!ring)continue;
            var p=ring.position;
            float error=(line.GetPosition(vertex)-p).sqrMagnitude;
            // Leave the native line's within-ring offsets and tension alone.
            if(!float.IsFinite(error) || error<.000144f)continue;
            line.SetPosition(vertex,p);
            largest=Mathf.Max(error,largest);
        }
        return largest;
    }

    internal bool Ready => Root && _started>=3;
    internal float Speed => !Body || Body.isKinematic ? 0 : Body.velocity.magnitude;
    // Optional passive artwork. The dial displays ground speed; hull heave
    // and suspension travel must not move it while stopped.
    internal void Instruments()
    {
        if (!_needle) return;
        var v=_parked || !Body ? Vector3.zero : Body.velocity;
        var kmh=Mathf.Min(60f,Mathf.Sqrt(v.x*v.x+v.z*v.z)*3.6f);
        _needle!.localRotation=Quaternion.AngleAxis(120f-4f*kmh,Vector3.forward);
    }

    internal bool Unsafe(WaterChart chart)
    {
        var p=Pose.position;
        return !chart.Contains(p.x,p.z) || p.y < -1.25f || Pose.up.y < .46f ||
               (!Spec.IsBoat && p.y < .19f);
    }

    internal void Park()
    {
        if (!Body || _parked) return;
        if (_helm)
            _helm!.boatEngine.emegkdcimkp=(TransportEngine.midhjeackfh)2;
        else Throttle(Vector2.zero,true);
        Trolling=false;
        _controls=default;
        Sound=default;
        TurnFork(0);
        if (_sideStand) _sideStand!.localRotation=Quaternion.identity;
        Body.isKinematic=true;
        _parked=true;
        if (_lamps) IslandWorld.SwitchOff(_lamps!);
        Instruments();
    }

    internal void Start(IWaterRider rider)
    {
        if (!Ready) throw new InvalidOperationException("载具仍在准备中");
        if (_sideStand) _sideStand!.localRotation=Quaternion.Euler(78,0,0);
        Body.isKinematic=false;
        _parked=false;
        if (_helm)
        {
            Body.centerOfMass=new Vector3(0,-.158f,0);
            _helm!.boatEngine.emegkdcimkp=(TransportEngine.midhjeackfh)3;
        }
        Body.WakeUp();
        rider.Board(this);
        // Seat ownership can engage the native mooring joint. Raise only
        // this vessel's anchor, once, after the server granted the seat.
        if (_helm && _helm!.pcmllgmhhij)
        {
            _helm.mlhdnjbkmme(true);
            if (_helm.pcmllgmhhij) throw new InvalidOperationException("船锚未能收起");
        }
        if (_lamps)
        {
            foreach (var lamp in _lamps!.GetComponentsInChildren<RF4.Client.Weather.WeatherLamplight>(true))
                lamp.manualMode=false;
            _lamps.gameObject.SetActive(true);
        }
    }

    private void Throttle(Vector2 axes, bool brake)
    {
        var input=_quad!.vehicleController.vehicleInput;
        input.gas=brake?0:axes.y;
        input.steering=axes.x;
        input.frontBrake=input.backBrake=brake?1:0;
    }

    internal void Step(bool driven, Vector2 input, bool brake)
    {
        if (!_parked && !driven)
        {
            // Start is deferred by Unity (native seat/wheel binding).
            if (_started<3)
            {
                if (Time.frameCount==_activationFrame) return;
                ++_started;
                if (_started<3) return;
            }
            Park();
        }
        if (!driven || _parked) return;
        float along=Vector3.Dot(Body.velocity,Pose.forward);
        float dt=Time.fixedDeltaTime;
        if (Trolling && (brake || input.y<0)) Trolling=false;
        float demand=Trolling ? WaterDriveInput.TrollingDemand(along,input.y) : input.y;
        _controls.Advance(Spec.IsBoat,along,input.x,demand,brake,dt);
        var axes=new Vector2(_controls.Steering,_controls.Throttle);
        Sound=WaterMotorSound.Levels(Spec.IsBoat,along,axes.y,_controls.Braking);
        if (_helm)
        {
            if (_port && _starboard)
            {
                var yaw=Quaternion.Euler(0,24*axes.x,0);
                _port!.localRotation=yaw;
                _starboard!.localRotation=yaw;
            }
            else if (_motor) _motor!.localRotation=Quaternion.Euler(0,28*axes.x,0);
            if (_wheel) _wheel!.localRotation=Quaternion.Euler(0,0,-110*axes.x);
            WaterHelm.Step(_helm!,axes);
            NativeSkiff.Stabilize(Body,_controls.Braking,axes.x);
        }
        else
        {
            Throttle(axes,_controls.Braking);
            if (_frontTyre && _rearTyre && _fork)
            {
                _spin=WaterMotorSound.Rotation(_spin,along*dt,_frontRadius);
                _rearSpin=WaterMotorSound.Rotation(_rearSpin,along*dt,_rearRadius);
                TurnFork(axes.x);
                NativeQuad.Balance(Body,axes.x,along);
            }
        }
    }
    private void TurnFork(float steering)
    {
        if (!_frontTyre || !_rearTyre || !_fork) return;
        // A single rigid rotation about the raked steering head moves the
        // forks, grips and hub together. Tyre spin is local to that axle.
        var turn=Quaternion.AngleAxis(steering*26,_forkAxis);
        _fork!.localRotation=turn*_forkRest;
        _frontTyre!.localPosition=_fork.localPosition+turn*_frontOffset;
        _frontTyre.localRotation=turn*_frontRest*Quaternion.Euler(_spin,0,0);
        _rearTyre!.localRotation=_rearRest*Quaternion.Euler(_rearSpin,0,0);
    }

    private readonly int _activationFrame=Time.frameCount;

    internal void Reset()
    {
        if (!Root) return;
        Park();
        Root.SetActive(false);
        Pose.SetPositionAndRotation(Home,_initial);
        Root.SetActive(true);
        Physics.SyncTransforms();
    }

    internal bool FindExit(out Vector3 exit) =>
        global::Ofcm.Water.WaterLanding.TryExit(Pose.parent, Pose, Spec.IsBoat, out exit);
}
