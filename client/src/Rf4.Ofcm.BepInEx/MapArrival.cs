using Rf4.Ofcm.Api;
using Rf4.Ofcm.Core;

namespace Rf4.Ofcm.BepInEx;

internal enum ArrivalStep { Wait, Load, Place, Complete, Cancelled, TimedOut }

// One main-thread arrival per player. Native travel and SSE can arrive in either order.
internal sealed class MapArrival
{
    internal static bool MatchesRequest(MapContentDefinition? pending, uint? requestedSpot,
        MapContentDefinition target, uint? confirmedSpot) =>
        pending is null || (pending.Id == target.Id && (!requestedSpot.HasValue || requestedSpot == confirmedSpot));

    private readonly long _start;
    private bool _loading;
    private int? _activeHandle;
    private long _activeSince;

    public MapArrival(MapContentDefinition map, string path, uint? spot, long now)
    {
        Map = map;
        Path = path;
        _start = now;
        BindSpot(spot);
    }

    public MapContentDefinition Map { get; }
    public string Path { get; }
    public MapSpawn? Spawn { get; private set; }

    public void BindSpot(uint? spot) =>
        Spawn = spot is uint id && MapRoutes.SpotSpawns(Map).TryGetValue(id, out var spawn) ? spawn : null;

    public ArrivalStep Advance(long now, bool targetPresent, int? activeHandle)
    {
        if (now - _start >= 90000) return ArrivalStep.TimedOut;
        if (_activeHandle != null && _activeHandle != activeHandle) return ArrivalStep.Cancelled;
        if (activeHandle is int handle)
        {
            if (Spawn == null) return ArrivalStep.Complete;
            if (_activeHandle == null)
            {
                _activeHandle = handle;
                _activeSince = now;
            }
            if (now - _activeSince >= 15000) return ArrivalStep.TimedOut;
            return now - _activeSince >= 1000 ? ArrivalStep.Place : ArrivalStep.Wait;
        }

        // Allow the game's own travel response to start first. Once either path has
        // started, a delayed activation must never result in a second LoadSceneAsync.
        if (targetPresent) _loading = true;
        if (_loading || now - _start < 1500) return ArrivalStep.Wait;
        _loading = true;
        return ArrivalStep.Load;
    }
}
