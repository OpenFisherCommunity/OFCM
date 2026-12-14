using System.Reflection;
using Il2CppInterop.Runtime.InteropTypes;
using Rf4.Ofcm.Api;
using Rf4.Ofcm.Core;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Rf4.Ofcm.BepInEx;

internal sealed partial class BepInExAssetService
{
    private readonly Dictionary<string, (GameObject Root, object Component)> _minimaps = new(StringComparer.Ordinal);
    private bool _loadingMask;

    internal void ClearMapViews()
    {
        foreach (var item in _minimaps.Values)
            if (item.Root) Object.Destroy(item.Root);
        _minimaps.Clear();
    }

    internal Texture2D? LoadMapPreview(MapContentDefinition map)
    {
        var id = MapViews.ForMap(map).PreviewAssetId;
        if (id == null) return null;
        try { return Texture(id); }
        catch (Exception ex)
        {
            _log.LogWarning($"OFCM preview unavailable for {map.Id}: {ex.GetBaseException().Message}");
            return null;
        }
    }

    private Texture2D Texture(string id) =>
        (LoadAsset(id) as Il2CppObjectBase)?.TryCast<Texture2D>() ??
        throw new InvalidDataException($"Expected a Texture2D at '{id}'.");

    internal object? TryGetMinimap(string key, Type type)
    {
        if (_loadingMask || string.IsNullOrWhiteSpace(key) || !TryGetMap(key, out var map) ||
            MapViews.ForMap(map) is not { MinimapAssetId: { } id } views) return null;
        if (_minimaps.TryGetValue(map.Id, out var cached) && cached.Root) return cached.Component;
        GameObject? root = null;
        try
        {
            var image = Texture(id);
            var maskField = FindInstanceMember(type, "minimap_mask") ?? throw new MissingMemberException("minimap_mask");
            Texture2D? mask;
            if (views.MaskAssetId is { } maskId) mask = Texture(maskId);
            else
            {
                // Reuse the built-in mask by reference. Never write to the original component.
                _loadingMask = true;
                try
                {
                    var original = type.GetMethod("Load", new[] { typeof(string) })?.Invoke(null, new object[] { "level_001_lake" });
                    mask = original == null ? null : GetMemberValue(maskField, original) as Texture2D;
                }
                finally { _loadingMask = false; }
            }
            if (mask == null) throw new InvalidDataException("Minimap mask unavailable.");
            root = new GameObject($"OFCM minimap {map.Id}");
            root.SetActive(false);
            var component = typeof(GameObject).GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Single(m => m.Name == "AddComponent" && m.IsGenericMethodDefinition && m.GetParameters().Length == 0)
                .MakeGenericMethod(type).Invoke(root, null) ?? throw new InvalidOperationException("Cannot create MapAsset.");
            SetMemberValue(maskField, component, mask);
            SetMemberValue(FindInstanceMember(type, "minimap") ?? throw new MissingMemberException("minimap"), component, image);
            Object.DontDestroyOnLoad(root);
            _minimaps[map.Id] = (root, component);
            return component;
        }
        catch (Exception ex)
        {
            if (root != null) Object.Destroy(root);
            _log.LogWarning($"OFCM minimap unavailable for '{map.Id}': {ex.GetBaseException().Message}");
            return null;
        }
    }
}
