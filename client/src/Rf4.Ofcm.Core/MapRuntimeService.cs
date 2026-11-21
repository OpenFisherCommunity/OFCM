using System.Text.Json;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

internal sealed class MapRuntimeService : IMapRuntimeService, IDisposable
{
    private sealed class Registration
    {
        public Registration(string ownerModId, string? target, Action<MapSceneReadyContext> handler)
        {
            OwnerModId = ownerModId;
            Target = string.IsNullOrWhiteSpace(target) ? null : target.Trim();
            Handler = handler;
        }

        public string OwnerModId { get; }
        public string? Target { get; }
        public Action<MapSceneReadyContext> Handler { get; }
    }

    private readonly object _gate = new();
    private readonly ContentRegistry _content;
    private readonly IOfcmLogger _logger;
    private readonly IModRpcTransport _rpcTransport;
    private readonly List<Registration> _registrations = new();
    private readonly IDisposable _sceneSubscription;
    private bool _disposed;

    public MapRuntimeService(
        ContentRegistry content,
        GameEventBus events,
        IOfcmLogger logger,
        IModRpcTransport rpcTransport)
    {
        _content = content;
        _logger = logger;
        _rpcTransport = rpcTransport;
        _sceneSubscription = events.Subscribe<SceneChangedEvent>(OnSceneChanged);
    }

    public IReadOnlyList<MapPointOfInterestDefinition> GetPointsOfInterest(string mapIdOrKey)
    {
        var map = FindMap(mapIdOrKey);
        return map?.PointsOfInterest ?? Array.Empty<MapPointOfInterestDefinition>();
    }

    public IDisposable RegisterSceneReadyHandler(string? mapIdOrKey, Action<MapSceneReadyContext> handler) =>
        Register("ofcm.host", mapIdOrKey, handler);

    public Task<ModRpcResult> TeleportAsync(string mapIdOrKey, CancellationToken cancellationToken = default) =>
        TeleportAsAsync(string.Empty, mapIdOrKey, cancellationToken);

    public Task<ModRpcResult> InteractAsync(
        string mapIdOrKey,
        string pointOfInterestId,
        CancellationToken cancellationToken = default) =>
        InteractAsAsync(string.Empty, mapIdOrKey, pointOfInterestId, cancellationToken);

    internal Task<ModRpcResult> TeleportAsAsync(
        string modId,
        string mapIdOrKey,
        CancellationToken cancellationToken)
    {
        var map = FindMap(mapIdOrKey);
        if (map is null)
        {
            return Task.FromResult(new ModRpcResult(false, "{}", $"Map not found: {mapIdOrKey}"));
        }
        var payload = JsonSerializer.Serialize(new { mapId = map.Id });
        return _rpcTransport.CallAsync(modId, "ofcm.map.teleport", payload, cancellationToken);
    }

    internal Task<ModRpcResult> InteractAsAsync(
        string modId,
        string mapIdOrKey,
        string pointOfInterestId,
        CancellationToken cancellationToken)
    {
        var map = FindMap(mapIdOrKey);
        if (map is null)
        {
            return Task.FromResult(new ModRpcResult(false, "{}", $"Map not found: {mapIdOrKey}"));
        }
        var point = map.PointsOfInterest.FirstOrDefault(candidate =>
            string.Equals(candidate.Id, pointOfInterestId, StringComparison.OrdinalIgnoreCase));
        if (point is null)
        {
            return Task.FromResult(new ModRpcResult(false, "{}", $"POI not found: {pointOfInterestId}"));
        }
        var payload = JsonSerializer.Serialize(new { mapId = map.Id, poiId = point.Id });
        return _rpcTransport.CallAsync(modId, "ofcm.map.poi.interact", payload, cancellationToken);
    }

    public IDisposable Register(string ownerModId, string? mapIdOrKey, Action<MapSceneReadyContext> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        var registration = new Registration(ownerModId, mapIdOrKey, handler);
        lock (_gate)
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(MapRuntimeService));
            }
            _registrations.Add(registration);
        }
        return new Subscription(() => Remove(registration));
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            _registrations.Clear();
        }
        _sceneSubscription.Dispose();
    }

    private void OnSceneChanged(SceneChangedEvent gameEvent)
    {
        var scene = gameEvent.Scene;
        var matches = _content.Maps
            .Where(map => SceneMatches(map, scene))
            .ToList();
        if (matches.Count == 0)
        {
            return;
        }

        Registration[] handlers;
        lock (_gate)
        {
            handlers = _registrations.ToArray();
        }

        foreach (var map in matches)
        {
            var context = new MapSceneReadyContext(map, scene, map.PointsOfInterest);
            foreach (var registration in handlers)
            {
                if (!TargetMatches(registration.Target, map))
                {
                    continue;
                }
                try
                {
                    registration.Handler(context);
                }
                catch (Exception exception)
                {
                    _logger.Error(
                        $"[{registration.OwnerModId}] Map scene-ready handler failed for {map.Id}.",
                        exception);
                }
            }
        }
    }

    private MapContentDefinition? FindMap(string mapIdOrKey)
    {
        if (string.IsNullOrWhiteSpace(mapIdOrKey))
        {
            return null;
        }
        return _content.Maps.FirstOrDefault(map => TargetMatches(mapIdOrKey, map));
    }

    private static bool TargetMatches(string? target, MapContentDefinition map)
    {
        if (string.IsNullOrWhiteSpace(target))
        {
            return true;
        }
        return string.Equals(target, map.Id, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(target, map.MapKey, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(target, map.SceneName, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(target, map.ServerLocationKey, StringComparison.OrdinalIgnoreCase);
    }

    private static bool SceneMatches(MapContentDefinition map, SceneSnapshot scene) =>
        string.Equals(map.SceneName, scene.Name, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(map.MapKey, scene.Name, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(map.Id, scene.Name, StringComparison.OrdinalIgnoreCase) ||
        (!string.IsNullOrWhiteSpace(map.SceneAssetPath) &&
         string.Equals(map.SceneAssetPath, scene.Path, StringComparison.OrdinalIgnoreCase));

    private void Remove(Registration registration)
    {
        lock (_gate)
        {
            _registrations.Remove(registration);
        }
    }

    private sealed class Subscription : IDisposable
    {
        private Action? _dispose;
        public Subscription(Action dispose) => _dispose = dispose;
        public void Dispose() => Interlocked.Exchange(ref _dispose, null)?.Invoke();
    }
}

internal sealed class ScopedMapRuntimeService : IMapRuntimeService, IDisposable
{
    private readonly MapRuntimeService _inner;
    private readonly string _ownerModId;
    private readonly object _gate = new();
    private readonly List<IDisposable> _subscriptions = new();
    private bool _disposed;

    public ScopedMapRuntimeService(MapRuntimeService inner, string ownerModId)
    {
        _inner = inner;
        _ownerModId = ownerModId;
    }

    public IReadOnlyList<MapPointOfInterestDefinition> GetPointsOfInterest(string mapIdOrKey) =>
        _inner.GetPointsOfInterest(mapIdOrKey);

    public IDisposable RegisterSceneReadyHandler(string? mapIdOrKey, Action<MapSceneReadyContext> handler)
    {
        var subscription = _inner.Register(_ownerModId, mapIdOrKey, handler);
        lock (_gate)
        {
            if (_disposed)
            {
                subscription.Dispose();
                throw new ObjectDisposedException(nameof(ScopedMapRuntimeService));
            }
            _subscriptions.Add(subscription);
        }
        return subscription;
    }

    public Task<ModRpcResult> TeleportAsync(string mapIdOrKey, CancellationToken cancellationToken = default) =>
        _inner.TeleportAsAsync(_ownerModId, mapIdOrKey, cancellationToken);

    public Task<ModRpcResult> InteractAsync(
        string mapIdOrKey,
        string pointOfInterestId,
        CancellationToken cancellationToken = default) =>
        _inner.InteractAsAsync(_ownerModId, mapIdOrKey, pointOfInterestId, cancellationToken);

    public void Dispose()
    {
        IDisposable[] subscriptions;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            subscriptions = _subscriptions.ToArray();
            _subscriptions.Clear();
        }
        foreach (var subscription in subscriptions)
        {
            subscription.Dispose();
        }
    }
}

