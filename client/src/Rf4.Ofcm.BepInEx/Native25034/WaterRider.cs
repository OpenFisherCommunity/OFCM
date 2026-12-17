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
    void Leave(Vector3 position, Vector3 facing);
}

internal sealed class WaterRider : IWaterRider
{
    private readonly Fisher _fisher;
    private phmgbolhlai? _seat;
    private float _yaw;
    public WaterRider(Fisher fisher) => _fisher=fisher;
    public bool Present => _fisher && _fisher.gameObject.activeInHierarchy;
    public bool Available => Present && _fisher.eaacbfpjnjb==null && _fisher.nkomakpomgp==null;
    public Vector3 Position => _fisher.hakkalidinh;
    public void Board(WaterRig rig)
    {
        _seat=rig.Station;
        _yaw=rig.Pose.eulerAngles.y;
        _fisher.eaacbfpjnjb=_seat;
        _fisher.bbbipabfdcl(new Vector3(0,_yaw,0),true);
        Follow(rig);
    }
    public void Follow(WaterRig rig)
    {
        if (_fisher.eaacbfpjnjb?.Pointer!=_seat?.Pointer)
            throw new InvalidOperationException("已离开驾驶位");
        _fisher.hakkalidinh=rig.Seat;
        var yaw=rig.Pose.eulerAngles.y;
        var delta=Mathf.DeltaAngle(_yaw,yaw);
        if (Mathf.Abs(delta)>.01f)
        {
            var body=_fisher.transform.parent;
            if(body) body.rotation=Quaternion.Euler(0,delta,0)*body.rotation;
            _yaw=yaw;
        }
    }
    public void Leave(Vector3 position,Vector3 facing)
    {
        if (!_fisher || _seat==null) return;
        try
        {
            if (_fisher.eaacbfpjnjb?.Pointer==_seat.Pointer)
                _fisher.eaacbfpjnjb=null;
        }
        finally
        {
            _seat=null;
            _fisher.oaihfdcbafc(position,facing);
            Physics.SyncTransforms();
        }
    }
}
