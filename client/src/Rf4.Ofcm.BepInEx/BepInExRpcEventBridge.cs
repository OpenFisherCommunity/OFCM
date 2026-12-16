using System.Collections.Concurrent;
using System.Text.Json;
using BepInEx.Logging;
using Rf4.Ofcm.Api;
using Rf4.Ofcm.Core;

namespace Rf4.Ofcm.BepInEx;

internal sealed class BepInExRpcEventBridge : IDisposable
{
    private const string MapTeleportEventName = "ofcm.map.teleport";
    private const string ShopOpenEventName = "ofcm.shop.open";
    private const string InteractionPromptEventName = "ofcm.interaction.prompt";
    private const string NotificationEventName = "ofcm.notification";
    private const string ChatMessageEventName = "ofcm.chat.message";
    private const string PoiInteractEventName = "ofcm.map.poi.interact";
    private const int DeduplicationCapacity = 256;

    private readonly OfcmHost _host;
    private readonly BepInExContentRuntime _contentRuntime;
    private readonly BepInExAssetService _assetService;
    private readonly BepInExNativePanelService? _nativePanels;
    private readonly BepInExOfcmUiAdapter? _ui;
    private readonly ManualLogSource _log;
    private readonly IDisposable[] _subscriptions;
    private readonly ConcurrentQueue<ModRpcEvent> _pending = new();
    private readonly Queue<string> _seenEventOrder = new();
    private readonly HashSet<string> _seenEventIds = new(StringComparer.Ordinal);
    private readonly object _dedupeGate = new();
    private int _disposed;

    public BepInExRpcEventBridge(
        OfcmHost host,
        OfcmRpcClient rpcClient,
        BepInExContentRuntime contentRuntime,
        BepInExAssetService assetService,
        BepInExNativePanelService? nativePanels,
        BepInExOfcmUiAdapter? ui,
        ManualLogSource log)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _contentRuntime = contentRuntime ?? throw new ArgumentNullException(nameof(contentRuntime));
        _assetService = assetService ?? throw new ArgumentNullException(nameof(assetService));
        _nativePanels = nativePanels;
        _ui = ui;
        _log = log ?? throw new ArgumentNullException(nameof(log));

        var subscriptions = new List<IDisposable>(6);
        try
        {
            subscriptions.Add(rpcClient.Subscribe(string.Empty, MapTeleportEventName, Enqueue));
            subscriptions.Add(rpcClient.Subscribe(string.Empty, ShopOpenEventName, Enqueue));
            subscriptions.Add(rpcClient.Subscribe(string.Empty, InteractionPromptEventName, Enqueue));
            subscriptions.Add(rpcClient.Subscribe(string.Empty, NotificationEventName, Enqueue));
            subscriptions.Add(rpcClient.Subscribe(string.Empty, ChatMessageEventName, Enqueue));
            subscriptions.Add(rpcClient.Subscribe(string.Empty, PoiInteractEventName, Enqueue));
            _subscriptions = subscriptions.ToArray();
        }
        catch
        {
            foreach (var subscription in subscriptions)
            {
                subscription.Dispose();
            }
            throw;
        }
    }

    public void DrainMainThread()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        while (_pending.TryDequeue(out var value))
        {
            try
            {
                Handle(value);
            }
            catch (Exception exception)
            {
                _log.LogWarning(
                    $"OFCM RPC event failed ({value.EventName}, {value.EventId}): {exception.Message}");
            }
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        foreach (var subscription in _subscriptions)
        {
            subscription.Dispose();
        }
        while (_pending.TryDequeue(out _))
        {
        }
        lock (_dedupeGate)
        {
            _seenEventIds.Clear();
            _seenEventOrder.Clear();
        }
    }

    private void Enqueue(ModRpcEvent value)
    {
        if (Volatile.Read(ref _disposed) != 0 || IsDuplicate(value.EventId))
        {
            return;
        }
        _pending.Enqueue(value);
    }

    private bool IsDuplicate(string eventId)
    {
        if (string.IsNullOrWhiteSpace(eventId))
        {
            return false;
        }

        lock (_dedupeGate)
        {
            if (!_seenEventIds.Add(eventId))
            {
                return true;
            }
            _seenEventOrder.Enqueue(eventId);
            while (_seenEventOrder.Count > DeduplicationCapacity)
            {
                _seenEventIds.Remove(_seenEventOrder.Dequeue());
            }
            return false;
        }
    }

    private void Handle(ModRpcEvent value)
    {
        switch (value.EventName)
        {
            case MapTeleportEventName:
                HandleMapTeleport(value);
                break;
            case ShopOpenEventName:
                HandleShopOpen(value);
                break;
            case InteractionPromptEventName:
                HandleInteractionPrompt(value);
                break;
            case NotificationEventName:
                HandleNotification(value);
                break;
            case ChatMessageEventName:
                HandleChatMessage(value);
                break;
            case PoiInteractEventName:
                HandleInteractionPrompt(value);
                break;
        }
    }

    private void HandleMapTeleport(ModRpcEvent value)
    {
        var mapId = ReadRequiredString(value.PayloadJson, "mapId");
        var map = FindMap(mapId);
        if (map is null)
        {
            _log.LogWarning($"OFCM map teleport ignored: map not registered on client: {mapId}");
            return;
        }
        var travel = MapRoutes.UsesServerTravel(map);
        uint? spot = null;
        if (travel && !MapRoutes.TryReadTravelResult(map, value.PayloadJson, eventPayload: true, out spot))
        {
            _log.LogWarning($"OFCM map event ignored: no matching server location for {map.Id}.");
            _contentRuntime.ShowTravelMessage($"Server did not confirm travel to {map.DisplayName}.");
            return;
        }
        if (!_contentRuntime.AcceptsMapSpot(map, spot))
        {
            _log.LogWarning($"OFCM ignored a map or spot that did not match the pending trip: {map.Id}.");
            return;
        }
        _contentRuntime.FinishMapRequest(map);
        if (!travel || string.IsNullOrWhiteSpace(map.AssetBundleFile)) _contentRuntime.CancelArrival();
        if (string.IsNullOrWhiteSpace(map.AssetBundleFile))
        {
            // vanilla 场景（无 OFCM AssetBundle）：不在 build settings 里，
            // LoadScene 必然失败。角色重定位由服务端推送的 1/14 切图响应体
            // 驱动游戏自身完成，这里只发布事件通知 mod。
            var vanillaScene = string.IsNullOrWhiteSpace(map.SceneName) ? map.MapKey : map.SceneName;
            _host.Publish(new MapTeleportRequestedEvent(map.Id, vanillaScene, value.PayloadJson));
            _ui?.ShowMapTeleport(map.Id, vanillaScene);
            _log.LogInfo($"OFCM map teleport (vanilla scene, server-driven): {map.Id} -> {vanillaScene}.");
            return;
        }
        var sceneName = string.IsNullOrWhiteSpace(map.SceneName) ? map.MapKey : map.SceneName;
        if (string.IsNullOrWhiteSpace(sceneName) ||
            !(travel ? _contentRuntime.BeginArrival(map, spot) : _contentRuntime.TryLoadScene(map)))
        {
            _contentRuntime.ShowTravelMessage($"Map scene unavailable: {map.DisplayName} ({sceneName}).");
            _log.LogWarning($"OFCM map teleport failed: scene unavailable for {map.Id} ({sceneName}).");
            return;
        }

        _host.Publish(new MapTeleportRequestedEvent(map.Id, sceneName, value.PayloadJson));
        _ui?.ShowMapTeleport(map.Id, sceneName);
        _log.LogInfo($"OFCM map teleport requested: {map.Id} -> {sceneName}.");
    }

    private void HandleShopOpen(ModRpcEvent value)
    {
        using var document = JsonDocument.Parse(value.PayloadJson);
        var shopId = ReadRequiredString(document.RootElement, "shopId");
        if (!MapPlaceReply.MayOpen(document.RootElement, FindMap, _contentRuntime.ActiveMapId))
        {
            _log.LogInfo($"OFCM shop ignored after a map change: {shopId}.");
            return;
        }
        _host.Publish(new ShopOpenRequestedEvent(shopId, value.PayloadJson));
        if (TryOpenNativePanel(value.PayloadJson, "data", out var nativeResult))
        {
            if (nativeResult?.Opened == true)
            {
                _log.LogInfo(
                    $"OFCM native shop opened: {shopId} -> {nativeResult.OpenedTypeName} " +
                    $"{nativeResult.GameObjectId}.");
                return;
            }
            _log.LogWarning(
                $"OFCM native shop fallback: {shopId}: {nativeResult?.Error ?? "native panel unavailable"}");
        }
        if (_ui != null) _ui.ShowShop(value);
        else if (OfcmUiPresentationParser.ParseShop(value.PayloadJson) is { } shop)
            _contentRuntime.ShowTravelMessage(shop.ChatText);
        _log.LogInfo($"OFCM shop open requested: {shopId}.");
    }

    private void HandleInteractionPrompt(ModRpcEvent value)
    {
        using var document = JsonDocument.Parse(value.PayloadJson);
        var mapId = ReadRequiredString(document.RootElement, "mapId");
        var poiId = ReadRequiredString(document.RootElement, "poiId");
        if (!MapPlaceReply.MayShowPrompt(document.RootElement, FindMap, _contentRuntime.ActiveMapId))
        {
            _log.LogInfo($"OFCM prompt ignored after a map change: {mapId}/{poiId}.");
            return;
        }
        _host.Publish(new InteractionPromptEvent(mapId, poiId, value.PayloadJson));
        if (TryOpenNativePanel(value.PayloadJson, "properties", out var nativeResult))
        {
            if (nativeResult?.Opened == true)
            {
                _log.LogInfo(
                    $"OFCM native POI opened: {mapId}/{poiId} -> " +
                    $"{nativeResult.OpenedTypeName} {nativeResult.GameObjectId}.");
                return;
            }
            _log.LogWarning(
                $"OFCM native POI fallback: {mapId}/{poiId}: " +
                $"{nativeResult?.Error ?? "native panel unavailable"}");
        }
        var prompt = OfcmUiPresentationParser.ParseInteraction(document.RootElement, FindMap(mapId));
        if (prompt == null) return;
        if (_ui != null) _ui.ShowInteractionPrompt(prompt);
        else _contentRuntime.ShowTravelMessage($"{prompt.Title}: {prompt.Detail}");
        _log.LogInfo($"OFCM interaction prompt requested: {mapId}/{poiId}.");
    }

    private bool TryOpenNativePanel(
        string payloadJson,
        string containerProperty,
        out NativePanelResult? result)
    {
        result = null;
        if (_nativePanels is null)
        {
            return false;
        }

        using var document = JsonDocument.Parse(
            string.IsNullOrWhiteSpace(payloadJson) ? "{}" : payloadJson);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        JsonElement panelHost = root;
        if (!root.TryGetProperty("nativePanel", out _))
        {
            if (!root.TryGetProperty(containerProperty, out var container) ||
                container.ValueKind != JsonValueKind.Object ||
                !container.TryGetProperty("nativePanel", out _))
            {
                return false;
            }
            panelHost = container;
        }

        if (!NativePanelRequest.TryParse(
                panelHost,
                "nativePanel",
                out var request,
                out var parseError) ||
            request is null)
        {
            result = new NativePanelResult(
                false,
                NativePanelKind.Unknown,
                string.Empty,
                error: parseError ?? "invalid native panel request");
            return true;
        }

        result = _nativePanels.OpenNow(request);
        return true;
    }

    private void HandleNotification(ModRpcEvent value)
    {
        var message = ReadRequiredString(value.PayloadJson, "message");
        var durationSeconds = ReadDuration(value.PayloadJson, 5);
        _ui?.ShowNotification(value);
        _host.Publish(new OfcmNotificationEvent(
            message,
            TimeSpan.FromSeconds(durationSeconds),
            value.PayloadJson));
        _log.LogInfo($"OFCM notification requested: {message}");
    }

    private void HandleChatMessage(ModRpcEvent value)
    {
        var channel = ReadOptionalString(value.PayloadJson, "channel");
        var message = ReadRequiredString(value.PayloadJson, "message");
        var sender = ReadInt64(value.PayloadJson, "sender");
        _ui?.ShowChat(value);
        _host.Publish(new OfcmChatMessageEvent(channel, sender, message, value.PayloadJson));
        _log.LogInfo($"OFCM chat [{channel}] {sender}: {message}");
    }

    private MapContentDefinition? FindMap(string mapIdOrKey) =>
        MapRoutes.Find(_host.Content.Maps, mapIdOrKey);

    private static double ReadDuration(string payloadJson, double fallback)
    {
        using var document = JsonDocument.Parse(
            string.IsNullOrWhiteSpace(payloadJson) ? "{}" : payloadJson);
        if (document.RootElement.ValueKind == JsonValueKind.Object &&
            document.RootElement.TryGetProperty("durationSeconds", out var property) &&
            property.ValueKind == JsonValueKind.Number &&
            property.TryGetDouble(out var value))
        {
            return Math.Clamp(value, 1, 30);
        }
        return fallback;
    }

    private static string ReadOptionalString(string payloadJson, string propertyName)
    {
        using var document = JsonDocument.Parse(
            string.IsNullOrWhiteSpace(payloadJson) ? "{}" : payloadJson);
        return document.RootElement.ValueKind == JsonValueKind.Object &&
               document.RootElement.TryGetProperty(propertyName, out var property) &&
               property.ValueKind == JsonValueKind.String
            ? property.GetString()?.Trim() ?? "global"
            : "global";
    }

    private static long ReadInt64(string payloadJson, string propertyName)
    {
        using var document = JsonDocument.Parse(
            string.IsNullOrWhiteSpace(payloadJson) ? "{}" : payloadJson);
        return document.RootElement.ValueKind == JsonValueKind.Object &&
               document.RootElement.TryGetProperty(propertyName, out var property) &&
               property.ValueKind == JsonValueKind.Number &&
               property.TryGetInt64(out var value)
            ? value
            : 0;
    }

    private static string ReadRequiredString(string payloadJson, string propertyName)
    {
        using var document = JsonDocument.Parse(
            string.IsNullOrWhiteSpace(payloadJson) ? "{}" : payloadJson);
        return ReadRequiredString(document.RootElement, propertyName);
    }

    private static string ReadRequiredString(JsonElement payload, string propertyName)
    {
        if (payload.ValueKind != JsonValueKind.Object ||
            !payload.TryGetProperty(propertyName, out var property) ||
            property.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(property.GetString()))
        {
            throw new InvalidDataException($"OFCM RPC event payload is missing {propertyName}.");
        }
        return property.GetString()!.Trim();
    }
}
