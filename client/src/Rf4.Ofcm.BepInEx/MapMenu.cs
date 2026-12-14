using Il2CppInterop.Runtime.InteropTypes;
using Rf4.Ofcm.Api;
using Rf4.Ofcm.Core;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Rf4.Ofcm.BepInEx;

public sealed partial class OfcmOverlayUi
{
    private const int MapsPerPage = 6;
    private string? _mapHeading;
    private readonly List<GameObject> _mapButtons = new();

    internal bool ShowMaps(IReadOnlyList<MapContentDefinition> maps, Action<MapContentDefinition> select,
        Func<MapContentDefinition, Object?> thumbnail)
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
                    _mapButtons.Add(CreateActionButton(_panelRoot, $"[{mode}]  {title}  ({key})",
                        new Vector2(20f, 380f - (i - start) * 58f), new Vector2(680f, 48f),
                        () =>
                        {
                            ClosePanel();
                            select(map);
                        }, thumbnail(map)));
                }
                if (page > 0)
                    _mapButtons.Add(CreateActionButton(_panelRoot, "Previous", new Vector2(20f, 16f),
                        new Vector2(130f, 34f), () => ShowPage(page - 1)));
                if (page + 1 < pages)
                    _mapButtons.Add(CreateActionButton(_panelRoot, "Next", new Vector2(164f, 16f),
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

    private void ClearMapMenu()
    {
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
