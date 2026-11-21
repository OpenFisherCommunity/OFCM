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
    private readonly IDisposable _subscription;
    private readonly ConcurrentQueue<ModStateSnapshot> _pendingChanged = new();
    private readonly object _gate = new();
    private ModStateSnapshot? _current;
    private bool _disposed;

    public ScopedModStateService(
        IModRpcTransport transport,
        string modId,
        IOfcmLogger logger)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _modId = modId ?? throw new ArgumentNullException(nameof(modId));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _subscription = transport.Subscribe(modId, SnapshotEventName, OnSnapshotEvent);
    }

    public long Revision
    {
        get
        {
            lock (_gate)
            {
                return _current?.Revision ?? 0;
            }
        }
    }

    public ModStateSnapshot? Current
    {
        get
        {
            lock (_gate)
            {
                return _current;
            }
        }
    }

    public event Action<ModStateSnapshot>? Changed;

    public async Task<ModStateSnapshot?> RefreshAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed)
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

        Remember(snapshot!);
        return snapshot;
    }

    public Task<ModStateUpdateResult> UpdateAsync(
        string stateJson,
        CancellationToken cancellationToken = default) =>
        UpdateAsync(stateJson, Revision, cancellationToken);

    public async Task<ModStateUpdateResult> UpdateAsync(
        string stateJson,
        long expectedRevision,
        CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            return new ModStateUpdateResult(false, Current, "state service is disposed");
        }
        if (expectedRevision < 0)
        {
            return new ModStateUpdateResult(false, Current, "expected revision cannot be negative");
        }
        if (!TryNormalizeStateObject(stateJson, out var stateElement, out var stateError))
        {
            return new ModStateUpdateResult(false, Current, stateError);
        }

        var payload = JsonSerializer.Serialize(new
        {
            expectedRevision,
            state = stateElement
        });
        var result = await _transport.CallAsync(
            _modId,
            "ofcm.state.set",
            payload,
            cancellationToken).ConfigureAwait(false);
        if (!result.Ok)
        {
            _logger.Warn($"State update failed: {result.Error ?? "unknown error"}");
            return new ModStateUpdateResult(false, Current, result.Error ?? "state update failed");
        }

        if (!TryParseSnapshot(result.ResultJson, out var snapshot, out var error))
        {
            return new ModStateUpdateResult(
                false,
                Current,
                $"state update returned an invalid snapshot: {error}");
        }

        Remember(snapshot!);
        return new ModStateUpdateResult(true, snapshot);
    }

    public void DrainMainThread()
    {
        while (!_disposed && _pendingChanged.TryDequeue(out var snapshot))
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

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _subscription.Dispose();
        while (_pendingChanged.TryDequeue(out _))
        {
        }
        Changed = null;
    }

    private void OnSnapshotEvent(ModRpcEvent value)
    {
        if (_disposed)
        {
            return;
        }
        if (!TryParseSnapshot(value.PayloadJson, out var snapshot, out var error))
        {
            _logger.Warn($"State event ignored: {error}");
            return;
        }
        Remember(snapshot!);
    }

    private void Remember(ModStateSnapshot snapshot)
    {
        lock (_gate)
        {
            if (_current is not null && snapshot.Revision <= _current.Revision)
            {
                return;
            }
            _current = snapshot;
        }
        _pendingChanged.Enqueue(snapshot);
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