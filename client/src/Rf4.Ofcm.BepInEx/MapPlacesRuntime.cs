using System.Text.Json;
using Rf4.Ofcm.Api;
using Rf4.Ofcm.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Rf4.Ofcm.BepInEx;

internal sealed partial class BepInExContentRuntime
{
    private Task<ModRpcResult>? _placeRequest;

    internal string? ActiveMapId() => CurrentMap(SceneManager.GetActiveScene())?.Id;

    private string ShowPlaces(IReadOnlyList<string> args)
    {
        var map = CurrentMap(SceneManager.GetActiveScene());
        if (map == null) return "Enter an independent OFCM map first.";
        var places = MapPlace.List(map);
#if OFCM_RF4_25034
        if (WaterStopLayout.Enabled(map) && NativeWaterTravel.StopsAvailable(map))
            places = places.Where(place => !place.Spot.HasValue).ToArray();
#endif
        if (places.Count == 0) return "No places declared on this map.";
        if (args.Count > 1)
        {
            var page = 1;
            if (args.Count > 3 || !int.TryParse(args[1], out var n) || n < 1 || n > places.Count ||
                (args.Count == 3 && (places[n - 1].Kind != "shop" || !int.TryParse(args[2], out page) || page < 1)))
                return "Usage: !ofcm places [number] [shop-page]";
            return Visit(map, places[n - 1], page - 1);
        }
        if (MapMenu != null && MapMenu.ShowPlaces(places, row => ShowTravelMessage(Visit(map, row))))
            return $"{map.DisplayName} • {places.Count} places";
        return "!ofcm places <number> — " + string.Join(", ", places.Select((p, i) => $"{i + 1} {p.Title}"));
    }

    private string Visit(MapContentDefinition map, MapPlace place, int page = 0)
    {
        if (ActiveMapId() != map.Id) return "The active map changed.";
        if (place.Spot.HasValue) return RequestMap(map, place.Spot);
        return RequestPlace(map.Id, place.Id, page);
    }

    internal string RequestPlace(string mapId, string poiId, int page)
    {
        if (ActiveMapId() != mapId) return "The active map changed.";
        if (_placeRequest != null || _arrival != null || _pendingMap != null) return "Map request in progress.";
        _placeRequest = page == 0 ? _host.Maps.InteractAsync(mapId, poiId) :
            _host.RpcTransport.CallAsync("", "ofcm.map.poi.interact",
                JsonSerializer.Serialize(new { mapId, poiId, page }), CancellationToken.None);
        return "Requesting place…";
    }

    private void TickPlaceRequest()
    {
        if (_placeRequest is not { IsCompleted: true } task) return;
        _placeRequest = null;
        try
        {
            var result = task.GetAwaiter().GetResult();
            if (!result.Ok) ShowTravelMessage($"Place unavailable: {result.Error}");
        }
        catch (Exception ex) { ShowTravelMessage($"Place unavailable: {ex.GetBaseException().Message}"); }
    }
}

public sealed partial class OfcmOverlayUi
{
    internal bool ShowPlaces(IReadOnlyList<MapPlace> places, Action<MapPlace> select)
    {
        if (_uiFailed || _confirm != null || places.Count == 0) return false;
        ClosePanel();
        return Page(0);

        bool Page(int page)
        {
            ClearMapMenu();
            var pages = (places.Count + MapsPerPage - 1) / MapsPerPage;
            _mapHeading = $"Places    {page + 1} / {pages}";
            _panelExpiresAt = Time.realtimeSinceStartup + 60f;
            try
            {
                OwnCursor();
                Refresh();
                if (_uiFailed || _panelRoot == null) { ClosePanel(); return false; }
                var start = page * MapsPerPage;
                for (var i = start; i < Math.Min(start + MapsPerPage, places.Count); i++)
                {
                    var place = places[i];
                    var kind = place.Spot is uint spot ? $"Travel • {spot}" : place.Kind;
                    var title = Truncate(place.Title.Replace('\n', ' ').Replace('\r', ' '), 35);
                    _mapButtons.Add(CreateMapButton(_panelRoot, $"{i + 1}   [{kind}]  {title}",
                        new Vector2(20, 380 - (i - start) * 58), new Vector2(680, 48),
                        () => { ClosePanel(); select(place); }));
                }
                if (page > 0) _mapButtons.Add(CreateMapButton(_panelRoot, "Previous",
                    new Vector2(20, 16), new Vector2(130, 34), () => Page(page - 1)));
                if (page + 1 < pages) _mapButtons.Add(CreateMapButton(_panelRoot, "Next",
                    new Vector2(164, 16), new Vector2(130, 34), () => Page(page + 1)));
                return true;
            }
            catch (Exception ex)
            {
                ClosePanel();
                Debug.LogWarning($"OFCM places unavailable: {ex.GetBaseException().Message}");
                return false;
            }
        }
    }
}
