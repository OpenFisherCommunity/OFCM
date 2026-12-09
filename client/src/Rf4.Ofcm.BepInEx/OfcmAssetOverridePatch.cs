using HarmonyLib;

namespace Rf4.Ofcm.BepInEx;

internal static class OfcmAssetOverridePatch
{
    internal static BepInExAssetService? Service { get; set; }

    [HarmonyPostfix]
    internal static void Postfix<T>(string assetId, string bundleName, ref T __result)
    {
        if (__result is not null || Service is null)
        {
            return;
        }

        var loaded = Service.TryLoadOverrideAsset(bundleName, assetId, typeof(T));
        if (loaded is T typed)
        {
            __result = typed;
        }
    }
}
