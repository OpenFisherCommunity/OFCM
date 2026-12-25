using HarmonyLib;

namespace Rf4.Ofcm.BepInEx;

internal static class OfcmTokenCapturePatch
{
    [HarmonyPrefix]
    internal static void Prefix([HarmonyArgument(2)] string loginToken)
    {
        BepInExOfcmTokenSource.CaptureObservedToken("kdnajnloahj.captured", loginToken);
    }
}
