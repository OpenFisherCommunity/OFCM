using UnityEngine;
using V = System.Numerics.Vector3;
using Q = System.Numerics.Quaternion;

namespace Rf4.Ofcm.VisibleAnglers;

// Use the same RF4 transform names at both ends. Only the visual hierarchy
// participates, no physics joints or gameplay components are created remotely.
internal sealed class RigNodes
{
    public readonly Transform Root;
    public readonly Transform[] Bones;
    public readonly ulong Layout;
    private readonly Renderer? _spool;
    private readonly Material? _base;
    private readonly bool _reel;
    private readonly Vector3[] _positions;
    private readonly MaterialPropertyBlock _properties = new();
    private bool _first = true;

    public static bool Keep(string name, bool reel) => reel
        ? name is "leska" or "shpulya" or "chelnok" or "dugka" or "line_connector" or "line_intersect"
        : name.Contains("_joint_", StringComparison.OrdinalIgnoreCase) || name == "blanc_end";

    public RigNodes(Transform root, bool reel)
    {
        Root = root;
        _reel = reel;
        Bones = root.GetComponentsInChildren<Transform>(true).Where(t => t != root && Keep(t.name, reel))
            .OrderBy(t => t.name, StringComparer.Ordinal).Take(Flex.MaxNodes).ToArray();
        Layout = GearKey.Id((reel ? "reel:" : "rod:") + string.Join("|", Bones.Select(t => t.name)));
        _positions = new Vector3[Bones.Length + 1];
        if (!reel) return;
        _spool = root.GetComponentsInChildren<Renderer>(true).FirstOrDefault(r =>
            r.name.Contains("leska", StringComparison.OrdinalIgnoreCase) ||
            r.sharedMaterial && r.sharedMaterial.name.StartsWith("mat_leska_ibl", StringComparison.OrdinalIgnoreCase));
        if (_spool) _base = _spool!.sharedMaterial;
    }

    public Flex? Sample(byte slot)
    {
        var nodes = new Joint[Bones.Length];
        _positions[0] = Root.position;
        for (int i = 0; i < Bones.Length; i++)
        {
            var t = Bones[i];
            if (!t) return null;
            _positions[i + 1] = t.position;
            var p = t.localPosition;
            var q = t.localRotation;
            nodes[i] = new Joint((byte)i, new V(p.x,p.y,p.z), new Q(q.x,q.y,q.z,q.w));
            if (!nodes[i].Valid) return null;
        }
        var spool = _spool ? LineFinish.Read(_spool!, _properties) : null;
        return nodes.Length == 0 && spool == null ? null : new Flex(slot, Layout, nodes, spool);
    }

    public Transform At(int index) => index == 0 ? Root : Bones[index - 1];

    // Preserve the exact offset inside the ring, not the centre of the blank.
    public int Nearest(Vector3 point, ref float best)
    {
        int match = -1;
        for (int i = 0; i < _positions.Length; i++)
        {
            float distance = (_positions[i] - point).sqrMagnitude;
            if (distance >= best || distance > (_reel ? .0289f : .0064f)) continue;
            match = i;
            best = distance;
        }
        return match;
    }

    public bool Apply(Flex frame, float blend)
    {
        if (frame.Layout != Layout || Bones.Length != frame.Nodes.Length) return false;
        if (_first) blend = 1;
        _first = false;
        for (int i = 0; i < Bones.Length; i++)
        {
            var t = Bones[i];
            var p = frame.Nodes[i].Offset;
            var q = frame.Nodes[i].Rotation;
            t.localPosition = Vector3.Lerp(t.localPosition, new Vector3(p.X,p.Y,p.Z), blend);
            t.localRotation = Quaternion.Slerp(t.localRotation, new Quaternion(q.X,q.Y,q.Z,q.W).normalized, blend);
        }
        if (_spool && _base)
            LineFinish.Apply(_spool!, _base!, frame.Spool, _properties, true);
        return true;
    }
}
