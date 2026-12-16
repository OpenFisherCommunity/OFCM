using System.Collections.Concurrent;
using System.Text.Json;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

public sealed class ScopedModStateService : IModStateService, IDisposable
{
    private const string SnapshotEventName = "ofcm.state.snapshot";
    private readonly IModRpcTransport _transport;
    private readonly string _modId;
    private readonly IOfcmLogger _logger;
    private readonly object _gate = new();
    private volatile StateSession? _session;
    private volatile bool _disposed;

    // Revisions are per player and mod, not per lifetime of the loaded assembly.
    private sealed class StateSession
    {
        public volatile ModStateSnapshot? Current;
        public readonly ConcurrentQueue<ModStateSnapshot> Changes = new();
        public IDisposable? Subscription;
    }

    public ScopedModStateService(
        IModRpcTransport transport,
        string modId,
        IOfcmLogger logger)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _modId = modId ?? throw new ArgumentNullException(nameof(modId));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        StartSession();
    }

    public long Revision => Current?.Revision ?? 0;
    public ModStateSnapshot? Current => _session?.Current;

    public event Action<ModStateSnapshot>? Changed;

    public async Task<ModStateSnapshot?> RefreshAsync(CancellationToken cancellationToken = default)
    {
        var session = _session;
        if (session is null)
        {
            return null;
        }

        var result = await _transport.CallAsync(
            _modId,
            "ofcm.state.get",
            "{}",
            cancellationToken).ConfigureAwait(false);
        if (!result.Ok)
        {
            _logger.Warn($"State refresh failed: {result.Error ?? "unknown error"}");
            return null;
        }

        if (!TryParseSnapshot(result.ResultJson, out var snapshot, out var error))
        {
            _logger.Warn($"State refresh returned an invalid snapshot: {error}");
            return null;
        }

        return Remember(session, snapshot!) ? snapshot : null;
    }

    public Task<ModStateUpdateResult> UpdateAsync(
        string stateJson,
        CancellationToken cancellationToken = default) =>
        UpdateCoreAsync(_session, stateJson, null, cancellationToken);

    public Task<ModStateUpdateResult> UpdateAsync(
        string stateJson,
        long expectedRevision,
        CancellationToken cancellationToken = default) =>
        UpdateCoreAsync(_session, stateJson, expectedRevision, cancellationToken);

    private async Task<ModStateUpdateResult> UpdateCoreAsync(
        StateSession? session,
        string stateJson,
        long? expectedRevision,
        CancellationToken cancellationToken)
    {
        if (session is null)
        {
            return new ModStateUpdateResult(false, null,
                _disposed ? "state service is disposed" : "state session has ended");
        }
        expectedRevision ??= session.Current?.Revision ?? 0;
        ModStateUpdateResult Failure(string? message) =>
            session == _session
                ? new ModStateUpdateResult(false, session.Current, message)
                : new ModStateUpdateResult(false, null, "state session changed");

        if (expectedRevision < 0)
        {
            return Failure("expected revision cannot be negative");
        }
        if (!TryNormalizeStateObject(stateJson, out var stateElement, out var stateError))
        {
            return Failure(stateError);
        }

        var payload = JsonSerializer.Serialize(new
        {
            expectedRevision,
            state = stateElement
        });
        if (session != _session)
        {
            return Failure("state session changed");
        }

        var result = await _transport.CallAsync(
            _modId,
            "ofcm.state.set",
            payload,
            cancellationToken).ConfigureAwait(false);
        if (!result.Ok)
        {
            _logger.Warn($"State update failed: {result.Error ?? "unknown error"}");
            return Failure(result.Error ?? "state update failed");
        }

        if (!TryParseSnapshot(result.ResultJson, out var snapshot, out var error))
        {
            return Failure($"state update returned an invalid snapshot: {error}");
        }

        return Remember(session, snapshot!)
            ? new ModStateUpdateResult(true, snapshot)
            : new ModStateUpdateResult(false, null, "state session changed");
    }

    public void DrainMainThread()
    {
        var session = _session;
        while (session is not null && session == _session && session.Changes.TryDequeue(out var snapshot))
        {
            try
            {
                Changed?.Invoke(snapshot);
            }
            catch (Exception exception)
            {
                _logger.Error("State Changed handler failed.", exception);
            }
        }
    }

    internal void StartSession()
    {
        StateSession session;
        lock (_gate)
        {
            if (_disposed || _session is not null)
            {
                return;
            }
            session = new StateSession();
            _session = session;
        }

        // A provider can deliver a snapshot synchronously from Subscribe.
        try
        {
            var subscription = _transport.Subscribe(
                _modId, SnapshotEventName, value => OnSnapshotEvent(session, value));
            lock (_gate)
            {
                if (_session == session)
                {
                    session.Subscription = subscription;
                    return;
                }
            }
            subscription.Dispose();
        }
        catch (Exception exception)
        {
            _logger.Error("State subscription failed; explicit refresh remains available.", exception);
        }
    }

    internal void EndSession()
    {
        StateSession? previous;
        lock (_gate)
        {
            previous = _session;
            _session = null;
        }
        try
        {
            previous?.Subscription?.Dispose();
        }
        catch (Exception exception)
        {
            _logger.Error("State unsubscribe failed.", exception);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
        }
        EndSession();
        Changed = null;
    }

    private void OnSnapshotEvent(StateSession session, ModRpcEvent value)
    {
        if (session != _session)
        {
            return;
        }
        if (!TryParseSnapshot(value.PayloadJson, out var snapshot, out var error))
        {
            _logger.Warn($"State event ignored: {error}");
            return;
        }
        Remember(session, snapshot!);
    }

    private bool Remember(StateSession session, ModStateSnapshot snapshot)
    {
        lock (_gate)
        {
            if (session != _session)
            {
                return false;
            }
            if (session.Current is null || snapshot.Revision > session.Current.Revision)
            {
                session.Current = snapshot;
                session.Changes.Enqueue(snapshot);
            }
            return true;
        }
    }

    private bool TryParseSnapshot(
        string json,
        out ModStateSnapshot? snapshot,
        out string? error)
    {
        snapshot = null;
        error = null;
        try
        {
            using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                error = "snapshot must be an object";
                return false;
            }

            var modId = ReadString(root, "modId");
            if (string.IsNullOrWhiteSpace(modId))
            {
                modId = _modId;
            }
            if (!string.Equals(modId, _modId, StringComparison.Ordinal))
            {
                error = $"snapshot mod mismatch: {modId}";
                return false;
            }
            if (!root.TryGetProperty("revision", out var revisionValue) ||
                revisionValue.ValueKind != JsonValueKind.Number ||
                !revisionValue.TryGetInt64(out var revision) ||
                revision < 0)
            {
                error = "snapshot revision cannot be negative";
                return false;
            }
            if (!root.TryGetProperty("state", out var state) ||
                state.ValueKind != JsonValueKind.Object)
            {
                error = "snapshot state must be an object";
                return false;
            }

            var updatedAt = root.TryGetProperty("updatedAt", out var updatedValue) &&
                            updatedValue.ValueKind == JsonValueKind.Number &&
                            updatedValue.TryGetInt64(out var epoch)
                ? DateTimeOffset.FromUnixTimeSeconds(epoch)
                : DateTimeOffset.UtcNow;
            snapshot = new ModStateSnapshot(modId, revision, state.GetRawText(), updatedAt);
            return true;
        }
        catch (Exception exception) when (exception is JsonException or ArgumentOutOfRangeException)
        {
            error = exception.Message;
            return false;
        }
    }

    private static bool TryNormalizeStateObject(
        string stateJson,
        out JsonElement state,
        out string? error)
    {
        state = default;
        error = null;
        try
        {
            using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(stateJson) ? "{}" : stateJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                error = "state must be a JSON object";
                return false;
            }
            state = document.RootElement.Clone();
            return true;
        }
        catch (JsonException exception)
        {
            error = $"invalid state JSON: {exception.Message}";
            return false;
        }
    }

    private static string ReadString(JsonElement root, string propertyName) =>
        root.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()?.Trim() ?? string.Empty
            : string.Empty;
}