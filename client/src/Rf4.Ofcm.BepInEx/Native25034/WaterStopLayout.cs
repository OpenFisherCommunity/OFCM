using Rf4.Ofcm.Api;
using Rf4.Ofcm.Core;

namespace Rf4.Ofcm.BepInEx;

internal static class WaterStopLayout
{
    internal static bool Enabled(MapContentDefinition map) =>
        map.Properties.GetValueOrDefault("waterStopMarkers") == "lifebuoy" &&
        WaterRoutes.IsIndependent(map) &&
        MapRoutes.SpotSpawns(map).Count is >= 2 and <= 10;

    // Dock spawns face the water. Place the marker straight ahead.
    // The road spawns face along the route; place signs on the right shoulder.
    internal static (float X, float Y, float Z) Position(MapSpawn p, bool pier)
    {
        float a=p.Yaw*(MathF.PI/180f);
        return pier
            ? (p.X + 2.95f*MathF.Sin(a), p.Y-.1f, p.Z+2.95f*MathF.Cos(a))
            : (p.X + 2.98f*MathF.Cos(a), p.Y-.1f, p.Z-2.98f*MathF.Sin(a));
    }

    internal static bool InReach(float dx, float dy, float dz) =>
        MathF.Abs(dy) <= 1.25f && dx*dx + dz*dz <= 2.25f*2.25f;

    // Aim at the vertical span of the ring or the sign above it. Close to
    // the post a level gaze must still work irrespective of eye height.
    internal static bool Facing(float dx, float dy, float dz, float fx, float fy, float fz)
    {
        float horizontal = dx*dx + dz*dz;
        if (horizontal < .001f) return false;
        float targetY = Math.Clamp(fy*MathF.Sqrt(horizontal)/MathF.Max(.01f, MathF.Sqrt(fx*fx+fz*fz)),
                                   dy+.93f, dy+2.16f);
        return dx*fx + targetY*fy + dz*fz >= .925f*MathF.Sqrt(horizontal+targetY*targetY);
    }

    internal static bool CanSelect(uint from, uint to, bool inReach, bool driving,
        bool focused, bool sameVisit) => from != to && inReach && !driving && focused && sameVisit;
}
