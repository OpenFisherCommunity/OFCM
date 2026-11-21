namespace Rf4.Ofcm.Api;

[Flags]
public enum OfcmGameCapabilities
{
    None = 0,
    Scene = 1 << 0,
    PlayerState = 1 << 1,
    PlayerProfile = 1 << 5,
    RigState = 1 << 2,
    Session = 1 << 3,
    FishingEvents = 1 << 4
}

public enum GameApiState
{
    Unavailable,
    Available,
    Faulted
}

public interface IGameReadOnlyApi
{
    GameApiState State { get; }
    OfcmGameCapabilities Capabilities { get; }
    string StatusMessage { get; }

    bool TryGetPlayerState(out PlayerStateSnapshot? snapshot);
    bool TryGetPlayerProfile(out PlayerProfileSnapshot? snapshot);
    bool TryGetRigState(out RigStateSnapshot? snapshot);
    bool TryGetScene(out SceneSnapshot? snapshot);
}

public sealed class PlayerStateSnapshot
{
    public PlayerStateSnapshot(
        float energy,
        float satiety,
        float comfort,
        float? luck,
        DateTimeOffset capturedAt)
    {
        Energy = energy;
        Satiety = satiety;
        Comfort = comfort;
        Luck = luck;
        CapturedAt = capturedAt;
    }

    public float Energy { get; }
    public float Satiety { get; }
    public float Comfort { get; }
    public float? Luck { get; }
    public DateTimeOffset CapturedAt { get; }
}


public sealed class PlayerProfileSnapshot
{
    public PlayerProfileSnapshot(
        string playerGuid,
        string? nickname,
        string? avatar,
        string? currentMapKey,
        DateTimeOffset capturedAt)
    {
        PlayerGuid = playerGuid;
        Nickname = nickname;
        Avatar = avatar;
        CurrentMapKey = currentMapKey;
        CapturedAt = capturedAt;
    }

    public string PlayerGuid { get; }
    public string? Nickname { get; }
    public string? Avatar { get; }
    public string? CurrentMapKey { get; }
    public DateTimeOffset CapturedAt { get; }
}
public sealed class RigStateSnapshot
{
    public RigStateSnapshot(
        string rigType,
        float? currentLoad,
        float? capacity,
        IReadOnlyList<string>? componentIds,
        DateTimeOffset capturedAt,
        float? loadRatio = null,
        FishingPhase phase = FishingPhase.Unknown,
        bool? isActive = null)
    {
        RigType = rigType;
        CurrentLoad = currentLoad;
        Capacity = capacity;
        ComponentIds = componentIds ?? Array.Empty<string>();
        CapturedAt = capturedAt;
        LoadRatio = loadRatio;
        Phase = phase;
        IsActive = isActive;
    }

    public string RigType { get; }
    public float? CurrentLoad { get; }
    public float? Capacity { get; }
    public IReadOnlyList<string> ComponentIds { get; }
    public DateTimeOffset CapturedAt { get; }
    public float? LoadRatio { get; }
    public FishingPhase Phase { get; }
    public bool? IsActive { get; }
}

public sealed class SceneSnapshot
{
    public SceneSnapshot(string name, string path, int buildIndex)
    {
        Name = name;
        Path = path;
        BuildIndex = buildIndex;
    }

    public string Name { get; }
    public string Path { get; }
    public int BuildIndex { get; }
}
