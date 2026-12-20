using RF4.Client.FishingScene;
using UnityEngine;

namespace Rf4.Ofcm.BepInEx;

// Native seat ownership updates the fisher camera and walking capsule.
// Keep a narrow boundary so the driving loop can also run without a login.
internal interface IWaterRider
{
    bool Present { get; }
    bool Available { get; }
    Vector3 Position { get; }
    void Board(WaterRig rig);
    void Follow(WaterRig rig);
    void PoseHands(WaterRig rig);
    void Leave(Vector3 position, Vector3 facing);
    void StepAshore(Vector3 position, Vector3 facing);
}

internal sealed class WaterRider : IWaterRider
{
    private readonly Fisher _fisher;
    private phmgbolhlai? _seat;
    private float _yaw;
    internal void BeforeHelmRender(WaterRig rig) { }
    public WaterRider(Fisher fisher) => _fisher=fisher;
    public bool Present => _fisher && _fisher.gameObject.activeInHierarchy;
    public bool Available => Present && _fisher.eaacbfpjnjb==null && _fisher.nkomakpomgp==null;
    public Vector3 Position => _fisher.hakkalidinh;
    public void Board(WaterRig rig)
    {
        _seat=rig.Station;
        _yaw=rig.Pose.eulerAngles.y;
        _fisher.eaacbfpjnjb=_seat;
        // Build 25034 stores the driver's pose separately from transport
        // ownership. Set it after the ownership transition resets the pose.
        _fisher.jlapbmhjhoh(rig.DriverPlace.boatPose);
        _fisher.bbbipabfdcl(new Vector3(0,_yaw,0),true);
        Follow(rig);
    }
    public void Follow(WaterRig rig)
    {
        if (_fisher.eaacbfpjnjb?.Pointer!=_seat?.Pointer)
            throw new InvalidOperationException("已离开驾驶位");
        _fisher.hakkalidinh=rig.DriverPlace.transform.position;
        var yaw=rig.Pose.eulerAngles.y;
        var delta=Mathf.DeltaAngle(_yaw,yaw);
        if (Mathf.Abs(delta)>.01f)
        {
            var body=_fisher.transform.parent;
            if(body) body.rotation=Quaternion.Euler(0,delta,0)*body.rotation;
            _yaw=yaw;
        }
    }
    public void PoseHands(WaterRig rig)
    {
        if (_seat == null || !Present || _fisher.eaacbfpjnjb?.Pointer != _seat.Pointer) return;
        // Use the same hand solvers and target overload as the native ATV
        // seat LateUpdate. The pack's disabled place must not write steering.
        if (!rig.Spec.IsBoat && rig.DriverPlace.leftPalm && rig.DriverPlace.rightPalm)
        {
            var ik=_fisher.gjchlhklald;
            if (ik && ik.leftHandIK && ik.rightHandIK)
            {
                ik.leftHandIK.pknppenmpkl(rig.DriverPlace.leftPalm.transform,1f);
                ik.rightHandIK.pknppenmpkl(rig.DriverPlace.rightPalm.transform,1f);
            }
        }
    }
    internal Fisher Avatar => _fisher;
    public void StepAshore(Vector3 position,Vector3 facing)
    {
        // The seat was already released when we parked. Never release
        // someone else's native seat or start another rental here.
        if (!Present || _seat!=null || _fisher.eaacbfpjnjb!=null) return;
        _fisher.oaihfdcbafc(position,facing);
        Physics.SyncTransforms();
    }
    public void Leave(Vector3 position,Vector3 facing)
    {
        if (!_fisher || _seat==null) return;
        try
        {
            if (_fisher.eaacbfpjnjb?.Pointer==_seat.Pointer)
            {
                try { _fisher.jlapbmhjhoh((jmabnfadkdi)0); }
                finally { _fisher.eaacbfpjnjb=null; }
            }
        }
        finally
        {
            _seat=null;
            _fisher.oaihfdcbafc(position,facing);
            Physics.SyncTransforms();
        }
    }
}
