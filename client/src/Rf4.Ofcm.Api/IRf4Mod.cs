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

/// <summary>
/// Optional factory for declarative packs that explicitly depend on this managed mod.
/// Return a fresh controller per pack. Its normal lifecycle, including OnLoad, runs
/// in the pack's own context; the provider's context is never reassigned.
/// </summary>
public interface IRf4ContentProvider
{
    IRf4Mod CreatePack(string packId);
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
