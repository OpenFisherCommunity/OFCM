using HarmonyLib;

namespace Rf4.Ofcm.BepInEx;

internal static class OfcmCatalogCapturePatch
{
    [HarmonyPrefix]
    internal static void Prefix(object __0)
    {
        BepInExContentRuntime.ObserveCatalogDictionary(__0);
    }
}
