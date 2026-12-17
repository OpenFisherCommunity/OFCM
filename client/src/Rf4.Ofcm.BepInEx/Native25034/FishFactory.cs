using HarmonyLib;
using RF4.Client.Assets;
using RF4.Client.UI;
using RF4.Client.UI.GameResult;
using SceneFish = RF4.Client.FishingScene.Fish;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Rf4.Ofcm.BepInEx;

internal sealed partial class BepInExAssetService
{
    // A family is owned by the installed mod only if we built this exact native
    // object. A stock fish with a similar name must keep its original factory.
    private readonly Dictionary<IntPtr,FishFamilyAsset> _ownedFish = new();
    internal bool HasFishModels => _swimmers.Count > 0;

    internal void InstallFishFactory(Harmony harmony)
    {
        var installed = new List<System.Reflection.MethodBase>();
        try
        {
            void Bind(string method, string prefix, params Type[] signature)
            {
                var target = AccessTools.Method(typeof(FishFamilyAsset),method,signature)
                    ?? throw new MissingMethodException(nameof(FishFamilyAsset),method);
                harmony.Patch(target,prefix:new HarmonyMethod(typeof(BepInExAssetService),prefix));
                installed.Add(target);
            }
            Bind("edjfiagkkmg",nameof(CreateFish),typeof(dohoaehalpj),typeof(float));
            Bind("lfakjgjlahc",nameof(CreateFishAsync),typeof(dohoaehalpj),typeof(float),
                typeof(Il2CppSystem.Action<GameObject>));
            // pofombkbgfi inlines ibjlcfkkagf on 25034. Both entries drive
            // this non-generic iterator, not the display-only fish catalog.
            var step = AccessTools.Method(typeof(FishFamilyAsset.ngplmpnnneb), "MoveNext", Type.EmptyTypes)
                ?? throw new MissingMethodException("Missing live fish loader on 25034.");
            harmony.Patch(step, prefix: new HarmonyMethod(typeof(BepInExAssetService), nameof(BindLiveFamily)));
            installed.Add(step);
            var landed = AccessTools.Method(typeof(SceneFish), "dppimooibgm",
                new[] { typeof(lmeocpochih), typeof(int), typeof(eabpihljeli) })
                ?? throw new MissingMethodException("Missing result fish factory on 25034.");
            harmony.Patch(landed, prefix: new HarmonyMethod(typeof(BepInExAssetService), nameof(BindLandedFamily)));
            installed.Add(landed);
            _fishFactoryReady = true;
            // The preview is optional. A change in the widget must not turn
            // off the fight/landing factories.
            try
            {
                var fit = AccessTools.DeclaredMethod(typeof(RUIGameAssetPeviewWidget), "dhnljjogcfn",
                    new[] { typeof(onobdmohahp), typeof(GameAsset), typeof(GameObject) });
                if (fit?.ReturnType == typeof(float))
                    harmony.Patch(fit, postfix: new HarmonyMethod(typeof(BepInExAssetService), nameof(FitResultFish)));
            }
            catch (Exception error)
            {
                _log.LogWarning("OFCM result framing: " + error.GetBaseException().Message);
            }
        }
        catch(Exception e)
        {
            foreach(var method in installed)
                harmony.Unpatch(method,HarmonyPatchType.Prefix,harmony.Id);
            _log.LogWarning("OFCM fish display unavailable: " + e.GetBaseException().Message);
        }
    }

    private bool _fishFactoryReady;

    // 25034: 0x103e7c0 calls the virtual scale selector (0x103fa20)
    // at +0x314 and passes its result to ZoomToObject at +0x6f9.
    // Adjust the initial camera distance, never the fish or its collider.
    private static void FitResultFish(RUIGameAssetPeviewWidget __instance, GameAsset __1,
        GameObject __2, ref float __result)
    {
        if (!__1 || !__2 || __1.TryCast<FishFamilyAsset>() is not { } family ||
            !Owns(family, out var service)) return;
        try
        {
            var host = __instance.GetComponentInParent<RUIGameResultDialog>();
            if (!host || host.m_widget?.m_preview?.Pointer != __instance.Pointer ||
                __instance.orthographic || !__instance.kbmbngglnge) return;
            var skin = __2.GetComponentInChildren<SkinnedMeshRenderer>(true);
            if (!skin || !skin.sharedMesh) return;
            var body = skin.sharedMesh.bounds.size;
            var across = Mathf.Max(body.x, body.y);
            var rect = __instance.kbmbngglnge;
            if (!(across > 0 && body.z > 0 && rect.width > 0 && rect.height > 0)) return;

            // In NGUI units the result surface includes a 60-unit overscan.
            // Reserve room for the ruler flags and lower award row, including
            // an off-centre mouth pivot. A distance factor of 1.5 frames one
            // body length per widget height at this widget's native 30° FOV. Keep 4% for fin motion.
            var room = Mathf.Clamp(rect.height * .72f - 446f, 132f, rect.height * .46f);
            var length = Mathf.Min(rect.width * .82f, room * body.z / across);
            var scale = 1.56f * rect.height / length;
            if (float.IsFinite(scale)) __result = Mathf.Max(__result, scale);
        }
        catch (Exception error)
        {
            service._log.LogWarning("OFCM result framing: " + error.GetBaseException().Message);
        }
    }

    private FishFamilyAsset? OwnedFamily(string? key)
    {
        if (string.IsNullOrEmpty(key) ||
            !_assetOverrides.TryGetValue(OverrideKey("fishes", key), out var id) ||
            !_swimmers.TryGetValue(id, out var route) || !route.Family ||
            !string.Equals(route.FishKey, key, StringComparison.Ordinal)) return null;

        return RigFish(route) is FishFamilyAsset family && Owns(family, out _) ? family : null;
    }

    // At 0x103d158 the result preview ignores the delivered family and
    // asks 0xb735e0 to load it from the stock directory again. Delegate to
    // its own typed overload, preserving the requested layer and animation.
    private static bool BindLandedFamily(lmeocpochih __0, int __1, eabpihljeli __2, ref SceneFish __result)
    {
        var service = OfcmAssetOverridePatch.Service;
        if (service == null || !service._fishFactoryReady || __0 == null) return true;
        try
        {
            var key = __0.gmafbfjkjpb;
            if (service.OwnedFamily(key) is not { } family) return true;
            var fish = SceneFish.dppimooibgm(family, __0, __1, __2, false);
            if (!fish) throw new InvalidDataException("Missing result model: " + key);
            __result = fish;
            service._log.LogInfo($"OFCM result fish: {key}, size={(int)__0.hcgnofefffh}, mass={__0.daknlhmlpbj} g");
            return false;
        }
        catch (Exception error)
        {
            service._log.LogWarning("OFCM result fish could not be bound: " + error.GetBaseException().Message);
            return true;
        }
    }

    // RF4 4.0.25034: 0xf96ca0 loads f22 (or f1) at state 0. Resume with
    // the actual family in state 1. The game still determines size and
    // length, binds the fight state, and notifies its own fishing set.
    private static void BindLiveFamily(FishFamilyAsset.ngplmpnnneb __instance)
    {
        var service = OfcmAssetOverridePatch.Service;
        if (service == null || !service._fishFactoryReady || __instance.__1__state != 0) return;
        try
        {
            var data = __instance.model?.nbhppkkldpm;
            var key = data?.nhjofmmmngl;
            if (__instance.result == null || service.OwnedFamily(key) is not { } family) return;
            __instance.__8__1 = new FishFamilyAsset.mejligjigie
            {
                result = __instance.result,
                familyAsset = family
            };
            __instance.__1__state = 1;
            service._log.LogInfo($"OFCM live fish: {key}, size={(int)data!.hpjeeckiokf}, length={data.hkgndoipdlc:F3} m");
        }
        catch (Exception error)
        {
            service._log.LogWarning("OFCM fish family could not be bound: " + error.GetBaseException().Message);
        }
    }

    private static bool Owns(FishFamilyAsset family, out BepInExAssetService service)
    {
        service=OfcmAssetOverridePatch.Service!;
        return service != null && service._fishFactoryReady && family &&
            service._ownedFish.TryGetValue(family.Pointer,out var current) && current;
    }

    private static bool CreateFish(FishFamilyAsset __instance, dohoaehalpj __0, float __1,
        ref GameObject __result)
    {
        if(!Owns(__instance,out var service)) return true;
        __result=service.SpawnFish(__instance,(int)__0,__1)!;
        return false;
    }

    private static bool CreateFishAsync(FishFamilyAsset __instance, dohoaehalpj __0, float __1,
        Il2CppSystem.Action<GameObject> __2, ref Il2CppSystem.Collections.IEnumerator __result)
    {
        if(__2 is null || !Owns(__instance,out var service)) return true;
        __result=OfcmAssetOverridePatch.Deliver(() =>
            __2.Invoke(service.SpawnFish(__instance,(int)__0,__1)!));
        return false;
    }

    private GameObject? SpawnFish(FishFamilyAsset family,int size,float length)
    {
        GameObject? instance=null;
        try
        {
            // RF4 4.0.25034: 1=small, 2=medium, 3/4=large. Only this mod's
            // registered templates are candidates; never modify a shared prefab.
            var request=size switch
            {
                1=>family.smallFishName,
                3 or 4=>family.largeFishName,
                _=>family.mediumFishName
            };
            if (TryLoadOverrideAsset("fishes",request,typeof(FishAsset)) is not FishAsset model || !model)
                throw new InvalidDataException("Missing registered fish model: "+request);
            var skin=model.GetComponentInChildren<SkinnedMeshRenderer>(true);
            var span=skin.sharedMesh.bounds.size.z * Mathf.Abs(skin.transform.lossyScale.z);
            instance=Object.Instantiate(model.gameObject);
            instance.name=model.gameObject.name;
            if (length>0 && float.IsFinite(length) && span>0 && float.IsFinite(span))
                instance.transform.localScale *= length/span;
            return instance;
        }
        catch(Exception e)
        {
            if(instance) Object.Destroy(instance);
            _log.LogWarning("OFCM fish display "+family.name+": "+e.GetBaseException().Message);
            return null;
        }
    }
}
