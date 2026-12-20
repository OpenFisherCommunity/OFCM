using Il2CppInterop.Runtime.InteropTypes;
using Rf4.Ofcm.Api;
using Rf4.Ofcm.Core;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Rf4.Ofcm.BepInEx;

public sealed partial class OfcmOverlayUi
{
    private const int MapsPerPage = 6;
    private string? _mapHeading;
    private readonly List<GameObject> _mapButtons = new();
    private readonly OverlayPageActions _mapActions = new();

    private GameObject CreateMapButton(GameObject panel, string label, Vector2 position, Vector2 size,
        Action action, Object? icon = null) =>
        CreateActionButton(panel, label, position, size, _mapActions.Bind(action), icon);

    internal bool ShowMaps(IReadOnlyList<MapContentDefinition> maps, Action<MapContentDefinition> select,
        Func<MapContentDefinition, Object?> thumbnail, Func<MapContentDefinition, Texture2D?> preview)
    {
        if (_uiFailed || _confirm != null || maps.Count == 0) return false;
        ClosePanel();
        return ShowPage(0);

        bool ShowPage(int page)
        {
            ClearMapMenu();
            var pages = (maps.Count + MapsPerPage - 1) / MapsPerPage;
            _mapHeading = $"OFCM Maps    {page + 1} / {pages}";
            _panelExpiresAt = Time.realtimeSinceStartup + 60f;
            try
            {
                OwnCursor();
                Refresh();
                if (_uiFailed || _panelRoot == null)
                {
                    ClosePanel();
                    return false;
                }

                var start = page * MapsPerPage;
                for (var i = start; i < Math.Min(start + MapsPerPage, maps.Count); i++)
                {
                    var map = maps[i];
                    var mode = MapRoutes.UsesServerTravel(map) ? "Server" : "Local";
                    var title = Truncate(map.DisplayName.Replace('\n', ' ').Replace('\r', ' '), 25);
                    var key = Truncate(map.MapKey.Replace('\n', ' ').Replace('\r', ' '), 30);
                    _mapButtons.Add(CreateMapButton(_panelRoot, $"[{mode}]  {title}  ({key})",
                        new Vector2(20f, 380f - (i - start) * 58f), new Vector2(680f, 48f),
                        () =>
                        {
                            if (preview(map) is { } texture)
                                ShowPreview(map, texture, () => ShowPage(page), () => select(map));
                            else
                            {
                                ClosePanel();
                                select(map);
                            }
                        }, thumbnail(map)));
                }
                if (page > 0)
                    _mapButtons.Add(CreateMapButton(_panelRoot, "Previous", new Vector2(20f, 16f),
                        new Vector2(130f, 34f), () => ShowPage(page - 1)));
                if (page + 1 < pages)
                    _mapButtons.Add(CreateMapButton(_panelRoot, "Next", new Vector2(164f, 16f),
                        new Vector2(130f, 34f), () => ShowPage(page + 1)));
                return true;
            }
            catch (Exception ex)
            {
                ClosePanel();
                Debug.LogWarning($"OFCM map menu unavailable: {ex.GetBaseException().Message}");
                return false;
            }
        }
    }

    private void ShowPreview(MapContentDefinition map, Texture2D texture, Action back, Action select)
    {
        ClearMapMenu();
        _mapHeading = Truncate(map.DisplayName.Replace('<', '‹').Replace('\n', ' ').Replace('\r', ' '), 28);
        _panelExpiresAt = Time.realtimeSinceStartup + 60f;
        try
        {
            Refresh();
            if (_uiFailed || _panelRoot == null) { ClosePanel(); return; }
            var picture = new GameObject("MapPreview");
            _mapButtons.Add(picture);
            var rect = picture.AddComponent<RectTransform>();
            rect.SetParent(_panelRoot.transform, false);
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = new Vector2(0f, 5f);
            var ratio = Math.Min(670f / Math.Max(1, texture.width), 365f / Math.Max(1, texture.height));
            rect.sizeDelta = new Vector2(texture.width * ratio, texture.height * ratio);
            picture.AddComponent<CanvasRenderer>();
            var image = picture.AddComponent<RawImage>();
            image.raycastTarget = false;
            image.texture = texture;
            _mapButtons.Add(CreateMapButton(_panelRoot, "Back", new Vector2(20, 16), new Vector2(130, 34), back));
            _mapButtons.Add(CreateMapButton(_panelRoot, MapRoutes.UsesServerTravel(map) ? "Travel" : "Load scene",
                new Vector2(164, 16), new Vector2(160, 34), () => { ClosePanel(); select(); }));
        }
        catch (Exception ex)
        {
            ClosePanel();
            Debug.LogWarning($"OFCM preview unavailable: {ex.GetBaseException().Message}");
            ShowNotification($"Preview unavailable. Use !map {map.MapKey}", 6);
        }
    }

    private void ClearMapMenu()
    {
#if OFCM_RF4_25034
        if (_stopOwner != null) ReleaseStopInput();
        _stopOwner = null;
#endif
        _mapActions.Clear();
        _mapHeading = null;
        foreach (var button in _mapButtons)
        {
            button.SetActive(false);
            Destroy(button);
        }
        _mapButtons.Clear();
    }
}

internal sealed partial class BepInExAssetService
{
    internal Object? LoadMapThumbnail(MapContentDefinition map)
    {
        if (string.IsNullOrWhiteSpace(map.ThumbnailAssetId)) return null;
        try
        {
            var asset = LoadAsset(map.ThumbnailAssetId);
            if (asset is not Il2CppObjectBase value) return null;
            if (value.TryCast<GameObject>() is { } prefab &&
                FindType("RF4.Client.Assets.PaperMapAsset") is { } paperType &&
                GetComponent(prefab, paperType) is { } paper &&
                FindInstanceMember(paperType, "texturePapermap") is { } property &&
                GetMemberValue(property, paper) is Il2CppObjectBase texture)
                value = texture;
            if (value.TryCast<Sprite>() is { } sprite) return sprite;
            if (value.TryCast<Texture2D>() is { } image) return image;
            _log.LogWarning($"OFCM map '{map.Id}' has no usable thumbnail at '{map.ThumbnailAssetId}'.");
        }
        catch (Exception ex)
        {
            _log.LogWarning($"OFCM map '{map.Id}' thumbnail unavailable: {ex.GetBaseException().Message}");
        }
        return null;
    }
}
