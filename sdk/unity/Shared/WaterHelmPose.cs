using System;
using System.Numerics;

namespace Ofcm.Water
{
// Keep both limb lengths during grip and foot placement. The bend guide is
// expressed in world space so that leaning the bike also moves both elbows.
internal static class RiderIK
{
    internal static bool Bend(Vector3 shoulder, Vector3 elbow, Vector3 hand, Vector3 target,
        Vector3 guide, out Vector3 bend, out Vector3 end)
    {
        bend = elbow; end = hand;
        float a = Vector3.Distance(shoulder, elbow), b = Vector3.Distance(elbow, hand);
        var direction = target - shoulder;
        float length = direction.Length();
        if (!(length > .001f && a > .01f && b > .01f)) return false;
        direction /= length;
        float d = Math.Clamp(length, MathF.Abs(a - b) + .001f, a + b - .001f);
        float along = (a * a + d * d - b * b) / (2 * d);
        var side = guide - direction * Vector3.Dot(direction, guide);
        if (!(side.LengthSquared() > .00001f)) return false;
        bend = shoulder + along * direction + Vector3.Normalize(side) * MathF.Sqrt(MathF.Max(0, a * a - along * along));
        end = shoulder + direction * d;
        return true;
    }
}

// Open-bow fleet model, in metres. The empty Seat marker points to the cushion
// surface. The physical fisher_place anchor is on the cockpit floor instead.
internal static class HelmPose
{
    internal static Vector3 Hips(Vector3 seat) => seat + new Vector3(0, .098f, -.008f);
    internal static Vector3 Ankle(Vector3 seat, float side) => seat + new Vector3(.176f * side, -.332f, .289f);

    // Measured rim radius .155 m, tilted 29 degrees. Avoid crossed arms at full
    // lock: let the grip slide along the rim as the wheel passes through the hands.
    internal static (Vector3 Point, Vector3 Up) Grip(float side, Quaternion wheel)
    {
        var angle = MathF.Atan2(2 * wheel.W * wheel.Z, 1 - 2 * wheel.Z * wheel.Z);
        var grip = side * .29f + Math.Clamp(angle, -.42f, .42f) - angle;
        Vector3 radial = new(side * MathF.Cos(grip), side * MathF.Sin(grip) * .876f, side * MathF.Sin(grip) * .482f);
        Vector3 tangent = new(-MathF.Sin(grip), MathF.Cos(grip) * .876f, MathF.Cos(grip) * .482f);
        return (Vector3.Transform(radial * .155f, wheel), Vector3.Transform(tangent, wheel));
    }

    // Derive anatomical axes from the two femur heads and shoulders. RF4's
    // bind-pose bone axes need not coincide with Unity forward or up.
    internal static bool Torso(Vector3 left, Vector3 right, Vector3 shoulders, out Vector3 up, out Vector3 forward)
    {
        up = shoulders - (left + right) * .5f;
        forward = Vector3.Cross(right - left, up);
        if (!(forward.LengthSquared() > .00001f)) return false;
        forward = Vector3.Normalize(forward);
        up = Vector3.Normalize(Vector3.Cross(forward, right - left));
        return true;
    }
}
}
