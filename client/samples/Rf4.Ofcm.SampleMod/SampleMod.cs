using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.SampleMod;

public sealed class SampleMod : Rf4ModBase
{
    private IModContext? _context;

    public override void OnLoad(IModContext context)
    {
        _context = context;
        context.State.Changed += OnModStateChanged;
        context.Content.Register(
            id: $"{context.ModId}.carbon_rod",
            kind: "rod",
            displayName: "OFCM Carbon Rod",
            properties: new Dictionary<string, string>
            {
                ["powerKg"] = "12",
                ["lengthM"] = "3.6"
            });
        context.Events.Subscribe<SessionStartedEvent>(OnSessionStarted);
        context.Events.Subscribe<SessionEndedEvent>(OnSessionEndedEvent);
        context.Events.Subscribe<GameReadyEvent>(OnGameReadyEvent);
        context.Events.Subscribe<PlayerStateChangedEvent>(OnPlayerStateChanged);
        context.Events.Subscribe<PlayerProfileChangedEvent>(OnPlayerProfileChanged);
        context.Events.Subscribe<RigChangedEvent>(OnRigChanged);
        context.Events.Subscribe<FishingStateChangedEvent>(OnFishingStateChanged);
        context.Events.Subscribe<BiteEvent>(OnBite);
        context.Events.Subscribe<FightStartedEvent>(OnFightStarted);
        context.Events.Subscribe<FishingRoundEndedEvent>(OnFishingRoundEnded);
        context.Events.Subscribe<SceneChangedEvent>(OnSceneChanged);
        context.Events.Subscribe<ChatCommandExecutedEvent>(OnChatCommandExecuted);
        context.Logger.Info(
            $"Read-only game API: state={context.Game.State}, " +
            $"capabilities={context.Game.Capabilities}. {context.Game.StatusMessage}");


        var sampleRodItem = new ItemContentDefinition(
            id: $"{context.ModId}.sample_rod_item",
            systemId: "ofcm_sample_rod",
            displayName: "OFCM Sample Rod",
            categoryId: 3,
            configTypeName: "ladpmfbekhn",
            templateSystemId: "tele_10012_tl16",
            displayNameKey: "OFCM Sample Rod",
            descriptionKey: "A data-driven rod injected by OFCM.",
            itemFamilyKey: "ofcm_sample_rod",
            configFields: new Dictionary<string, string>
            {
                ["kngaaefkpka"] = "12.5"
            });

        context.Content.RegisterItem(sampleRodItem);

        var sampleFloatItem = new ItemContentDefinition(
            id: $"{context.ModId}.sample_float_item",
            systemId: "ofcm_sample_float",
            displayName: "OFCM Sample Float",
            categoryId: 28,
            configTypeName: "njfihkpgdkn",
            templateSystemId: "bob_25001",
            displayNameKey: "OFCM Sample Float",
            descriptionKey: "A server-authoritative sample float injected by OFCM.",
            itemFamilyKey: "ofcm_sample_float",
            configFields: new Dictionary<string, string>
            {
                ["fopbhlmkcpe"] = "4",
                ["ggjgkaebbid"] = "120",
                ["odcdnfjlgio"] = "9.2",
                ["neebnelfiaj"] = "0",
                ["neolnaefemk"] = "false",
                ["jpaemlfkohn"] = "50",
                ["hkgndoipdlc"] = "11",
                ["kmgbnidogek"] = "0",
                ["obifdihmcfn"] = "30",
                ["dlmaaeecbci"] = "1",
                ["hgaijieklek"] = "20992"
            },
            serverAttributesJson: """
            {
              "fopbhlmkcpe": 4,
              "ggjgkaebbid": 1123024896,
              "odcdnfjlgio": 1091777331,
              "jpaemlfkohn": 1112014848,
              "hkgndoipdlc": 1093664768,
              "obifdihmcfn": 30,
              "dlmaaeecbci": 1,
              "hgaijieklek": 20992
            }
            """);
        context.Content.RegisterItem(sampleFloatItem);

        context.Content.RegisterGear(new GearContentDefinition(
            id: $"{context.ModId}.sample_rod",
            gearKind: "rod",
            displayName: "OFCM Sample Rod",
            item: sampleRodItem,
            properties: new Dictionary<string, string>
            {
                ["authoring"] = "code-mod"
            }));

        context.Content.RegisterMap(new MapContentDefinition(
            id: $"{context.ModId}.sample_lake_alias",
            mapKey: "ofcm_sample_lake",
            displayName: "OFCM Sample Lake Alias",
            sceneName: "level_001_lake",
            serverLocationKey: "level_001_lake",
            properties: new Dictionary<string, string>
            {
                ["serverAuthorityRequired"] = "true"
            },
            dataJson: """
            {
              "pointsOfInterest": [
                {
                  "id": "native_shop",
                  "kind": "shop",
                  "displayName": "OFCM Native Shop Test",
                  "position": [0, 0, 0],
                  "interaction": "community.ofcm.sample.native_shop",
                  "properties": {
                    "nativePanel": "{\"kind\":\"shop\",\"gameObjectId\":\"fishing_store_01\"}"
                  }
                }
              ]
            }
            """));

        context.Chat.Register(
            "sample",
            command => ChatCommandResult.HandledLocal(
                $"OFCM sample command received: {string.Join(' ', command.Arguments)}"),
            description: "OFCM sample chat command.",
            aliases: new[] { "rf4sample" },
            usage: "!sample [text]");

        context.Chat.Register(
            "samplestate",
            command =>
            {
                _ = ShowSampleStateAsync(context);
                return ChatCommandResult.HandledLocal();
            },
            description: "Read the sample server-authoritative player state.",
            usage: "!samplestate");

        context.Chat.Register(
            "samplestate-up",
            command =>
            {
                _ = IncrementSampleStateAsync(context);
                return ChatCommandResult.HandledLocal();
            },
            description: "Increment the sample state using compare-and-swap.",
            usage: "!samplestate-up");
        context.Chat.Register(
            "samplepanel",
            command =>
            {
                _ = OpenSampleNativePanelAsync(context);
                return ChatCommandResult.HandledLocal(
                    "Requested native fishing shop panel.");
            },
            description: "Open the native lake shop for adapter testing.",
            usage: "!samplepanel");
        var rawIndicatorType = context.Interop.GetType("RF4.Client.UI.HUD.RUILoadIndicator");
        var rawMembers = context.Interop.GetMembers("RF4.Client.UI.HUD.RUILoadIndicator");
        context.Logger.Info(
            $"Raw interop available={context.Interop.IsAvailable}, " +
            $"RUILoadIndicator={(rawIndicatorType?.FullName ?? "not found")}, members={rawMembers.Count}.");
        context.Logger.Info(
            $"Native panels available={context.NativePanels.IsAvailable}. " +
            $"State revision={context.State.Revision}.");
        context.Logger.Info("Sample mod registered typed item/gear/map content, a chat command and lifecycle/fishing events.");
    }

    public override void OnGameReady() =>
        _context?.Logger.Info("Game-ready callback received.");

    public override void OnSessionStarted(ISessionContext session)
    {
        _context?.Logger.Info(
            $"Session started: player={session.PlayerId}, endpoint={session.ServerEndpoint}, " +
            $"private={session.IsPrivateServer}.");
        _ = RefreshStateAsync();
    }

    public override void OnSessionEnded(ISessionContext session) =>
        _context?.Logger.Info($"Session ended: player={session.PlayerId}.");

    public override void OnShutdown()
    {
        if (_context is not null)
        {
            _context.State.Changed -= OnModStateChanged;
        }
        _context?.Logger.Info("Shutdown callback received.");
    }

    private static async Task ShowSampleStateAsync(IModContext context)
    {
        var snapshot = await context.State.RefreshAsync();
        var message = snapshot is null
            ? "Sample state refresh failed."
            : $"State r{snapshot.Revision}: {FormatState(snapshot.StateJson)}";
        context.Logger.Info(message);
        context.Ui.Notify(message);
    }

    private static async Task IncrementSampleStateAsync(IModContext context)
    {
        var snapshot = await context.State.RefreshAsync();
        if (snapshot is null)
        {
            context.Logger.Warn("Sample state increment failed: refresh unavailable.");
            return;
        }

        var level = 0;
        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(snapshot.StateJson);
            if (document.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object &&
                document.RootElement.TryGetProperty("level", out var value) &&
                value.ValueKind == System.Text.Json.JsonValueKind.Number)
            {
                level = value.GetInt32();
            }
        }
        catch (System.Text.Json.JsonException)
        {
        }

        var update = await context.State.UpdateAsync(
            $$"""{"enabled":true,"level":{{level + 1}}}""",
            snapshot.Revision);
        var message = update.Ok
            ? $"State updated r{update.Snapshot!.Revision}: {FormatState(update.Snapshot.StateJson)}"
            : $"State update failed: {update.Error}";
        context.Logger.Info(message);
        context.Ui.Notify(message);
    }
    private static string FormatState(string stateJson)
    {
        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(stateJson);
            if (document.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object)
            {
                return stateJson;
            }
            var values = new List<string>();
            foreach (var property in document.RootElement.EnumerateObject())
            {
                values.Add($"{property.Name}={property.Value}");
            }
            return values.Count == 0 ? "empty" : string.Join(", ", values);
        }
        catch (System.Text.Json.JsonException)
        {
            return stateJson;
        }
    }
    private static async Task OpenSampleNativePanelAsync(IModContext context)
    {
        var result = await context.NativePanels.OpenAsync(
            new NativePanelRequest(
                NativePanelKind.Shop,
                gameObjectId: "fishing_store_01",
                sceneName: "level_001_lake"));
        if (!result.Opened)
        {
            context.Logger.Warn($"Native panel test failed: {result.Error}");
        }
    }
    private async Task RefreshStateAsync()
    {
        if (_context is null)
        {
            return;
        }
        var snapshot = await _context.State.RefreshAsync();
        if (snapshot is null)
        {
            _context.Logger.Warn("Sample server state refresh failed.");
            return;
        }
        _context.Logger.Info($"Sample server state revision={snapshot.Revision}, state={snapshot.StateJson}.");
    }

    private void OnModStateChanged(ModStateSnapshot snapshot) =>
        _context?.Logger.Info($"Sample state changed: revision={snapshot.Revision}, state={snapshot.StateJson}.");
    private void OnSessionStarted(SessionStartedEvent gameEvent) =>
        _context?.Logger.Info(
            $"Event bus observed session {gameEvent.Session.SessionId}.");

    private void OnSessionEndedEvent(SessionEndedEvent gameEvent) =>
        _context?.Logger.Info(
            $"Event bus observed session end {gameEvent.Session.SessionId}.");

    private void OnGameReadyEvent(GameReadyEvent gameEvent) =>
        _context?.Logger.Info($"Event bus observed game ready at {gameEvent.CapturedAt:O}.");

    private void OnPlayerStateChanged(PlayerStateChangedEvent gameEvent) =>
        _context?.Logger.Info(
            $"Event bus player state: energy={gameEvent.Player.Energy:F3}, " +
            $"satiety={gameEvent.Player.Satiety:F3}.");

    private void OnPlayerProfileChanged(PlayerProfileChangedEvent gameEvent) =>
        _context?.Logger.Info(
            $"Event bus profile: {gameEvent.Profile.Nickname ?? "n/a"} / " +
            $"{gameEvent.Profile.CurrentMapKey ?? "n/a"}.");

    private void OnRigChanged(RigChangedEvent gameEvent) =>
        _context?.Logger.Info($"Event bus rig: {gameEvent.Rig?.RigType ?? "none"}.");

    private void OnFishingStateChanged(FishingStateChangedEvent gameEvent) =>
        _context?.Logger.Info(
            $"Event bus fishing phase: {gameEvent.PreviousPhase} -> {gameEvent.Phase}, " +
            $"load={gameEvent.Rig.CurrentLoad?.ToString("F4") ?? "n/a"}, " +
            $"ratio={gameEvent.Rig.LoadRatio?.ToString("P0") ?? "n/a"}.");

    private void OnBite(BiteEvent gameEvent) =>
        _context?.Logger.Info($"Event bus bite on {gameEvent.Rig.RigType}.");

    private void OnFightStarted(FightStartedEvent gameEvent) =>
        _context?.Logger.Info(
            $"Event bus fight started, capacity={gameEvent.Rig.Capacity?.ToString("F4") ?? "n/a"}.");

    private void OnFishingRoundEnded(FishingRoundEndedEvent gameEvent) =>
        _context?.Logger.Info(
            $"Event bus round ended: peak={gameEvent.PeakLoad?.ToString("F4") ?? "n/a"}, " +
            $"duration={gameEvent.Duration.TotalSeconds:F1}s.");

    private void OnSceneChanged(SceneChangedEvent gameEvent) =>
        _context?.Logger.Info($"Event bus scene: {gameEvent.Scene.Name}.");

    private void OnChatCommandExecuted(ChatCommandExecutedEvent gameEvent) =>
        _context?.Logger.Info(
            $"Event bus chat command: {gameEvent.Context.CommandName}, handled={gameEvent.Result.Handled}, " +
            $"response={gameEvent.Result.Response ?? "n/a"}.");
}
