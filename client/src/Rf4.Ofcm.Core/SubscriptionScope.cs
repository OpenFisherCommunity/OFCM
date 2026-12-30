namespace Rf4.Ofcm.Core;

internal sealed class SubscriptionScope : IDisposable
{
    private readonly string _ownerName;
    private readonly List<IDisposable> _subscriptions = new();
    private bool _disposed;

    public SubscriptionScope(string ownerName) => _ownerName = ownerName;

    public IDisposable Track(IDisposable subscription)
    {
        lock (_subscriptions)
        {
            // The owner can close while the underlying service is registering the handler.
            if (_disposed)
            {
                subscription.Dispose();
                throw new ObjectDisposedException(_ownerName);
            }
            _subscriptions.Add(subscription);
        }
        return subscription;
    }

    public void Dispose()
    {
        IDisposable[] subscriptions;
        lock (_subscriptions)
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
