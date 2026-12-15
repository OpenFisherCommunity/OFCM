using HarmonyLib;

namespace Rf4.Ofcm.BepInEx;

internal static class OfcmMapPreviewPatch
{
    internal static BepInExAssetService? Service { get; set; }

    [HarmonyPrefix]
    internal static void InvalidatePrefix(object __instance)
    {
        try
        {
            Service?.TryApplyMapPreview(__instance);
        }
        catch (Exception exception)
        {
            Service?.LogAsyncCallbackFailure(exception);
        }
    }
}
