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
    public ModRpcResult(bool ok, string resultJson, string? error = null)
    {
        Ok = ok;
        ResultJson = resultJson;
        Error = error;
    }

    public bool Ok { get; }
    public string ResultJson { get; }
    public string? Error { get; }
}

public interface IModRpcService
{
    Task<ModRpcResult> CallAsync(
        string method,
        string payloadJson = "{}",
        CancellationToken cancellationToken = default);

    IDisposable Subscribe(string eventName, Action<ModRpcEvent> handler);
}
