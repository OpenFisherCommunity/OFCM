using UnityEngine;
using Object=UnityEngine.Object;

namespace Rf4.Ofcm.BepInEx;

// One active pair of voices per visit. Parked vehicles are always silent.
// Sound is optional. A stripped or disabled audio backend cannot strand a rider.
internal sealed class WaterMotorAudio : IDisposable
{
    private readonly Action<string> _log;
    private readonly Dictionary<(bool Boat,bool Wash),AudioClip> _cache=new();
    private AudioSource? _engine,_wash;
    private GameObject? _node;
    private bool _failed;
    internal WaterMotorAudio(Action<string> log) => _log=log;

    private AudioClip Clip(bool boat,bool wash)
    {
        if(_cache.TryGetValue((boat,wash),out var clip))return clip;
        var pcm=WaterMotorSound.Loop(boat,wash);
        clip=AudioClip.Create(boat?(wash?"Wake":"Twin outboards"):(wash?"Tyres":"Motorcycle"),
            pcm.Length,1,WaterMotorSound.Rate,false);
        if(!clip || !clip.SetData(pcm,0))
        {
            if(clip)Object.Destroy(clip);
            throw new InvalidOperationException("载具声音初始化失败");
        }
        _cache.Add((boat,wash),clip);
        return clip;
    }

    internal void Start(WaterRig rig)
    {
        if(_failed)return;
        try
        {
            Stop();
            bool boat=rig.Spec.IsBoat;
            _node=new GameObject("OFCM driving audio");
            _node.transform.SetParent(rig.Pose,false);
            _node.transform.localPosition=boat?new Vector3(0,.15f,-1.74f):new Vector3(0,-.16f,-.2f);
            AudioSource Voice(bool wash)
            {
                var source=_node.AddComponent<AudioSource>();
                source.playOnAwake=false;
                source.clip=Clip(boat,wash);
                source.loop=true;source.volume=0;
                source.pitch=boat?.77f:.82f;
                source.spatialBlend=boat?.26f:.13f;
                source.dopplerLevel=0;
                source.Play();
                return source;
            }
            _engine=Voice(false);_wash=Voice(true);
        }
        catch(Exception ex){Disable(ex);}
    }

    internal void Update(WaterRig rig)
    {
        if(_failed||!_engine||!_wash)return;
        try
        {
            var mix=rig.Sound;
            float a=1-MathF.Exp(-Math.Min(.16f,Time.unscaledDeltaTime)*9);
            float Fade(float current,float goal)=>current+a*(goal-current);
            _engine!.pitch=Fade(_engine.pitch,mix.Pitch);
            _engine.volume=Fade(_engine.volume,mix.Engine);
            _wash!.pitch=Fade(_wash.pitch,mix.WashPitch);
            _wash.volume=Fade(_wash.volume,mix.Wash);
        }
        catch(Exception ex){Disable(ex);}
    }

    private void Disable(Exception ex)
    {
        _failed=true;
        _log("Water vehicle audio unavailable: "+ex.GetBaseException().Message);
        Stop();
    }
    internal void Stop()
    {
        try
        {
            if(_engine)_engine!.Stop();
            if(_wash)_wash!.Stop();
            if(_node)Object.Destroy(_node!);
        }
        catch(Exception ex){_log("Water audio cleanup: "+ex.GetBaseException().Message);}
        _engine=_wash=null;_node=null;
    }
    public void Dispose()
    {
        Stop();
        foreach(var clip in _cache.Values)if(clip)Object.Destroy(clip);
        _cache.Clear();
    }
}
