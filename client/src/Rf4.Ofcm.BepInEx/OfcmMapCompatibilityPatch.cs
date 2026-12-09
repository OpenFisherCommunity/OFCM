using HarmonyLib;

namespace Rf4.Ofcm.BepInEx;

internal static class OfcmMapCompatibilityPatch
{
    internal static BepInExAssetService? Service { get; set; }

    [HarmonyPostfix]
    internal static void ValidScenePostfix(string __0, ref bool __result)
    {
        if (!__result && Service?.TryPrepareMapScene(__0) == true)
        {
            __result = true;
        }
    }

    [HarmonyPostfix]
    internal static void SceneListPostfix(string __0, ref bool __result)
    {
        if (!__result && Service?.TryGetMap(__0, out _) == true)
        {
            __result = true;
        }
    }

    [HarmonyPostfix]
    internal static void NewOceanPostfix(string __0, ref bool __result)
    {
        var renderer = Service?.GetMapOceanRenderer(__0);
        if (string.IsNullOrWhiteSpace(renderer))
        {
            return;
        }

        __result = renderer.Equals("crest", StringComparison.OrdinalIgnoreCase);
    }

    [HarmonyPostfix]
    internal static void OldOceanPostfix(string __0, ref bool __result)
    {
        var renderer = Service?.GetMapOceanRenderer(__0);
        if (string.IsNullOrWhiteSpace(renderer))
        {
            return;
        }

        __result = renderer.Equals("crest-old", StringComparison.OrdinalIgnoreCase) ||
                   renderer.Equals("old", StringComparison.OrdinalIgnoreCase);
    }
}
