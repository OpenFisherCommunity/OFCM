using HarmonyLib;

namespace Rf4.Ofcm.BepInEx;

internal static class OfcmCatalogCapturePatch
{
    internal static BepInExContentRuntime? Runtime { get; set; }

    [HarmonyPrefix]
    internal static void Prefix(object __0)
    {
        // The very next login callback can resolve an equipped item by numeric ID.
        // Supply the extended dictionary to RF4's first index build, not a later frame.
        if (__0 is not null)
            Runtime?.BeforeCatalogBuild(__0);
    }
}
