using Rf4.Ofcm.Core;
using RF4.Client.FishingScene;
using UnityEngine;
using UnityEngine.InputSystem;
using Object = UnityEngine.Object;

namespace Rf4.Ofcm.BepInEx;

internal sealed partial class IslandWorld
{
    private sealed record Stop(MapPlace Place, GameObject Marker, string Caption, bool Pier);
    private List<Stop>? _stops;
    private NativeBoardingPrompt? _stopPrompt;
    internal bool StopsAvailable => _stops is { Count: >= 2 };
    private Fisher? _walker;
    private Stop? _openStop;
    private long _nextWalker;
    private bool _stopsChecked;

    private void BuildStops(OfcmOverlayUi menu)
    {
        _stops = new();
        _stopPrompt = new NativeBoardingPrompt(_log);
        _undo.Add(() => { menu.CloseStops(this); _stopPrompt.Dispose(); });
        var spawns = MapRoutes.SpotSpawns(_map);
        var sites=MapPlace.List(_map).Where(p=>p.Spot.HasValue).OrderBy(p=>p.Spot).ToArray();
        var labels=sites.Select(p=>$"{p.Spot!.Value+1:00}  {p.Title}").ToArray();
        foreach (var place in sites)
        {
            if (place.Spot is not uint id) continue;
            var spawn = spawns[id];
            var point = _map.PointsOfInterest.First(p => p.Id == spawn.PoiId);
            bool pier = point.Properties.GetValueOrDefault("waterStopKind") switch
            {
                "pier" => true,
                "station" => false,
                _ => _map.PointsOfInterest.Any(p => p.Id == "Tickets"+spawn.PoiId &&
                    p.Interaction == "boatstation")
            };
            var (x,y,z) = WaterStopLayout.Position(spawn,pier);
            var position = new Vector3(x,y,z);
            var title = $"{id+1:00}  {place.Title}";
            try
            {
                var marker = WaterStopMarker.Create(_root.transform,position,title,pier,labels);
                _undo.Add(() => WaterStopMarker.Release(marker));
                marker.transform.rotation = Quaternion.LookRotation(new Vector3(spawn.X-x,0,spawn.Z-z),Vector3.up);
                _stops.Add(new Stop(place,marker,title,pier));
            }
            catch (Exception ex) { _log($"Water stop artwork {spawn.PoiId}: {ex.GetBaseException().Message}"); }
        }
        _log($"Water stops: {_map.Id}, stations={_stops.Count}, piers={_stops.Count(s=>s.Pier)}, bus={_stops.Count(s=>!s.Pier)}, key=F.");
    }

    private bool AtStop(Stop stop)
    {
        if (!_walker || !_walker!.isActiveAndEnabled || _walker.eaacbfpjnjb != null) return false;
        if (!stop.Marker || !stop.Marker.activeInHierarchy) return false;
        var d = _walker.hakkalidinh - stop.Marker.transform.position;
        return WaterStopLayout.InReach(d.x,d.y,d.z);
    }

    internal void TickStops(bool ready, OfcmOverlayUi? menu, Action<string> say)
    {
        if (_disposed || menu == null) return;
        if (!_stopsChecked)
        {
            _stopsChecked = true;
            if (WaterStopLayout.Enabled(_map)) BuildStops(menu);
        }
        if (_stops == null || _stopPrompt == null) return;
        var keys = Keyboard.current;
        if (_openStop is { } origin)
        {
            if (!menu.OwnsStops(this)) _openStop=null;
            else if (!menu.StopInputReady) return;
            else if (!ready || Driving || !AtStop(origin) || menu.StopCancelled ||
                     keys?.escapeKey.wasPressedThisFrame == true || keys?.fKey.wasPressedThisFrame == true)
            {
                menu.CloseStops(this);
                _openStop=null;
            }
            else menu.KeepStopCursor();
            return;
        }
        bool active = ready && !Driving && Application.isFocused && keys != null &&
            !global::UICamera.inputHasFocus;
        if (!active || !menu.CanOpenStops || (Cursor.visible && (int)Cursor.lockState!=1))
        { _stopPrompt.Hide(); return; }
        if (!_walker || !_walker!.isActiveAndEnabled)
        {
            if (Environment.TickCount64 < _nextWalker) return;
            _nextWalker=Environment.TickCount64+500;
            _walker=Object.FindObjectOfType<Fisher>();
        }
        if (!_walker) { _stopPrompt.Hide(); return; }
        if (!_view || !_view!.isActiveAndEnabled) { _stopPrompt.Hide(); return; }
        var eye=_view.transform.position;
        var gaze=_view.transform.forward;
        Stop? near=null;
        foreach (var stop in _stops)
        {
            if (!AtStop(stop)) continue;
            var d=stop.Marker.transform.position-eye;
            if (WaterStopLayout.Facing(d.x,d.y,d.z,gaze.x,gaze.y,gaze.z)) { near=stop; break; }
        }
        if (near==null || _stops.Count<2) { _stopPrompt.Hide(); return; }
        if (!_stopPrompt.Show(near.Caption,near.Pier,near.Pier ? "F - 选择传送点" : "F - 选择车站或码头") || !keys!.fKey.wasPressedThisFrame ||
            keys.escapeKey.isPressed) return;
        _stopPrompt.Hide();
        var from=near.Place.Spot!.Value;
        var rows=_stops.Where(s=>s.Marker && s.Marker.activeInHierarchy).Select(s=>s.Place).ToArray();
        if (rows.Length<2) return;
        if (menu.OpenStops(this, _walker!, near.Caption, rows, from, to =>
        {
            if (!_stops.Any(s=>s.Place.Spot==to && s.Marker && s.Marker.activeInHierarchy)) return;
            if (!WaterStopLayout.CanSelect(from,to,AtStop(near),Driving,
                Application.isFocused && !global::UICamera.inputHasFocus,
                !_disposed && _openStop==near)) return;
            _openStop=null;
            menu.ShowNotification(NativeWaterTravel.MoveToStop(_map,to),4);
        }))
        {
            _openStop=near;
            _log($"Water stop menu: {_map.Id}, from={from}, destinations={rows.Length-1}.");
        }
        else say("传送菜单暂时无法打开，请稍后再试。");
    }
}

public sealed partial class OfcmOverlayUi
{
    private IslandWorld? _stopOwner;
    internal bool CanOpenStops => !_uiFailed && _mapHeading==null && _shop==null &&
        _prompt==null && _confirm==null;
    internal bool OwnsStops(IslandWorld world) => _stopOwner==world;
    internal void CloseStops(IslandWorld world) { if (OwnsStops(world)) ClosePanel(); }
    internal void KeepStopCursor()
    {
        if (_stopOwner==null || !_cursorOwned || !Application.isFocused) return;
        if (Cursor.lockState!=FreeCursor) Cursor.lockState=FreeCursor;
        if (!Cursor.visible) Cursor.visible=true;
    }

    internal bool OpenStops(IslandWorld owner, Fisher walker, string origin, MapPlace[] rows,
        uint current, Action<uint> choose)
    {
        if (!CanOpenStops) return false;
        try
        {
            ClearMapMenu();
            CaptureStopInput(walker);
            _stopOwner=owner;
            _mapHeading=$"选择目的地     当前站  {origin}\n点击站名出发     ·     Esc / F 关闭";
            _panelExpiresAt=0f; // Station lifetime follows the visit, not wall-clock time.
            OwnCursor();
            Refresh();
            if (_uiFailed || _panelRoot==null) { ClosePanel(); return false; }
            for(int i=0;i<rows.Length;i++)
            {
                var row=rows[i];
                var id=row.Spot!.Value;
                bool here=id==current;
                var label=$"{id+1:00}   {row.Title}"+(here ? "  ·  当前" : "");
                var button=CreateMapButton(_panelRoot,label,
                    new Vector2(20+(i%2)*346,350-(i/2)*69),new Vector2(334,56),
                    () => {
                        if (id==current || !OwnsStops(owner) || !StopInputReady || StopCancelled ||
                            global::UICamera.inputHasFocus || Keyboard.current?.escapeKey.wasPressedThisFrame==true) return;
                        ClosePanel();
                        choose(id);
                    });
                button.GetComponent<UnityEngine.UI.Image>().color=here
                    ? new Color(.22f,.27f,.30f,1f)
                    : new Color(.065f,.36f,.315f,1f);
                _mapButtons.Add(button);
            }
            return true;
        }
        catch(Exception ex)
        {
            ClosePanel();
            Debug.LogWarning("Water stop menu: "+ex.GetBaseException().Message);
            return false;
        }
    }
}
