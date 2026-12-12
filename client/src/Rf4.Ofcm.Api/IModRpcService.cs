namespace Rf4.Ofcm.Api;

public sealed class ModRpcEvent
{
    public ModRpcEvent(
        string eventId,
        string modId,
        string eventName,
        string payloadJson,
        long serverTime)
    {
        EventId = eventId;
        ModId = modId;
        EventName = eventName;
        PayloadJson = payloadJson;
        ServerTime = serverTime;
    }

    public string EventId { get; }
    public string ModId { get; }
    public string EventName { get; }
    public string PayloadJson { get; }
    public long ServerTime { get; }
}

public sealed class ModRpcResult
{
    public ModRpcResult(
        bool ok,
        string resultJson,
        string? error = null,
        int? httpStatusCode = null,
        TimeSpan? retryAfter = null)
    {
        Ok = ok;
        ResultJson = resultJson;
        Error = error;
        HttpStatusCode = httpStatusCode;
        RetryAfter = retryAfter;
    }

    public bool Ok { get; }
    public string ResultJson { get; }
    public string? Error { get; }

    /// <summary>HTTP status returned by the OFCM gateway, when a response was received.</summary>
    public int? HttpStatusCode { get; }

    /// <summary>Server-requested delay before retrying, derived from Retry-After.</summary>
    public TimeSpan? RetryAfter { get; }

    public bool IsRateLimited =>
        HttpStatusCode == 429 ||
        string.Equals(Error, "rate_limited", StringComparison.OrdinalIgnoreCase);
}

public interface IModRpcService
{
    Task<ModRpcResult> CallAsync(
        string method,
        string payloadJson = "{}",
        CancellationToken cancellationToken = default);

    IDisposable Subscribe(string eventName, Action<ModRpcEvent> handler);
}
