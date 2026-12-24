using UnityEngine;
using Object = UnityEngine.Object;
using V = UnityEngine.Vector3;

namespace Rf4.Ofcm.VisibleAnglers;

// A slot owns only the transforms it created. Changing a model or removing a reel
// retires the old visual immediately, even if the new bundle is still being indexed.
internal sealed class GearSlot
{
    private GearKind _kind;
    private GearKey _key;
    private long _retry;
    private AnimationClip? _swim;
    public Transform? Root { get; private set; }
    public RigNodes? Guides { get; private set; }

    public Transform? Set(Wardrobe art, Transform parent, GearKind kind, GearKey key)
    {
        if (kind != _kind || key != _key)
        {
            Clear();
            _kind = kind;
            _key = key;
        }
        if (key.Empty || Root || !art.Indexed || Environment.TickCount64 < _retry) return Root;
        var prefab = art.Gear(kind, key);
        if (prefab)
        {
            Root = Wardrobe.Visual(prefab!, parent, kind: kind);
            if (kind is GearKind.Rod or GearKind.Reel) Guides = new RigNodes(Root, kind == GearKind.Reel);
            if (kind == GearKind.Fish)
            {
                var asset = prefab!.GetComponentInChildren<RF4.Client.Assets.FishAsset>(true);
                _swim = asset?.swimAnimation ?? asset?.idleAnimation;
                var animator = prefab.GetComponentInChildren<Animator>(true);
                if (animator) Root.gameObject.AddComponent<Animator>().avatar = animator.avatar;
            }
        }
        else _retry = Environment.TickCount64 + 200;
        return Root;
    }

    public void AnimateFish()
    {
        if (_swim && Root && _swim!.length > 0)
            _swim.SampleAnimation(Root!.gameObject, Time.time % _swim.length);
    }

    public void Clear()
    {
        Guides = null;
        _swim = null;
        if (Root)
        {
            Root!.gameObject.SetActive(false);
            Object.Destroy(Root.gameObject);
        }
        Root = null;
        _retry = 0;
    }
}

internal sealed class TackleView
{
    private readonly List<GearSlot> _parts = new();
    private readonly List<LineRenderer> _lines = new();
    private readonly RigNodes?[] _guides = new RigNodes?[Tackle.MaxFrames];
    private readonly MaterialPropertyBlock _properties = new();
    public int Pins { get; private set; }
    public bool Multicolor { get; private set; }
    public int Parts => _parts.Count(s => s.Root);
    public int Lines => _lines.Count(l => l && l.enabled);
    public string Models => string.Join(",", _parts.Where(p => p.Root).Take(24).Select(p => p.Root!.name));

    public void Draw(Wardrobe art, Transform parent, Tackle? rig, float blend, GearSlot held, GearSlot reel)
    {
        var parts = rig?.Items ?? Array.Empty<Part>();
        var strands = rig?.Lines ?? Array.Empty<Strand>();
        while (_parts.Count > parts.Length)
        {
            _parts[^1].Clear();
            _parts.RemoveAt(_parts.Count - 1);
        }
        while (_lines.Count > strands.Length)
        {
            _lines[^1].enabled = false;
            Object.Destroy(_lines[^1].gameObject);
            _lines.RemoveAt(_lines.Count - 1);
        }
        for (int i = 0; i < parts.Length; i++)
        {
            if (_parts.Count == i) _parts.Add(new GearSlot());
            var item = parts[i];
            var prior = _parts[i].Root;
            var root = _parts[i].Set(art, parent, item.Kind, item.Key);
            if (!root) continue;
            if (item.Kind == GearKind.Fish) _parts[i].AnimateFish();
            var p = item.Offset;
            var q = item.Rotation;
            var target = new V(p.X, p.Y, p.Z);
            var weight = prior != root || (root!.localPosition - target).sqrMagnitude > 16 ? 1 : blend;
            root!.localPosition = V.Lerp(root.localPosition, target, weight);
            root.rotation = Quaternion.Slerp(root.rotation, new Quaternion(q.X, q.Y, q.Z, q.W), weight);
            root.localScale = new V(item.Scale.X, item.Scale.Y, item.Scale.Z);
        }
        Array.Clear(_guides, 0, _guides.Length);
        Pins = 0;
        Multicolor = false;
        var frames = rig?.Frames ?? Array.Empty<Flex>();
        for (int i = 0; i < frames.Length; i++)
        {
            var frame = frames[i];
            var slot = frame.Slot switch { 0 => held, 1 => reel, _ => _parts[frame.Slot - 2] };
            var guides = slot.Guides;
            if (guides == null || !guides.Apply(frame, blend)) continue;
            _guides[i] = guides;
            Multicolor |= frame.Spool is { } spool && LineFinish.Rainbow(spool);
        }
        for (int i = 0; i < strands.Length; i++)
        {
            if (_lines.Count == i)
            {
                var node = new GameObject("OFCM · 钓线");
                node.transform.SetParent(parent, false);
                var line = node.AddComponent<LineRenderer>();
                line.useWorldSpace = false;
                line.enabled = false;
                _lines.Add(line);
            }
            var dst = _lines[i];
            var src = strands[i];
            var material = LineFinish.Native(src.Surface, false) ?? art.LineMaterial(src.Material, src.Model);
            dst.enabled = material;
            if (!material) continue;
            LineFinish.Apply(dst, material!, src.Surface, _properties, false);
            dst.startColor = LineFinish.Unpack(src.Color);
            dst.endColor = LineFinish.Unpack(src.EndColor ?? src.Color);
            dst.startWidth = dst.endWidth = src.Width;
            var snap = dst.positionCount != src.Points.Length;
            dst.positionCount = src.Points.Length;
            for (int j = 0; j < src.Points.Length; j++)
            {
                var p = src.Points[j];
                var target = new V(p.X, p.Y, p.Z);
                int anchor = src.Anchors?[j] ?? 0;
                if (anchor != 0)
                {
                    var nodes = _guides[(anchor >> 8) - 1];
                    if (nodes == null) { dst.enabled = false; break; }
                    var pin = nodes.At(anchor & 255);
                    dst.SetPosition(j, parent.InverseTransformPoint(pin.TransformPoint(target)));
                    Pins++;
                    continue;
                }
                var prev = snap ? target : dst.GetPosition(j);
                dst.SetPosition(j, (prev - target).sqrMagnitude > 16 ? target : V.Lerp(prev, target, blend));
            }
        }
    }
}
