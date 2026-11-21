using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

public sealed class UnavailableGameReadOnlyApi : IGameReadOnlyApi
{
    public static UnavailableGameReadOnlyApi Instance { get; } = new();

    private UnavailableGameReadOnlyApi()
    {
    }

    public GameApiState State => GameApiState.Unavailable;
    public OfcmGameCapabilities Capabilities => OfcmGameCapabilities.None;
    public string StatusMessage => "No game adapter is attached.";

    public bool TryGetPlayerState(out PlayerStateSnapshot? snapshot)
    {
        snapshot = null;
        return false;
    }

    public bool TryGetPlayerProfile(out PlayerProfileSnapshot? snapshot)
    {
        snapshot = null;
        return false;
    }

    public bool TryGetRigState(out RigStateSnapshot? snapshot)
    {
        snapshot = null;
        return false;
    }

    public bool TryGetScene(out SceneSnapshot? snapshot)
    {
        snapshot = null;
        return false;
    }
}
