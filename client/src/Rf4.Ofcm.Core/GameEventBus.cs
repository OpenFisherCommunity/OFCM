using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

internal sealed class GameEventBus : IGameEventBus
{
    private readonly object _gate = new();
    private readonly Dictionary<Type, List<Delegate>> _handlers = new();
    private readonly IOfcmLogger _logger;

    public GameEventBus(IOfcmLogger logger)
    {
        _logger = logger;
    }

    public IDisposable Subscribe<TEvent>(Action<TEvent> handler) where TEvent : class
    {
        ArgumentNullException.ThrowIfNull(handler);
        lock (_gate)
        {
            if (!_handlers.TryGetValue(typeof(TEvent), out var list))
            {
                list = new List<Delegate>();
                _handlers.Add(typeof(TEvent), list);
            }

            list.Add(handler);
        }

        return new Subscription(() => Unsubscribe(handler));
    }

    public void Publish<TEvent>(TEvent gameEvent) where TEvent : class
    {
        ArgumentNullException.ThrowIfNull(gameEvent);
        Delegate[] snapshot;
        lock (_gate)
        {
            snapshot = _handlers.TryGetValue(typeof(TEvent), out var list)
                ? list.ToArray()
                : Array.Empty<Delegate>();
        }

        foreach (var callback in snapshot)
        {
            try
            {
                ((Action<TEvent>)callback)(gameEvent);
            }
            catch (Exception exception)
            {
                _logger.Error($"Unhandled exception in event handler for {typeof(TEvent).Name}.", exception);
            }
        }
    }

    private void Unsubscribe<TEvent>(Action<TEvent> handler) where TEvent : class
    {
        lock (_gate)
        {
            if (!_handlers.TryGetValue(typeof(TEvent), out var list))
            {
                return;
            }

            list.Remove(handler);
            if (list.Count == 0)
            {
                _handlers.Remove(typeof(TEvent));
            }
        }
    }

    private sealed class Subscription : IDisposable
    {
        private Action? _dispose;

        public Subscription(Action dispose)
        {
            _dispose = dispose;
        }

        public void Dispose() => Interlocked.Exchange(ref _dispose, null)?.Invoke();
    }
}

internal sealed class ScopedEventBus : IGameEventBus, IDisposable
{
    private readonly GameEventBus _inner;
    private readonly SubscriptionScope _scope = new(nameof(ScopedEventBus));

    public ScopedEventBus(GameEventBus inner)
    {
        _inner = inner;
    }

    public IDisposable Subscribe<TEvent>(Action<TEvent> handler) where TEvent : class
    {
        return _scope.Track(_inner.Subscribe(handler));
    }

    public void Publish<TEvent>(TEvent gameEvent) where TEvent : class
    {
        if (gameEvent is ContentReadyEvent)
            throw new InvalidOperationException("Only the host can publish the registration snapshot.");
        _inner.Publish(gameEvent);
    }

    public void Dispose() => _scope.Dispose();
}
