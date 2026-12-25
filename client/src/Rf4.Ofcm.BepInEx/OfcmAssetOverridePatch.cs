using System.Collections;
using BepInEx.Unity.IL2CPP.Utils.Collections;
using GameEnumerator = Il2CppSystem.Collections.IEnumerator;
using System.Reflection;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes;

namespace Rf4.Ofcm.BepInEx;

internal static class OfcmAssetOverridePatch
{
    private static readonly string[] DefaultBundleCandidates = { "fishes", "maps" };

    internal static BepInExAssetService? Service { get; set; }

    [HarmonyPostfix]
    internal static void SyncPostfix<T>(string __0, string __1, ref T __result)
    {
        if (__result is not null || Service is null)
        {
            return;
        }

        var loaded = Service.TryLoadOverrideAsset(__1, __0, typeof(T));
        if (loaded is T typed)
        {
            __result = typed;
        }
    }

    [HarmonyPrefix]
    internal static bool AsyncByIdPrefix<T>(
        string __0,
        Il2CppSystem.Action<T> __1,
        ref GameEnumerator __result)
    {
        var bundleName = Service?.ResolveBundleNameForType(typeof(T));
        return TrySetImmediateResult(
            __0,
            __1,
            typeof(T),
            bundleName is null ? DefaultBundleCandidates : new[] { bundleName },
            ref __result);
    }

    [HarmonyPrefix]
    internal static bool AsyncByBundlePrefix<T>(
        string __0,
        string __1,
        Il2CppSystem.Action<T> __2,
        ref GameEnumerator __result)
    {
        return TrySetImmediateResult(
            __0,
            __2,
            typeof(T),
            new[] { __1 },
            ref __result);
    }

    [HarmonyPrefix]
    internal static bool AsyncByMetaPrefix<T>(
        Il2CppObjectBase __0,
        Il2CppSystem.Action<T> __1,
        ref GameEnumerator __result)
    {
        var assetId = GetMetaAssetId(__0);
        if (string.IsNullOrWhiteSpace(assetId))
        {
            return true;
        }

        var bundleName = Service?.ResolveBundleNameForType(typeof(T));
        return TrySetImmediateResult(
            assetId!,
            __1,
            typeof(T),
            bundleName is null ? DefaultBundleCandidates : new[] { bundleName },
            ref __result);
    }

    [HarmonyPrefix]
    internal static bool AsyncByMetaNonGenericPrefix(
        Il2CppObjectBase __0,
        object __1,
        ref GameEnumerator __result)
    {
        if (__1 is null) return true;
        var parameterType = GetDelegateParameterType(__1);
        if (Service?.ResolveGearRequest(__0, parameterType) is { } gear)
            return TrySetImmediateResult(gear.SystemId, __1, parameterType, new[] { gear.Bundle }, ref __result);
        var assetId = GetMetaAssetId(__0);
        if (string.IsNullOrWhiteSpace(assetId))
        {
            return true;
        }

        var bundleName = Service?.ResolveBundleNameForType(parameterType);
        return TrySetImmediateResult(
            assetId!,
            __1,
            parameterType,
            bundleName is null ? DefaultBundleCandidates : new[] { bundleName },
            ref __result);
    }

    internal static bool MapLoadPrefix<T>(string __0, ref T __result)
    {
        if (Service?.TryGetMinimap(__0, typeof(T)) is not T map) return true;
        __result = map;
        return false;
    }

    [HarmonyPrefix]
    internal static bool ResourcesLoadPrefix<T>(string __0, ref T __result)
    {
        if (Service is null ||
            string.IsNullOrWhiteSpace(__0) ||
            !__0.StartsWith("Maps/", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var bundleName = Service.ResolveBundleNameForType(typeof(T));
        if (!string.Equals(bundleName, "maps", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var assetId = __0["Maps/".Length..].Trim();
        if (string.IsNullOrWhiteSpace(assetId))
        {
            return true;
        }

        var loaded = Service.TryLoadOverrideAsset("maps", assetId, typeof(T));
        if (loaded is not T typed)
        {
            return true;
        }

        __result = typed;
        return false;
    }

    private static bool TrySetImmediateResult<T>(
        string assetId,
        Il2CppSystem.Action<T> callback,
        Type componentType,
        IEnumerable<string> bundleNames,
        ref GameEnumerator result)
    {
        if (Service is null || callback is null || string.IsNullOrWhiteSpace(assetId))
        {
            return true;
        }

        if (!TryLoadAsset(assetId, componentType, bundleNames, out var loaded) ||
            loaded is not T typed)
        {
            return true;
        }

        result = new ImmediateAssetEnumerator(() => InvokeCallback(() => callback.Invoke(typed))).WrapToIl2Cpp();
        return false;
    }
    internal static GameEnumerator Deliver(Action send) =>
        new ImmediateAssetEnumerator(() => InvokeCallback(send)).WrapToIl2Cpp();

    private static bool TrySetImmediateResult(
        string assetId,
        object callback,
        Type componentType,
        IEnumerable<string> bundleNames,
        ref GameEnumerator result)
    {
        var invoke = callback.GetType().GetMethod("Invoke", new[] { componentType });
        if (invoke is null || !TryLoadAsset(assetId, componentType, bundleNames, out var loaded) ||
            !componentType.IsInstanceOfType(loaded))
            return true;

        result = Deliver(() => invoke.Invoke(callback, new[] { loaded }));
        return false;
    }

    private static bool TryLoadAsset(
        string assetId,
        Type componentType,
        IEnumerable<string> bundleNames,
        out object? loaded)
    {
        loaded = null;
        if (Service is null || componentType is null)
        {
            return false;
        }

        foreach (var bundleName in bundleNames.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            loaded = Service.TryLoadOverrideAsset(bundleName, assetId, componentType);
            if (loaded is not null)
            {
                return true;
            }
        }

        return false;
    }

    private static void InvokeCallback(Action callback)
    {
        try
        {
            callback();
        }
        catch (Exception exception)
        {
            Service?.LogAsyncCallbackFailure(exception);
        }
    }

    private static string? GetMetaAssetId(Il2CppObjectBase? meta)
    {
        if (meta is null)
        {
            return null;
        }

        var type = meta.GetType();
        var memberName = OfcmGameSymbols.Map("mnaoppceedb");
        var property = type.GetProperty(
            memberName,
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (property is not null)
        {
            return property.GetValue(meta) as string;
        }

        var field = type.GetField(
            memberName,
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        return field?.GetValue(meta) as string;
    }

    private static Type GetDelegateParameterType(object callback)
    {
        var invoke = callback.GetType().GetMethod("Invoke");
        return invoke?.GetParameters().FirstOrDefault()?.ParameterType ?? typeof(object);
    }

    private sealed class ImmediateAssetEnumerator : IEnumerator
    {
        private readonly Action _callback;
        private bool _completed;

        public ImmediateAssetEnumerator(Action callback)
        {
            _callback = callback;
        }

        public object Current => null!;

        public bool MoveNext()
        {
            if (_completed)
            {
                return false;
            }

            _completed = true;
            _callback();
            return false;
        }

        public void Reset() => _completed = false;
    }
}
