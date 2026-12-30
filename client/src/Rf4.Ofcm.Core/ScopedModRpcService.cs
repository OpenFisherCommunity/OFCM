using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

internal sealed class ScopedModRpcService : IModRpcService, IDisposable
{
    private readonly IModRpcTransport _transport;
    private readonly string _modId;
    private readonly SubscriptionScope _scope = new(nameof(ScopedModRpcService));

    public ScopedModRpcService(IModRpcTransport transport, string modId)
    {
        _transport = transport;
        _modId = modId;
    }

    public Task<ModRpcResult> CallAsync(
        string method,
        string payloadJson = "{}",
        CancellationToken cancellationToken = default) =>
        _transport.CallAsync(_modId, method, payloadJson, cancellationToken);

    public IDisposable Subscribe(string eventName, Action<ModRpcEvent> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        return _scope.Track(_transport.Subscribe(_modId, eventName, handler));
    }

    public void Dispose() => _scope.Dispose();
}
