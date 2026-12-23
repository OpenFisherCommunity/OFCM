using RF4.Client.FishingScene;
using Rf4.Ofcm.Api;
using UnityEngine;
using V = System.Numerics.Vector3;

namespace Rf4.Ofcm.VisibleAnglers;

// RF4 4.0.25034 adapter. Only read the local player. Rod stands and other
// props in the scene must never be mistaken for the item in the player's hand.
internal sealed class LocalAngler
{
    private Fisher? _fisher;
    private Transform?[]? _bones;
    private readonly TackleReader _equipment = new();
    private readonly RideReader _ride = new();
    private readonly Headlamp _lamp = new();
    private Beam? _beam;
    public string GearDescription => $"载具 {_ride.Status} · 头灯 {(_beam.HasValue ? "开" : "关")} · {_equipment.Description} · {_equipment.Appearance}";
    private long _nextBind, _nextName;
    private FishingSet? _set;
    private ReelAnimationController? _reel;
    private long _nextRig, _nextClips, _nextReel, _rollUntil, _digUntil, _castUntil;
    private float _handle;
    private RigStateSnapshot? _rig;
    public int BoneCount { get; private set; }
    private string _name = "钓友";

    public bool Read(IModContext context, string scene, long now, out Pose pose)
    {
        pose = default;
        if (!_fisher)
        {
            _fisher = UnityEngine.Object.FindObjectOfType<Fisher>();
            _bones = null;
        }
        if (!_fisher || !_fisher!.isActiveAndEnabled) return false;
        var camera = Camera.main;
        var pos = _fisher.hakkalidinh;
        var view = camera ? camera.transform.eulerAngles : _fisher.transform.eulerAngles;
        if (_bones == null || (!_bones[0] && now >= _nextBind))
        {
            _nextBind = now + 1000;
            var model = _fisher.hkpjkkacgol?.ongdjjhbila;
            _bones = Skeleton.Bind(model ? model!.transform : _fisher.transform);
            if (!_bones[0] && _fisher.cicmhgacljm) _bones = Skeleton.Bind(_fisher.cicmhgacljm);
            if (!_bones[0])
            {
                // Some camera modes keep the skinned character outside the Fisher hierarchy.
                // Only a live RF4 skin near this fisher can supply the root. Our views have no FisherMesh.
                foreach (var part in UnityEngine.Object.FindObjectsOfType<FisherMesh>())
                {
                    var hips = part.GetComponent<SkinnedMeshRenderer>()?.rootBone;
                    if (!hips || hips!.name != Skeleton.Names[0] || Vector3.Distance(hips.position, pos) > 2.5f) continue;
                    _bones = Skeleton.Bind(hips);
                    break;
                }
            }
        }
        var held = _fisher.fjdadpbmhja;
        var tool = held?.TryCast<HandTool>();
        var set = held?.TryCast<FishingSet>() ?? (held == null ? _fisher.nkomakpomgp?.TryCast<FishingSet>() : null);
        if (set != _set)
        {
            _set = set;
            _reel = null;
            _rig = null;
            _nextReel = _nextRig = _rollUntil = _castUntil = 0;
        }
        if (now >= _nextRig)
        {
            _nextRig = now + 200;
            if (!set || !context.Game.TryGetRigState(out _rig)) _rig = null;
        }
        if (now >= _nextName)
        {
            _nextName = now + 2000;
            // The 0.8 profile reader rejects the game's projected Guid before it reads the name.
            var nick = context.Game.TryGetPlayerProfile(out var profile) ? profile?.Nickname : null;
            if (string.IsNullOrWhiteSpace(nick)) nick = nnfmkefpbdi.dkbkbgdpfkk?.bfgognhplgk;
            if (nick is { Length: > 0 })
            {
                var name = new string(nick.Where(c => !char.IsControl(c) && c is not ('<' or '>' or '[' or ']'))
                    .Take(24).ToArray()).Trim();
                if (name.Length != 0) _name = name;
            }
        }
        Tackle? tackle = null;
        try
        {
            _equipment.Refresh(_fisher, set, tool, held?.TryCast<Component>(), now);
            tackle = _equipment.Capture(pos);
        }
        catch (Exception error) { _equipment.Report(context, error, now); }
        if (set && now >= _nextReel)
        {
            _nextReel = now + 1000;
            var controller = set!.GetComponentInChildren<ReelAnimationController>();
            if (controller && controller != _reel) _handle = controller._lastRollHandleAnimationTime;
            _reel = controller;
        }
        if (_reel)
        {
            var angle = _reel!._lastRollHandleAnimationTime;
            if (MathF.Abs(angle - _handle) > .0001f) _rollUntil = now + 220;
            _handle = angle;
        }
        if (!tool) _digUntil = 0;
        if ((tool || set) && now >= _nextClips)
        {
            _nextClips = now + 100;
            var animator = _fisher.hkpjkkacgol?.ongdjjhbila;
            if (animator && animator!.isInitialized)
            {
                for (int i = 0; i < Math.Min(6, animator.layerCount); i++)
                {
                    if (i > 0 && animator.GetLayerWeight(i) < .05f) continue;
                    foreach (var info in animator.GetCurrentAnimatorClipInfo(i))
                    {
                        if (info.weight < .15f || !info.clip) continue;
                        var clip = info.clip.name.ToLowerInvariant();
                        if (tool && Pose.DigClip(clip)) _digUntil = now + 200;
                        if (set && Pose.CastClip(clip)) _castUntil = now + 200;
                    }
                }
            }
        }
        var action = Pose.Classify(tool, now < _digUntil, set, now < _castUntil, now < _rollUntil,
            _rig?.Phase is { } phase && phase != FishingPhase.Unknown ? phase :
                set ? (FishingPhase)(int)set!.opmmalbglpl : FishingPhase.Unknown);
        var load = _rig?.LoadRatio ?? (set ? set!.mfejlichkdj : 0);
        _bones[Skeleton.Gear] = _equipment.Grip;
        _bones[Skeleton.Reel] = _equipment.ReelRoot;
        try { _beam = _lamp.Capture(_fisher, pos, now); }
        catch (Exception error) { _beam = null; _equipment.Report(context, error, now); }
        var joints = Skeleton.Capture(_bones, pos);
        BoneCount = joints.Count(j => j.Index < Skeleton.Gear);
        pose = new Pose(scene, _name, new V(pos.x, pos.y, pos.z), view.y, MathF.IEEERemainder(view.x, 360),
            action, float.IsFinite(load) ? Math.Clamp(load, 0, 1) : 0, joints, _equipment.Held, _equipment.ReelKey,
            tackle, _beam, _ride.Read(_fisher, pos));
        return pose.Valid;
    }
}
