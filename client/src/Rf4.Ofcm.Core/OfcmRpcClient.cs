using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

public sealed class OfcmRpcClient : IModRpcTransport, IDisposable
{
    private sealed class RpcRequestDto
    {
        [JsonPropertyName("apiVersion")] public string ApiVersion { get; init; } = "ofcm.v1";
        [JsonPropertyName("requestId")] public string RequestId { get; init; } = string.Empty;
        [JsonPropertyName("modId")] public string ModId { get; init; } = string.Empty;
        [JsonPropertyName("method")] public string Method { get; init; } = string.Empty;
        [JsonPropertyName("payload")] public JsonElement Payload { get; init; }
    }

    private sealed class RpcResponseDto
    {
        [JsonPropertyName("ok")] public bool Ok { get; init; }
        [JsonPropertyName("result")] public JsonElement Result { get; init; }
        [JsonPropertyName("error")] public string? Error { get; init; }
    }

    private sealed class EventSubscription : IDisposable
    {
        private readonly OfcmRpcClient _owner;
        private readonly string _modId;
        private readonly string _eventName;
        private readonly Action<ModRpcEvent> _handler;
        private int _disposed;

        public EventSubscription(OfcmRpcClient owner, string modId, string eventName, Action<ModRpcEvent> handler)
        {
            _owner = owner;
            _modId = modId;
            _eventName = eventName;
            _handler = handler;
        }

        public bool Matches(string modId, string eventName) =>
            (string.IsNullOrEmpty(_modId) || string.Equals(_modId, modId, StringComparison.Ordinal)) &&
            (string.IsNullOrWhiteSpace(_eventName) ||
             string.Equals(_eventName, eventName, StringComparison.Ordinal));

        public void Invoke(ModRpcEvent value)
        {
            if (Volatile.Read(ref _disposed) == 0)
            {
                _handler(value);
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                _owner.Remove(this);
            }
        }
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly Uri _rpcEndpoint;
    private readonly Uri _eventsEndpoint;
    private readonly Func<string?> _tokenProvider;
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private readonly Action<string>? _onError;
    private readonly Action<string>? _onInfo;
    private readonly object _gate = new();
    private readonly List<EventSubscription> _subscriptions = new();
    private CancellationTokenSource? _streamCts;
    private Task? _streamTask;
    private bool _disposed;

    public OfcmRpcClient(
        Uri handshakeEndpoint,
        Func<string?> tokenProvider,
        HttpClient? httpClient = null,
        Action<string>? onError = null,
        Action<string>? onInfo = null)
    {
        ArgumentNullException.ThrowIfNull(handshakeEndpoint);
        ArgumentNullException.ThrowIfNull(tokenProvider);
        var authority = handshakeEndpoint.GetLeftPart(UriPartial.Authority);
        _rpcEndpoint = new Uri(authority + "/ofcm/v1/rpc");
        _eventsEndpoint = new Uri(authority + "/ofcm/v1/events");
        _tokenProvider = tokenProvider;
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        _ownsHttp = httpClient is null;
        _onError = onError;
        _onInfo = onInfo;
    }

    public async Task<ModRpcResult> CallAsync(
        string modId,
        string method,
        string payloadJson,
        CancellationToken cancellationToken)
    {
        if (_disposed)
        {
            return new ModRpcResult(false, "{}", "OFCM RPC client is disposed.");
        }
        var token = _tokenProvider();
        if (string.IsNullOrWhiteSpace(token))
        {
            return new ModRpcResult(false, "{}", "OFCM auth token is not available yet.");
        }

        JsonElement payload;
        try
        {
            using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(payloadJson) ? "{}" : payloadJson);
            payload = document.RootElement.Clone();
        }
        catch (JsonException exception)
        {
            return new ModRpcResult(false, "{}", $"Invalid RPC payload: {exception.Message}");
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, _rpcEndpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Trim());
        request.Headers.UserAgent.ParseAdd($"OFCM/{OfcmApi.CurrentVersion}");
        request.Content = new StringContent(
            JsonSerializer.Serialize(new RpcRequestDto
            {
                RequestId = Guid.NewGuid().ToString("N"),
                ModId = modId,
                Method = method,
                Payload = payload
            }, JsonOptions),
            Encoding.UTF8,
            "application/json");

        try
        {
            using var response = await _http.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var statusCode = (int)response.StatusCode;
            var retryAfter = ReadRetryAfter(response);
            if (string.IsNullOrWhiteSpace(body))
            {
                return new ModRpcResult(
                    false,
                    "{}",
                    $"OFCM RPC returned HTTP {statusCode}.",
                    statusCode,
                    retryAfter);
            }
            var parsed = JsonSerializer.Deserialize<RpcResponseDto>(body, JsonOptions);
            if (parsed is null)
            {
                return new ModRpcResult(
                    false,
                    "{}",
                    "OFCM RPC returned an empty response.",
                    statusCode,
                    retryAfter);
            }
            return new ModRpcResult(
                parsed.Ok,
                parsed.Result.ValueKind == JsonValueKind.Undefined ? "{}" : parsed.Result.GetRawText(),
                parsed.Error,
                statusCode,
                retryAfter);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _onError?.Invoke($"OFCM RPC call failed: {exception.Message}");
            return new ModRpcResult(false, "{}", exception.Message);
        }
    }

    private static TimeSpan? ReadRetryAfter(HttpResponseMessage response)
    {
        var value = response.Headers.RetryAfter;
        if (value?.Delta is { } delta)
        {
            return delta < TimeSpan.Zero ? TimeSpan.Zero : delta;
        }
        if (value?.Date is { } date)
        {
            var delay = date - DateTimeOffset.UtcNow;
            return delay < TimeSpan.Zero ? TimeSpan.Zero : delay;
        }
        return null;
    }

    public IDisposable Subscribe(string modId, string eventName, Action<ModRpcEvent> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        var subscription = new EventSubscription(this, modId, eventName, handler);
        lock (_gate)
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(OfcmRpcClient));
            }
            _subscriptions.Add(subscription);
            if (_streamTask is null)
            {
                _streamCts = new CancellationTokenSource();
                var cancellation = _streamCts.Token;
                _streamTask = Task.Run(() => RunEventStreamAsync(cancellation), cancellation);
            }
        }
        return subscription;
    }

    private void Remove(EventSubscription subscription)
    {
        lock (_gate)
        {
            _subscriptions.Remove(subscription);
            if (_subscriptions.Count == 0 && _streamCts is not null)
            {
                _streamCts.Cancel();
                _streamCts.Dispose();
                _streamCts = null;
                _streamTask = null;
            }
        }
    }

    private async Task RunEventStreamAsync(CancellationToken cancellationToken)
    {
        // The server replays history per player. A new stream must not inherit a
        // cursor from another identity or an already cancelled subscription.
        string? cursorOwner = null;
        string? lastEventId = null;
        while (!cancellationToken.IsCancellationRequested)
        {
            var token = _tokenProvider()?.Trim();
            if (!string.Equals(cursorOwner, token, StringComparison.Ordinal))
            {
                cursorOwner = token;
                lastEventId = null;
            }
            if (string.IsNullOrWhiteSpace(token))
            {
                await Task.Delay(1000, cancellationToken).ConfigureAwait(false);
                continue;
            }

            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, _eventsEndpoint);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                request.Headers.UserAgent.ParseAdd($"OFCM/{OfcmApi.CurrentVersion}");
                if (!string.IsNullOrWhiteSpace(lastEventId))
                {
                    request.Headers.TryAddWithoutValidation("Last-Event-ID", lastEventId);
                }
                using var response = await _http.SendAsync(
                    request,
                    HttpCompletionOption.ResponseHeadersRead,
                    cancellationToken).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    await Task.Delay(1000, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                _onInfo?.Invoke("OFCM SSE connected.");
                using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                using var reader = new StreamReader(stream);
                string? eventName = null;
                string? streamEventId = null;
                var data = new StringBuilder();
                while (!cancellationToken.IsCancellationRequested)
                {
                    var line = await reader.ReadLineAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
                    if (line is null)
                    {
                        break;
                    }
                    if (line.StartsWith("id:", StringComparison.Ordinal))
                    {
                        streamEventId = line[3..].Trim();
                    }
                    else if (line.StartsWith("event:", StringComparison.Ordinal))
                    {
                        eventName = line[6..].Trim();
                    }
                    else if (line.StartsWith("data:", StringComparison.Ordinal))
                    {
                        data.AppendLine(line[5..].TrimStart());
                    }
                    else if (line.Length == 0)
                    {
                        // Check frame boundaries (including heartbeats) even on a healthy connection.
                        if (!string.Equals(token, _tokenProvider()?.Trim(), StringComparison.Ordinal))
                        {
                            break;
                        }
                        if (eventName == "ofcm" && data.Length > 0)
                        {
                            lastEventId = DispatchEvent(data.ToString(), streamEventId, cancellationToken) ?? lastEventId;
                        }
                        eventName = null;
                        streamEventId = null;
                        data.Clear();
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                _onError?.Invoke($"OFCM SSE stream failed: {exception.Message}");
            }

            try
            {
                await Task.Delay(1000, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private string? DispatchEvent(string json, string? streamEventId, CancellationToken cancellationToken)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var modId = root.TryGetProperty("modId", out var modValue) ? modValue.GetString() ?? string.Empty : string.Empty;
            var eventName = root.TryGetProperty("event", out var eventValue) ? eventValue.GetString() ?? string.Empty : string.Empty;
            var eventId = root.TryGetProperty("eventId", out var idValue)
                ? idValue.GetString() ?? string.Empty
                : streamEventId ?? string.Empty;
            var payload = root.TryGetProperty("payload", out var payloadValue) ? payloadValue.GetRawText() : "{}";
            var serverTime = root.TryGetProperty("serverTime", out var timeValue) && timeValue.TryGetInt64(out var unix)
                ? unix : 0;
            var value = new ModRpcEvent(eventId, modId, eventName, payload, serverTime);
            EventSubscription[] subscriptions;
            lock (_gate)
            {
                cancellationToken.ThrowIfCancellationRequested();
                subscriptions = _subscriptions.ToArray();
            }
            foreach (var subscription in subscriptions)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!subscription.Matches(modId, eventName))
                {
                    continue;
                }
                try
                {
                    subscription.Invoke(value);
                }
                catch (Exception exception)
                {
                    _onError?.Invoke($"OFCM SSE handler failed for {eventName}: {exception.Message}");
                }
            }
            return string.IsNullOrWhiteSpace(eventId) ? null : eventId;
        }
        catch (JsonException exception)
        {
            _onError?.Invoke($"OFCM SSE event JSON invalid: {exception.Message}");
            return null;
        }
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
            _streamCts?.Cancel();
            _streamCts?.Dispose();
            _streamCts = null;
            _subscriptions.Clear();
        }
        if (_ownsHttp)
        {
            _http.Dispose();
        }
    }
}
