using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

public interface IModRpcTransport
{
    Task<ModRpcResult> CallAsync(
        string modId,
        string method,
        string payloadJson,
        CancellationToken cancellationToken);

    IDisposable Subscribe(
        string modId,
        string eventName,
        Action<ModRpcEvent> handler);
}

public sealed class UnavailableModRpcTransport : IModRpcTransport
{
    public static UnavailableModRpcTransport Instance { get; } = new();
    private UnavailableModRpcTransport() { }

    public Task<ModRpcResult> CallAsync(
        string modId,
        string method,
        string payloadJson,
        CancellationToken cancellationToken) =>
        Task.FromResult(new ModRpcResult(false, "{}", "OFCM RPC is unavailable."));

    public IDisposable Subscribe(string modId, string eventName, Action<ModRpcEvent> handler) =>
        new NoopSubscription();

    private sealed class NoopSubscription : IDisposable
    {
        public void Dispose() { }
    }
}
