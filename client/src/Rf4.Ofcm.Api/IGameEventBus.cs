namespace Rf4.Ofcm.Api;

public interface IGameEventBus
{
    IDisposable Subscribe<TEvent>(Action<TEvent> handler) where TEvent : class;
    void Publish<TEvent>(TEvent gameEvent) where TEvent : class;
}

public interface ISessionContext
{
    string SessionId { get; }
    string PlayerId { get; }
    string ServerEndpoint { get; }
    bool IsPrivateServer { get; }
}

public sealed class SessionStartedEvent
{
    public SessionStartedEvent(ISessionContext session)
    {
        Session = session ?? throw new ArgumentNullException(nameof(session));
    }

    public ISessionContext Session { get; }
}

public sealed class SessionEndedEvent
{
    public SessionEndedEvent(ISessionContext session)
    {
        Session = session ?? throw new ArgumentNullException(nameof(session));
    }

    public ISessionContext Session { get; }
}
