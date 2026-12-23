using Ofcm.Water;
using RF4.Client.FishingScene;
using UnityEngine;
using Object = UnityEngine.Object;
using N = System.Numerics;
using V = UnityEngine.Vector3;
using Q = UnityEngine.Quaternion;

namespace Rf4.Ofcm.VisibleAnglers;

internal sealed class RideReader
{
    private Transform? _lastBoat;
    private Transform? _source;
    private Transform?[] _parts = Array.Empty<Transform?>();
    internal string Status { get; private set; } = "-";
    internal static N.Vector3 Pos(V v) => new(v.x,v.y,v.z);
    private static N.Quaternion Rot(Q q) => new(q.x,q.y,q.z,q.w);

    internal Ride? Read(Fisher fisher, V feet)
    {
        Status = "-";
        // The seat controller is the authoritative station. Do not infer
        // driving from being near a parked hull, or from the fisher's speed.
        var station = fisher.eaacbfpjnjb?.TryCast<Component>();
        Transform? root = station ? station!.transform : null;
        for (int i = 0; i < 3 && root && Array.IndexOf(Ride.Docks,root!.name)<0; ++i)
            root = root!.parent;
        bool deck = false;
        if (!station && _lastBoat)
        {
            var local = _lastBoat!.InverseTransformPoint(feet);
            if (MathF.Abs(local.x) <= 1.16f && local.y is >= .07f and <= .95f && local.z is >= -3.88f and <= 3.54f)
            { root = _lastBoat; deck = true; }
            else _lastBoat = null;
        }
        if (!root || !root!.gameObject.activeInHierarchy) return null;
        var index = Array.IndexOf(Ride.Docks, root.name);
        if (index < 0 || !root.Find("Seat")) return null;
        bool bike = index == Ride.Docks.Length - 1;
        if (!root.Find(bike ? "Bars" : "BowDeck")) return null;
        _lastBoat = bike ? null : root;
        if (_source != root)
        {
            _source = root;
            _parts = (bike ? Ride.BikeParts : Ride.BoatParts).Select(n => (Transform?)root.Find(n)).ToArray();
        }
        var parts = new List<Joint>(_parts.Length);
        for (byte i=0; i<_parts.Length; ++i)
        {
            var part = _parts[i];
            if (part) parts.Add(new Joint(i, Pos(part!.localPosition), Rot(part.localRotation)));
        }
        var mode = bike ? Riding.Bike : deck ? Riding.Deck : Riding.Helm;
        var ride = new Ride((byte)index, mode, Pos(root.position-feet), Rot(root.rotation), parts.ToArray());
        if (!ride.Valid) return null;
        Status = ride.Label + " " + root.name;
        return ride;
    }
}

internal sealed class RideView
{
    private Transform? _visual;
    private Transform?[] _parts = Array.Empty<Transform?>();
    private int _station = -1;
    private long _nextLookup;
    private V _left, _right, _seat;
    internal string Status { get; private set; } = "-";
    private static V Pos(N.Vector3 v) => new(v.X,v.Y,v.Z);
    private static Q Rot(N.Quaternion q) => new(q.X,q.Y,q.Z,q.W);

    internal void Draw(Transform root, Ride? ride, Transform?[]? bones, float blend)
    {
        if (ride == null || _station != ride.Station)
        {
            if (_visual) { _visual!.gameObject.SetActive(false); Object.Destroy(_visual.gameObject); }
            _visual = null; _station = -1; Status = "-";
            if (ride == null) return;
        }
        if (!_visual)
        {
            if (Environment.TickCount64 < _nextLookup) return;
            _nextLookup = Environment.TickCount64 + 500;
            var template = GameObject.Find(Ride.Docks[ride.Station]);
            if (!template || !template.transform.Find("Seat") ||
                !template.transform.Find(ride.Mode == Riding.Bike ? "Bars" : "BowDeck")) return;
            // Only mesh renderers and transforms. Never clone a driving
            // component, RPC endpoint, audio listener or physics body.
            _seat = template.transform.Find("Seat").localPosition;
            _visual = Wardrobe.Visual(template, root);
            _visual.name = "OFCM · 远端载具";
            _station = ride.Station;
            _parts = ride.Nodes.Select(n => (Transform?)_visual.Find(n)).ToArray();
            if (ride.Mode == Riding.Bike)
            {
                var left = template.transform.Find("Bars/GripL");
                var right = template.transform.Find("Bars/GripR");
                _left = left ? left.localPosition : new V(-.375f,.143f,-.292f);
                _right = right ? right.localPosition : new V(.375f,.143f,-.292f);
            }
            blend=1f;
        }
        Status = ride.Label + " " + Ride.Docks[ride.Station];
        // Parent follows the same smoothed feet position as the skeleton.
        // Interpolate the small relative offset only, never smooth a second
        // absolute vehicle position that could lag metres behind the rider.
        _visual!.localPosition = V.Lerp(_visual.localPosition, Pos(ride.Offset), blend);
        _visual.rotation = Q.Slerp(_visual.rotation, Rot(ride.Rotation), blend);
        foreach (var joint in ride.Parts)
        {
            var node = _parts[joint.Index];
            if (!node) continue;
            node!.localPosition = V.Lerp(node.localPosition, Pos(joint.Offset), blend);
            node.localRotation = Q.Slerp(node.localRotation, Rot(joint.Rotation), blend);
        }
        if (bones == null || ride.Mode == Riding.Deck) return;
        if (ride.Mode == Riding.Helm)
        {
            SeatDriver(_visual, bones);
            return;
        }
        if (!_parts[0]) return;
        var bars = _parts[0]!;
        var down = -_visual.up;
        var rightAxis = _visual.right;
        // Wrists sit behind the palm centres. Move upper arms/forearms,
        // preserving the received wrist rotation and all finger poses.
        Adjust(bones[22],bones[23],bones[25],bars.TransformPoint(_left)-bars.forward*.055f,down-rightAxis*.58f);
        Adjust(bones[28],bones[29],bones[31],bars.TransformPoint(_right)-bars.forward*.055f,down+rightAxis*.58f);
        Adjust(bones[3],bones[4],bones[6],_visual.TransformPoint(new V(-.235f,-.275f,.02f)),_visual.forward-rightAxis*.36f);
        Adjust(bones[9],bones[10],bones[12],_visual.TransformPoint(new V(.235f,-.275f,.02f)),_visual.forward+rightAxis*.36f);
    }

    private void SeatDriver(Transform hull, Transform?[] b)
    {
        if (!b[0] || !b[3] || !b[9] || !b[22] || !b[28]) return;
        var hips = b[0]!;
        var left = b[3]!;
        var right = b[9]!;
        var shoulders = (b[22]!.position + b[28]!.position) * .5f;
        if (!HelmPose.Torso(RideReader.Pos(left.position), RideReader.Pos(right.position),
            RideReader.Pos(shoulders), out var up, out var forward)) return;
        var seat = RideReader.Pos(_seat);
        var facing = hull.rotation * Q.Euler(6, 0, 0);
        var align = facing * Q.Inverse(Q.LookRotation(Pos(forward), Pos(up)));
        hips.rotation = align * hips.rotation;
        // Socket the centre of the two hip joints, not the animation root.
        hips.position += hull.TransformPoint(Pos(HelmPose.Hips(seat))) - (left.position + right.position) * .5f;
        Status += " · 坐姿";
        var wheel = _parts[2];
        var wheelAt = wheel ? wheel!.localPosition : _seat + new V(0, .272f, .496f);
        var q = wheel ? wheel!.localRotation : Q.identity;
        var turn = new N.Quaternion(q.x,q.y,q.z,q.w);
        for (int i = 0; i < 2; ++i)
        {
            float side = i == 0 ? -1 : 1;
            int leg = 3 + 6*i, arm = 22 + 6*i;
            var outward = hull.right * side;
            Adjust(b[leg], b[leg+1], b[leg+3], hull.TransformPoint(Pos(HelmPose.Ankle(seat,side))),
                hull.forward + outward*.14f);
            var (point, tangent) = HelmPose.Grip(side,turn);
            var wrist = b[arm+3];
            if (!wrist) continue;
            var grip = hull.TransformPoint(wheelAt + Pos(point));
            var direction = (hull.forward - hull.up*.08f - outward*.12f).normalized;
            int first = 32 + 15*i;
            var index = b[first+3]; var middle = b[first+6]; var little = b[first+12];
            float palm = middle ? Mathf.Clamp(V.Distance(middle!.position,wrist!.position),.06f,.115f) : .085f;
            Adjust(b[arm],b[arm+1],wrist,grip-direction*palm,-hull.up+outward*.6f);
            if (!middle || !index || !little) continue;
            var knuckles = middle!.position - wrist!.position;
            var across = index!.position - little!.position;
            if (V.Cross(knuckles,across).sqrMagnitude < .0000001f) continue;
            var hand = Q.LookRotation(knuckles,across);
            var onRim = Q.LookRotation(direction,hull.TransformDirection(Pos(tangent)));
            wrist.rotation = onRim * Q.Inverse(hand) * wrist.rotation;
            // Curl the four fingers around the rim. Use joint directions, never
            // RF4-specific guesses about the local axes of each finger bone.
            for (int j = first+3; j < first+15; j += 3)
            {
                var a=b[j]; var m=b[j+1]; var tip=b[j+2];
                if (!a || !m || !tip) continue;
                var inside = (hull.TransformPoint(wheelAt)-grip).normalized;
                a!.rotation = Q.FromToRotation(m!.position-a.position, direction+inside*.42f)*a.rotation;
                m.rotation = Q.FromToRotation(tip!.position-m.position, inside-direction*.2f)*m.rotation;
            }
        }
    }

    private static void Adjust(Transform? upper, Transform? lower, Transform? last, V target, V guide)
    {
        if (!upper || !lower || !last) return;
        if (!RiderIK.Bend(RideReader.Pos(upper!.position),RideReader.Pos(lower!.position),
            RideReader.Pos(last!.position),RideReader.Pos(target),RideReader.Pos(guide),out var bend,out var end)) return;
        var rotation=last.rotation;
        upper.rotation=Q.FromToRotation(lower.position-upper.position,Pos(bend)-upper.position)*upper.rotation;
        lower.rotation=Q.FromToRotation(last.position-lower.position,Pos(end)-lower.position)*lower.rotation;
        last.rotation=rotation;
    }
}
