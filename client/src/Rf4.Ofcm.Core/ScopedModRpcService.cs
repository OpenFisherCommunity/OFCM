using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

internal sealed class ScopedModRpcService : IModRpcService, IDisposable
{
    private readonly IModRpcTransport _transport;
    private readonly string _modId;
    private readonly object _gate = new();
    private readonly List<IDisposable> _subscriptions = new();
    private bool _disposed;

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
        var subscription = _transport.Subscribe(_modId, eventName, handler);
        lock (_gate)
        {
            if (_disposed)
            {
                subscription.Dispose();
                throw new ObjectDisposedException(nameof(ScopedModRpcService));
            }
            _subscriptions.Add(subscription);
        }
        return subscription;
    }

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
