using HarmonyLib;
using RF4.Client.FishingScene;
using UnityEngine;

namespace Rf4.Ofcm.BepInEx;

// Input for a server-authorized craft in the visiting scene only. No changes to the
// client's global input, ticket desk, factory, or paid vehicle instances.
// The boat body continues sampling the real water. Its controller computes
// thrust, torque and propeller immersion during this fixed step.
internal sealed class WaterHelm : IDisposable
{
    private readonly Harmony _harmony = new("community.ofcm.water.helm.25034");
    [ThreadStatic] private static BoatController? _craft;
    [ThreadStatic] private static Vector2 _axes;

    internal WaterHelm()
    {
        try
        {
            // The native chooser dereferences the rental driver camera even
            // on our disabled hulls. Override only the two-socket OFCM craft.
            _harmony.Patch(AccessTools.DeclaredMethod(typeof(BoatController),"fnoodipkjmg")
                ?? throw new MissingMethodException("BoatController.fnoodipkjmg"),
                prefix:new HarmonyMethod(typeof(WaterHelm),nameof(ChooseSocket)));
            _harmony.Patch(AccessTools.DeclaredMethod(typeof(Fisher),"cmihecdgfob")
                ?? throw new MissingMethodException("Fisher.cmihecdgfob"),
                prefix:new HarmonyMethod(typeof(WaterHelm),nameof(PutRod)));
            Bind(AccessTools.PropertyGetter(typeof(BoatController), "gmalnanfjof"), nameof(Driving));
            Bind(AccessTools.DeclaredMethod(typeof(BoatController), "hlegfdaclkg"), nameof(Horizontal));
            Bind(AccessTools.DeclaredMethod(typeof(BoatController), "dneplgofdbn"), nameof(Vertical));
        }
        catch { Dispose(); throw; }
    }
    private static bool ChooseSocket(BoatController __instance, ref RodRestController? __result)
    {
        var boat=WaterFleet.FindBoat(__instance);
        if (boat==null) return true;
        __result=boat.FreeSocket();
        return false;
    }

    private static bool PutRod(Fisher __instance,ref bool __result)
    {
        // The game may dispatch the native 0 shortcut before or after our
        // Update. A single press must never also put down a bank stick.
        if(!WaterFleet.TryPut(__instance))return true;
        __result=true;
        return false;
    }

    private void Bind(System.Reflection.MethodInfo? getter, string adapter)
        => _harmony.Patch(getter ?? throw new MissingMethodException(adapter),
            postfix:new HarmonyMethod(typeof(WaterHelm),adapter));
    private static bool Ours(BoatController instance) => _craft != null && _craft.Pointer == instance.Pointer;
    private static void Driving(BoatController __instance, ref bool __result)
    {
        if (Ours(__instance)) __result=true;
    }
    private static void Horizontal(BoatController __instance, ref float __result)
    {
        if (Ours(__instance)) __result = _axes.x;
    }
    private static void Vertical(BoatController __instance, ref float __result)
    {
        if (Ours(__instance)) __result = _axes.y;
    }

    internal static void Step(BoatController helm, Vector2 axes)
    {
        // Stock rental Start completes with the driver component asleep;
        // the pack's station supplies the input and seat instead.
        if (helm.enabled || helm.jfmehkecolg != null || _craft != null)
            throw new InvalidOperationException("船只控制权已变更");
        _craft = helm;
        _axes = axes;
        try { helm.FixedUpdate(); }
        finally { _craft = null; }
    }

    public void Dispose() => _harmony.UnpatchSelf();
}
