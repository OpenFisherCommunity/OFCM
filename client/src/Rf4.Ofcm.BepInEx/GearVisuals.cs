using Il2CppInterop.Runtime.InteropTypes;
using Rf4.Ofcm.Core;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Rf4.Ofcm.BepInEx;

internal sealed partial class BepInExAssetService
{
    private readonly Dictionary<string, GearModelRoute> _gearItems = new(StringComparer.Ordinal);
    private readonly Dictionary<string, GameObject> _preparedGear = new(StringComparer.Ordinal);
    private IReadOnlyDictionary<string, string>? _shopIcons;
    private GameObject? _gearRoot;

    internal void ClearGearVisuals()
    {
        _gearItems.Clear();
        _shopIcons = null;
        _preparedGear.Clear();
        if (_gearRoot != null) Object.Destroy(_gearRoot);
        _gearRoot = null;
    }

    internal Object? LoadGearIcon(string itemId)
    {
        if (_shopIcons == null || !_shopIcons.TryGetValue(itemId, out var iconId)) return null;
        try
        {
            if (LoadAsset(iconId) is Il2CppObjectBase value)
            {
                if (value.TryCast<Sprite>() is { } sprite) return sprite;
                if (value.TryCast<Texture2D>() is { } texture) return texture;
            }
            _log.LogWarning($"OFCM gear '{itemId}' requires a Sprite or Texture2D at '{iconId}'.");
        }
        catch (Exception ex)
        {
            _log.LogWarning($"OFCM gear icon '{iconId}' unavailable: {ex.GetBaseException().Message}");
        }
        return null;
    }

    private static Transform ResolveTransform(GameObject model, string path) =>
        path == "." ? model.transform : model.transform.Find(path) ??
            throw new InvalidDataException($"Missing transform '{path}' on '{model.name}'.");

    private GameObject PrepareGearModel(GearModelRoute gear)
    {
        if (_preparedGear.TryGetValue(gear.ItemId, out var ready)) return ready;
        if (LoadAsset(gear.ModelAssetId) is not GameObject source)
            throw new InvalidDataException($"Gear '{gear.GearId}' requires a GameObject at '{gear.ModelAssetId}'.");
        if (gear.MaterialRenderer == null && gear.Mounts.Count == 0) return source;

        // Never edit the bundle asset. Keep the working copy inactive in the hierarchy
        // while preserving activeSelf, so a game-created instance can activate normally.
        if (_gearRoot == null)
        {
            _gearRoot = new GameObject("OFCM gear templates");
            _gearRoot.SetActive(false);
            Object.DontDestroyOnLoad(_gearRoot);
        }
        var copy = Object.Instantiate(source, _gearRoot.transform, false);
        try
        {
            copy.name = source.name;
            if (gear.MaterialRenderer != null)
            {
                var renderer = ResolveTransform(copy, gear.MaterialRenderer).GetComponent<Renderer>() ??
                    throw new InvalidDataException($"Missing Renderer at '{gear.MaterialRenderer}'.");
                var materials = renderer.sharedMaterials;
                if (gear.MaterialSlot >= materials.Length)
                    throw new InvalidDataException($"No material slot {gear.MaterialSlot} at '{gear.MaterialRenderer}'.");
                if (LoadAsset(gear.MaterialAssetId!) is not Il2CppObjectBase value ||
                    value.TryCast<Material>() is not { } material)
                    throw new InvalidDataException($"Missing Material '{gear.MaterialAssetId}'.");
                materials[gear.MaterialSlot] = material;
                renderer.sharedMaterials = materials;
            }

            // Resolve every socket on the parent before adding any child to its hierarchy.
            var targets = gear.Mounts.Select(m => (Part: _gearItems[m.ItemId], Socket: ResolveTransform(copy, m.Path)))
                .ToArray();
            foreach (var (part, socket) in targets)
            {
                var prefab = PrepareGearModel(part);
                var type = FindType("RF4.Client.Assets." + part.Component);
                if (type == null || GetComponent(prefab, type) == null)
                    throw new InvalidDataException($"Part '{part.ItemId}' needs {part.Component} on its root.");
                var instance = Object.Instantiate(prefab, socket, false);
                instance.name = prefab.name;
            }
            _preparedGear.Add(gear.ItemId, copy);
            return copy;
        }
        catch (Exception ex)
        {
            Object.Destroy(copy);
            throw new InvalidDataException($"Gear '{gear.GearId}' could not prepare '{gear.ModelAssetId}': " +
                ex.GetBaseException().Message, ex);
        }
    }
}
