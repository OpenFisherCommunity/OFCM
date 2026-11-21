using HarmonyLib;

namespace Rf4.Ofcm.BepInEx;

internal static class OfcmTokenCapturePatch
{
    [HarmonyPrefix]
    internal static void Prefix(string klhidkbince)
    {
        BepInExOfcmTokenSource.CaptureObservedToken("kdnajnloahj.captured", klhidkbince);
    }
}
