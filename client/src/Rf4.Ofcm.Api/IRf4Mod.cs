namespace Rf4.Ofcm.Api;

public interface IRf4Mod
{
    void OnLoad(IModContext context);
    void OnGameReady();
    void OnSessionStarted(ISessionContext session);
    void OnShutdown();
}

public interface ISessionLifecycleMod
{
    void OnSessionEnded(ISessionContext session);
}

public abstract class Rf4ModBase : IRf4Mod, ISessionLifecycleMod
{
    public abstract void OnLoad(IModContext context);

    public virtual void OnGameReady()
    {
    }

    public virtual void OnSessionStarted(ISessionContext session)
    {
    }

    public virtual void OnSessionEnded(ISessionContext session)
    {
    }

    public virtual void OnShutdown()
    {
    }
}
