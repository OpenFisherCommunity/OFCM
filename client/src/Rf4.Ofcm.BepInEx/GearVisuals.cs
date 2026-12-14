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
    private readonly List<Material> _skinMaterials = new();

    internal void ClearGearVisuals()
    {
        _gearItems.Clear();
        _shopIcons = null;
        _preparedGear.Clear();
        if (_gearRoot != null) Object.Destroy(_gearRoot);
        _gearRoot = null;
        foreach (var material in _skinMaterials) if (material) Object.Destroy(material);
        _skinMaterials.Clear();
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

    private static Transform ResolveTransform(GameObject model, string path)
    {
        static IEnumerable<Transform> Children(Transform root)
        {
            for (var i = 0; i < root.childCount; i++) yield return root.GetChild(i);
        }
        return path == "." ? model.transform :
            TransformPath.Resolve(model.name, path, Children(model.transform), t => t.name, Children);
    }

    private GameObject PrepareGearModel(GearModelRoute gear)
    {
        if (_preparedGear.TryGetValue(gear.ItemId, out var ready) && ready) return ready;
        if (LoadAsset(gear.ModelAssetId) is not Il2CppObjectBase model || model.TryCast<GameObject>() is not { } source)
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
        Material? skin = null;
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
                var material = gear.MaterialAssetId == null ? materials[gear.MaterialSlot] :
                    (LoadAsset(gear.MaterialAssetId) as Il2CppObjectBase)?.TryCast<Material>();
                if (material == null)
                    throw new InvalidDataException($"Missing Material at '{gear.MaterialRenderer}' slot {gear.MaterialSlot}.");
                if (gear.TextureAssetId is { } textureId)
                {
                    var property = gear.TextureProperty!;
                    if (!material.HasProperty(property))
                        throw new InvalidDataException($"Material '{material.name}' has no property '{property}'.");
                    if ((LoadAsset(textureId) as Il2CppObjectBase)?.TryCast<Texture2D>() is not { } texture)
                        throw new InvalidDataException($"Expected Texture2D at '{textureId}'.");
                    // The model and other Mods may all share the source material.
                    skin = new Material(material);
                    skin.SetTexture(property, texture);
                    material = skin;
                }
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
            _preparedGear[gear.ItemId] = copy;
            if (skin != null) _skinMaterials.Add(skin);
            return copy;
        }
        catch (Exception ex)
        {
            Object.Destroy(copy);
            if (skin != null) Object.Destroy(skin);
            throw new InvalidDataException($"Gear '{gear.GearId}' could not prepare '{gear.ModelAssetId}': " +
                ex.GetBaseException().Message, ex);
        }
    }
}
