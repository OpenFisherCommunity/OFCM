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
    private readonly Transform? _motor;
    private readonly Transform? _needle;
    private readonly Transform? _lamps;
    private readonly Quaternion _initial;
    private readonly Vector3 _seat;
    private bool _parked;
    private int _started;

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
        _seat=Pose.Find("Seat").localPosition;
        _needle=Pose.Find((spec.IsBoat?"":"Bars/")+"OFCM_Kph60/Needle");
        _lamps=Pose.Find(global::Ofcm.Water.WaterFixtures.Vehicle);
        if (_lamps) IslandWorld.ConfigureLamps(_lamps!, true);
        if (spec.IsBoat)
        {
            _helm=NativeSkiff.Attach(obj);
            _motor=Pose.Find("Motor");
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
        Body=obj.GetComponent<Rigidbody>();
        Root.SetActive(true);
    }

    internal Vector3 Seat => Pose.TransformPoint(_seat);
    internal Vector3 Deck => Pose.TransformPoint(new Vector3(0,.52f,1.02f));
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
        Body.isKinematic=true;
        _parked=true;
        if (_lamps) IslandWorld.SwitchOff(_lamps!);
        Instruments();
    }

    internal void Start(IWaterRider rider)
    {
        if (!Ready) throw new InvalidOperationException("载具仍在准备中");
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
        if (_helm)
        {
            if (brake)
            {
                float along=Vector3.Dot(Body.velocity,Pose.forward);
                input=new Vector2(0,Mathf.Abs(along)<.6f?0:-Mathf.Sign(along));
            }
            if(_motor) _motor!.localRotation=Quaternion.Euler(0,28*input.x,0);
            WaterHelm.Step(_helm!,input);
            NativeSkiff.Stabilize(Body);
        }
        else Throttle(input,brake);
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
