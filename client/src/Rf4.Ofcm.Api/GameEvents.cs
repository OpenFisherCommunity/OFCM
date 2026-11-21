namespace Rf4.Ofcm.Api;

public sealed class GameReadyEvent
{
    public GameReadyEvent(DateTimeOffset capturedAt)
    {
        CapturedAt = capturedAt;
    }

    public DateTimeOffset CapturedAt { get; }
}

public sealed class SceneChangedEvent
{
    public SceneChangedEvent(SceneSnapshot scene)
    {
        Scene = scene ?? throw new ArgumentNullException(nameof(scene));
    }

    public SceneSnapshot Scene { get; }
}


public sealed class PlayerProfileChangedEvent
{
    public PlayerProfileChangedEvent(PlayerProfileSnapshot profile)
    {
        Profile = profile ?? throw new ArgumentNullException(nameof(profile));
    }

    public PlayerProfileSnapshot Profile { get; }
}
public sealed class PlayerStateChangedEvent
{
    public PlayerStateChangedEvent(PlayerStateSnapshot player)
    {
        Player = player ?? throw new ArgumentNullException(nameof(player));
    }

    public PlayerStateSnapshot Player { get; }
}

public sealed class RigChangedEvent
{
    public RigChangedEvent(RigStateSnapshot? rig)
    {
        Rig = rig;
    }

    public RigStateSnapshot? Rig { get; }
}

public enum FishingPhase
{
    Unknown = -1,
    Idle = 0,
    Prepared = 1,
    Waiting = 2,
    Fighting = 3
}

public sealed class FishingStateChangedEvent
{
    public FishingStateChangedEvent(FishingPhase previousPhase, RigStateSnapshot rig)
    {
        PreviousPhase = previousPhase;
        Rig = rig ?? throw new ArgumentNullException(nameof(rig));
    }

    public FishingPhase PreviousPhase { get; }
    public RigStateSnapshot Rig { get; }
    public FishingPhase Phase => Rig.Phase;
}

public sealed class BiteEvent
{
    public BiteEvent(RigStateSnapshot rig)
    {
        Rig = rig ?? throw new ArgumentNullException(nameof(rig));
    }

    public RigStateSnapshot Rig { get; }
    public DateTimeOffset CapturedAt => Rig.CapturedAt;
}

public sealed class FightStartedEvent
{
    public FightStartedEvent(RigStateSnapshot rig)
    {
        Rig = rig ?? throw new ArgumentNullException(nameof(rig));
    }

    public RigStateSnapshot Rig { get; }
    public DateTimeOffset CapturedAt => Rig.CapturedAt;
}

public sealed class FishingRoundEndedEvent
{
    public FishingRoundEndedEvent(
        RigStateSnapshot? rig,
        float? peakLoad,
        float? peakLoadRatio,
        TimeSpan duration,
        DateTimeOffset capturedAt)
    {
        Rig = rig;
        PeakLoad = peakLoad;
        PeakLoadRatio = peakLoadRatio;
        Duration = duration;
        CapturedAt = capturedAt;
    }

    public RigStateSnapshot? Rig { get; }
    public float? PeakLoad { get; }
    public float? PeakLoadRatio { get; }
    public TimeSpan Duration { get; }
    public DateTimeOffset CapturedAt { get; }
}


public sealed class ChatCommandExecutedEvent
{
    public ChatCommandExecutedEvent(ChatCommandContext context, ChatCommandResult result)
    {
        Context = context ?? throw new ArgumentNullException(nameof(context));
        Result = result ?? throw new ArgumentNullException(nameof(result));
    }

    public ChatCommandContext Context { get; }
    public ChatCommandResult Result { get; }
}

public sealed class MapTeleportRequestedEvent
{
    public MapTeleportRequestedEvent(string mapId, string sceneName, string payloadJson)
    {
        MapId = mapId;
        SceneName = sceneName;
        PayloadJson = payloadJson;
    }

    public string MapId { get; }
    public string SceneName { get; }
    public string PayloadJson { get; }
}

public sealed class ShopOpenRequestedEvent
{
    public ShopOpenRequestedEvent(string shopId, string payloadJson)
    {
        ShopId = shopId;
        PayloadJson = payloadJson;
    }

    public string ShopId { get; }
    public string PayloadJson { get; }
}

public sealed class InteractionPromptEvent
{
    public InteractionPromptEvent(string mapId, string poiId, string payloadJson)
    {
        MapId = mapId;
        PoiId = poiId;
        PayloadJson = payloadJson;
    }

    public string MapId { get; }
    public string PoiId { get; }
    public string PayloadJson { get; }
}


public sealed class OfcmNotificationEvent
{
    public OfcmNotificationEvent(string message, TimeSpan duration, string payloadJson)
    {
        Message = message;
        Duration = duration;
        PayloadJson = payloadJson;
    }

    public string Message { get; }
    public TimeSpan Duration { get; }
    public string PayloadJson { get; }
}


public sealed class OfcmChatMessageEvent
{
    public OfcmChatMessageEvent(string channel, long sender, string message, string payloadJson)
    {
        Channel = channel;
        Sender = sender;
        Message = message;
        PayloadJson = payloadJson;
    }

    public string Channel { get; }
    public long Sender { get; }
    public string Message { get; }
    public string PayloadJson { get; }
}

public sealed class ModStateChangedEvent
{
    public ModStateChangedEvent(string modId, ModStateSnapshot snapshot)
    {
        ModId = modId;
        Snapshot = snapshot ?? throw new ArgumentNullException(nameof(snapshot));
    }

    public string ModId { get; }
    public ModStateSnapshot Snapshot { get; }
}