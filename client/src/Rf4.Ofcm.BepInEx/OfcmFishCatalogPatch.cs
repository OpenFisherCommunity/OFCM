using HarmonyLib;

namespace Rf4.Ofcm.BepInEx;

internal static class OfcmFishCatalogPatch
{
    internal static BepInExAssetService? Service { get; set; }

    [HarmonyPostfix]
    internal static void AwakePostfix(object __instance)
    {
        try
        {
            Service?.TryInjectFishAssets(__instance);
        }
        catch (Exception exception)
        {
            Service?.LogAsyncCallbackFailure(exception);
        }
    }
}
