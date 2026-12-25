using Rf4.Ofcm.Api;
using Rf4.Ofcm.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Rf4.Ofcm.BepInEx;

internal sealed partial class BepInExContentRuntime
{
    private MapArrival? _arrival;
    private long _nextArrivalCheck;

    internal void CancelArrival() => _arrival = null;

    internal bool BeginArrival(MapContentDefinition map, uint? spot)
    {
        if (_arrival?.Map.Id == map.Id)
        {
            _arrival.BindSpot(spot);
            return true;
        }
        CancelArrival();
        if (!_assetService.TryResolveMapScene(map, out var path)) return false;
        _arrival = new MapArrival(map, path, spot, Environment.TickCount64);
        _nextArrivalCheck = 0;
        return true;
    }

    private void TickArrival()
    {
        if (_arrival is not { } arrival) return;
        var now = Environment.TickCount64;
        if (now < _nextArrivalCheck) return;
        _nextArrivalCheck = now + 200;
        try
        {
            var active = SceneManager.GetActiveScene();
            var target = SceneManager.GetSceneByName(arrival.Path);
            if (!target.IsValid())
            {
                // Some interop builds omit Scene.path. Do not use a short name
                // shared by two independent scene files or by a built-in level.
                var name = Path.GetFileNameWithoutExtension(arrival.Path);
                target = SceneManager.GetSceneByName(name);
                if (target.IsValid() && _host.Content.Maps.Any(other => other.Id != arrival.Map.Id &&
                    (string.Equals(other.SceneName, name, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(Path.GetFileNameWithoutExtension(MapRoutes.Normalize(other.SceneAssetPath)),
                        name, StringComparison.OrdinalIgnoreCase))))
                    throw new InvalidDataException($"Ambiguous loaded scene name '{name}'.");
            }
            var present = target.IsValid();
            if (present && target.buildIndex >= 0)
                throw new InvalidDataException($"Built-in scene conflicts with '{arrival.Path}'.");
            int? handle = present && target.isLoaded && SceneHandleCompat.Get(target) == SceneHandleCompat.Get(active)
                ? SceneHandleCompat.Get(active) : null;
            switch (arrival.Advance(now, present, handle))
            {
                case ArrivalStep.Wait:
                    return;
                case ArrivalStep.Load:
                    if (!_assetService.TryLoadMapScene(arrival.Map))
                        throw new InvalidOperationException("Scene load failed.");
                    return;
                case ArrivalStep.Place:
                    if (!TryPlacePlayer(SceneHandleCompat.Get(active), arrival.Spawn!)) return;
                    _log.LogInfo($"OFCM map arrival: {arrival.Map.Id} -> {arrival.Spawn!.PoiId}.");
                    break;
                case ArrivalStep.TimedOut:
                    throw new TimeoutException("Scene or player did not become ready.");
                case ArrivalStep.Cancelled:
                    _log.LogInfo($"OFCM map arrival cancelled after a scene change: {arrival.Map.Id}.");
                    break;
            }
        }
        catch (Exception ex)
        {
            _log.LogWarning($"OFCM arrival failed for {arrival.Map.Id}: {ex.GetBaseException().Message}");
            ShowTravelMessage($"Could not finish travel to {arrival.Map.DisplayName}. Check the OFCM log.");
        }
        CancelArrival();
    }

    private bool TryPlacePlayer(int handle, MapSpawn spawn)
    {
        var interop = _host.GameInterop;
        var players = interop.FindObjects("RF4.Client.FishingScene.Fisher")
            .Where(player => interop.GetMember(player, "gameObject") is GameObject obj &&
                obj && SceneHandleCompat.Get(obj.scene) == handle && interop.GetMember(player, "isActiveAndEnabled") is true)
            .Take(2).ToArray();
        if (players.Length != 1) return false;
        // Use the same placement call as the map sample. A failed invocation is
        // terminal: retrying after a partial write could move the player twice.
        if (!interop.TryInvoke(players[0], "oaihfdcbafc", out _,
            new Vector3(spawn.X, spawn.Y, spawn.Z), new Vector3(0, spawn.Yaw, 0)))
            throw new InvalidOperationException($"Player placement unavailable for '{spawn.PoiId}'.");
        return true;
    }
}
