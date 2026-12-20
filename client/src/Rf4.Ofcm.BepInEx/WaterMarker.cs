namespace Rf4.Ofcm.BepInEx;

internal static class WaterMarker
{
    internal static bool Matches(string kind, float? squaredDistance) =>
        squaredDistance is { } delta ? delta <= .01f : kind == "spawn";
}
