using Rf4.Ofcm.Api;

[assembly: System.Reflection.AssemblyMetadata("OFCM.WaterFeature", "boatstation")]

namespace Rf4.Ofcm.BepInEx;

// Each pier opens RF4's Shop directly. Older packs still sell their tickets
// at the administration counter. Only that older shop needs a mixed filter.
internal static class WaterTicketDesk
{
    internal static bool SellsFares(MapContentDefinition map, string? channel) =>
        channel == "boatstation" || channel == "administration" &&
        !map.PointsOfInterest.Any(p => p.Interaction == "boatstation");
}
