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
    private readonly Dictionary<string, Texture2D> _mapPreviews = new(StringComparer.Ordinal);
    private readonly HashSet<string> _mapPreviewWarnings = new(StringComparer.Ordinal);
    private static readonly Dictionary<Type, (MemberInfo? Key, MemberInfo? Texture)> PreviewWidgetMembers = new();
    private bool _loadingMask;

    internal void ClearMapViews()
    {
        foreach (var item in _minimaps.Values)
            if (item.Root) Object.Destroy(item.Root);
        _minimaps.Clear();
        _mapPreviews.Clear();
        _mapPreviewWarnings.Clear();
    }

    internal Texture2D? LoadMapPreview(MapContentDefinition map)
    {
        if (_mapPreviews.TryGetValue(map.Id, out var cached))
        {
            if (cached != null)
            {
                return cached;
            }

            _mapPreviews.Remove(map.Id);
        }

        string? failure = null;
        var views = MapViews.ForMap(map);
        if (views.PreviewAssetId is { } previewId)
        {
            try
            {
                var preview = Texture(previewId);
                _mapPreviews[map.Id] = preview;
                return preview;
            }
            catch (Exception ex)
            {
                failure = ex.GetBaseException().Message;
            }
        }

        if (!string.IsNullOrWhiteSpace(map.ThumbnailAssetId))
        {
            try
            {
                var thumbnail = LoadPreviewTextureAsset(map.ThumbnailAssetId);
                if (thumbnail is not null)
                {
                    _mapPreviews[map.Id] = thumbnail;
                    return thumbnail;
                }

                failure ??= $"Thumbnail '{map.ThumbnailAssetId}' is not a texture.";
            }
            catch (Exception ex)
            {
                failure ??= ex.GetBaseException().Message;
            }
        }

        if (failure is not null && _mapPreviewWarnings.Add(map.Id))
        {
            _log.LogWarning($"OFCM preview unavailable for {map.Id}: {failure}");
        }

        return null;
    }

    internal void TryApplyMapPreview(object widget)
    {
        if (widget is null || _host is null)
        {
            return;
        }

        var type = widget.GetType();
        if (!PreviewWidgetMembers.TryGetValue(type, out var members))
        {
            members = (FindInstanceMember(type, OfcmGameSymbols.Map("gegnmcbngjg")), FindInstanceMember(type, OfcmGameSymbols.Map("dhjnaahddhd")));
            PreviewWidgetMembers[type] = members;
        }

        if (members.Key is null || members.Texture is null ||
            GetMemberValue(members.Key, widget) is not string key ||
            string.IsNullOrWhiteSpace(key))
        {
            return;
        }

        var map = FindMapForPreviewPath(key);
        if (map is null)
        {
            return;
        }

        var texture = LoadMapPreview(map);
        if (texture is null)
        {
            return;
        }

        // RUIAsyncTextureWidget renders a cached texture when its lookup key is empty.
        // Replace only OFCM-owned preview keys; built-in previews keep their normal path.
        SetMemberValue(members.Key, widget, null);
        SetMemberValue(members.Texture, widget, texture);
    }

    private MapContentDefinition? FindMapForPreviewPath(string key)
    {
        var path = key.Trim();
        const string previews = "Previews/";
        const string textures = "UI/textures/";
        if (path.StartsWith(previews, StringComparison.OrdinalIgnoreCase))
        {
            path = path[previews.Length..];
        }
        else if (path.StartsWith(textures, StringComparison.OrdinalIgnoreCase))
        {
            path = path[textures.Length..];
        }
        else
        {
            return null;
        }

        var map = MapRoutes.Find(_host!.Content.Maps, path);
        if (map is not null)
        {
            return map;
        }

        return path.EndsWith("_0", StringComparison.Ordinal) && path.Length > 2
            ? MapRoutes.Find(_host.Content.Maps, path[..^2])
            : null;
    }

    private Texture2D? LoadPreviewTextureAsset(string assetId)
    {
        var loaded = LoadAsset(assetId);
        if (loaded is null || loaded is UnityEngine.Object unity && unity == null)
        {
            return null;
        }

        if (loaded is Texture2D direct)
        {
            return direct;
        }

        if (loaded is not Il2CppObjectBase native)
        {
            return null;
        }

        if (native.TryCast<Texture2D>() is { } texture)
        {
            return texture;
        }

        if (native.TryCast<Sprite>() is { } sprite)
        {
            return sprite.texture;
        }

        if (native.TryCast<GameObject>() is { } prefab && prefab != null &&
            FindType("RF4.Client.Assets.PaperMapAsset") is { } paperMapType &&
            GetComponent(prefab, paperMapType) is { } paperMap &&
            FindInstanceMember(paperMapType, "texturePapermap") is { } property &&
            GetMemberValue(property, paperMap) is Il2CppObjectBase paperTexture)
        {
            return paperTexture.TryCast<Texture2D>();
        }

        return null;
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
