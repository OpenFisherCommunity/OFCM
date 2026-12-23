using UnityEngine;
using Object = UnityEngine.Object;
using V = UnityEngine.Vector3;

namespace Rf4.Ofcm.VisibleAnglers;

internal sealed class AnglerView : IDisposable
{
    private readonly GameObject _root = new("OFCM · 钓友");
    private readonly Motion _motion = new();
    private readonly Transform?[] _bones;
    private readonly Wardrobe _art;
    private readonly Transform _body;
    private readonly TextMesh? _label;
    private Transform? _rod, _reel;
    private string? _lastName, _lastAction;
    private bool _ready;
    public bool HasBody => _ready;
    private const int RightHand = 31;

    public AnglerView(Wardrobe art)
    {
        _art = art;
        try
        {
            _body = Wardrobe.Visual(art.Body, _root.transform, true);
            _bones = Skeleton.Bind(_body);
            if (art.Font)
            {
                _label = new GameObject("昵称").AddComponent<TextMesh>();
                _label.transform.SetParent(_root.transform, false);
                _label.font = art.Font;
                _label.GetComponent<MeshRenderer>().sharedMaterial = art.Font!.material;
                _label.fontSize = 42;
                _label.characterSize = .028f;
                _label.anchor = TextAnchor.MiddleCenter;
                _label.richText = false;
                _label.color = new Color(1, .95f, .81f, 1);
            }
        }
        catch { Dispose(); throw; }
    }

    private readonly GearSlot _heldSlot = new(), _reelSlot = new();
    private readonly TackleView _rig = new();
    private readonly RideView _ride = new();
    private readonly HeadlampView _lamp = new();
    public string GearDescription => $"载具 {_ride.Status} · 头灯 {(_lamp.Lit ? "开" : "关")} · 手持 {_heldSlot.Root?.name ?? "-"} · 轮 {_reelSlot.Root?.name ?? "-"} · 配件 {_rig.Parts} · 线 {_rig.Lines} · 绑点 {_rig.Pins} · 彩线 {(_rig.Multicolor ? "是" : "否")} · {_rig.Models}";

    private void SelectGear(Pose p, bool rod, bool tool)
    {
        var held = _heldSlot.Set(_art, _root.transform, tool ? GearKind.Tool : GearKind.Rod,
            rod || tool ? p.Held : default);
        _rod = rod ? held : null;
        _reel = _reelSlot.Set(_art, _root.transform, GearKind.Reel, rod && _rod ? p.Reel : default);
        _bones[Skeleton.Gear] = held;
        _bones[Skeleton.Reel] = _reel;
    }

    public void Draw(Pose p, Pose local, float dt)
    {
        _motion.Step(p, dt);
        var at = _motion.Position;
        _root.transform.position = new V(at.X, at.Y, at.Z);
        bool helm = p.Vehicle?.Mode == Riding.Helm;
        bool tool = !helm && p.Action is Activity.Shovel or Activity.Dig;
        bool rod = !helm && p.Action is >= Activity.Rod and <= Activity.Pull;
        var blend = _ready ? 1 - MathF.Exp(-Math.Clamp(dt, .001f, .15f) * 24) : 1;
        var live = p.Bones is { Length: > 0 } && p.Bones[0].Index == 0;
        if (_body.gameObject.activeSelf != live) _body.gameObject.SetActive(live);
        var priorHeld = _heldSlot.Root;
        var priorReel = _reelSlot.Root;
        SelectGear(p, live && rod, live && tool);
        _lamp.Draw(_root.transform, p.Torch, blend);
        var hasGrip = false;
        var hasReel = false;
        if (live)
        {
            foreach (var joint in p.Bones!)
            {
                var bone = _bones[joint.Index];
                if (!bone) continue;
                var q = joint.Rotation;
                var target = new Quaternion(q.X, q.Y, q.Z, q.W);
                // Rebuild the seated pose from a clean sample. Interpolating last
                // frame's IK result back toward standing would make the driver drift.
                var weight = helm || joint.Index == Skeleton.Gear && priorHeld != bone ||
                    joint.Index == Skeleton.Reel && priorReel != bone ? 1f : blend;
                bone!.rotation = Quaternion.Slerp(bone.rotation, target, weight);
                if (joint.Index != 0 && joint.Index < Skeleton.Gear) continue;
                var offset = joint.Offset;
                var position = _root.transform.position + new V(offset.X, offset.Y, offset.Z);
                bone.position = V.Lerp(bone.position, position, weight);
                hasGrip |= joint.Index == Skeleton.Gear;
                hasReel |= joint.Index == Skeleton.Reel;
            }
            var grip = _bones[Skeleton.Gear];
            if (grip && !hasGrip && _bones[RightHand])
            {
                var lift = p.Action switch
                {
                    Activity.Dig => 62f, Activity.Shovel => 36f, Activity.Fight => -52f,
                    Activity.Pull => -32f, _ => -16f
                };
                var aim = Quaternion.Euler(lift + p.Pitch * .3f, _motion.Yaw, 0);
                grip!.SetPositionAndRotation(_bones[RightHand]!.position + aim * V.forward * .075f, aim);
            }
            if (rod && _rod && _reel && !hasReel) _reel!.SetPositionAndRotation(_rod!.position, _rod.rotation);
        }
        _ride.Draw(_root.transform, p.Vehicle, live ? _bones : null, blend);
        _rig.Draw(_art, _root.transform, p.Rig, blend, _heldSlot, _reelSlot);
        _ready = live;
        if (!_label) return;
        var distance = (p.Position - local.Position).Length();
        if (_label!.gameObject.activeSelf != (distance < 32)) _label.gameObject.SetActive(distance < 32);
        if (distance >= 32) return;
        if (helm && live && _bones[19]) _label.transform.position = _bones[19]!.position + V.up*.38f;
        else _label.transform.localPosition = new V(0, 1.98f, 0);
        _label.transform.rotation = Quaternion.Euler(local.Pitch, local.Yaw, 0);
        _label.transform.localScale = V.one * Math.Clamp(distance * .115f, .75f, 2.6f);
        var action = p.Vehicle is { } ride && (ride.Mode != Riding.Deck || !rod) ? ride.Label :
            _motion.Speed > .45f && !rod && !tool ? "行走" : Pose.Label(p.Action);
        if (_lastName != p.Name || _lastAction != action)
        {
            _lastName = p.Name;
            _lastAction = action;
            _label.text = p.Name + "  ·  " + action;
        }
    }

    public void Dispose()
    {
        if (_root) Object.Destroy(_root);
    }
}
