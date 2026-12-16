using System.Collections.Concurrent;
using Rf4.Ofcm.Api;
using Rf4.Ofcm.Core;

namespace Rf4.Ofcm.BepInEx;

internal sealed class BepInExOfcmUiAdapter : IDisposable
{
    private readonly OfcmOverlayUi _ui;
    private readonly Action<string>? _fallback;
    private readonly Func<string, string, string, Task<ModRpcResult>>? _purchase;
    private readonly ConcurrentDictionary<(string Mod, string Shop, string Row), byte> _pending = new();
    private string _shopModId = string.Empty;
    private string _shopId = string.Empty;

    public BepInExOfcmUiAdapter(
        OfcmOverlayUi ui,
        Action<string>? fallback = null,
        Func<string, string, string, Task<ModRpcResult>>? purchase = null)
    {
        _ui = ui ?? throw new ArgumentNullException(nameof(ui));
        _fallback = fallback;
        _purchase = purchase;
        _ui.PurchaseRequested = RequestPurchase;
    }

    public void ShowShop(ModRpcEvent value)
    {
        _shopModId = value.ModId;
        var presentation = OfcmUiPresentationParser.ParseShop(value.PayloadJson);
        _shopId = presentation?.Id ?? string.Empty;
        _ui.ShowShop(value.PayloadJson);
        if (_ui.IsAvailable)
        {
            return;
        }
        if (presentation is null)
        {
            return;
        }
        _fallback?.Invoke(presentation.ChatText);
    }

    public void ShowInteractionPrompt(OfcmInteractionPresentation prompt)
    {
        _ui.ShowInteractionPrompt(prompt);
        if (!_ui.IsAvailable)
        {
            _fallback?.Invoke($"{prompt.Title}: {prompt.Detail}");
        }
    }

    public void ShowNotification(ModRpcEvent value)
    {
        _ui.ShowNotification(value.PayloadJson);
        if (_ui.IsAvailable)
        {
            return;
        }
        var notification = OfcmUiPresentationParser.ParseNotification(value.PayloadJson);
        if (notification is not null)
        {
            _fallback?.Invoke(notification.Message);
        }
    }

    public void ShowChat(ModRpcEvent value)
    {
        var channel = ReadString(value.PayloadJson, "channel");
        var message = ReadString(value.PayloadJson, "message");
        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }
        _ui.ShowNotification($"[{channel}] {message}", 6);
        if (!_ui.IsAvailable)
        {
            _fallback?.Invoke($"[{channel}] {message}");
        }
    }

    public void ShowMapTeleport(string mapId, string sceneName)
    {
        _ui.ShowNotification($"Teleporting to {mapId} ({sceneName})", 3);
        if (!_ui.IsAvailable)
        {
            _fallback?.Invoke($"Teleporting to {mapId} ({sceneName})");
        }
    }

    public void ShowDemo()
    {
        _ui.ShowDemo();
        if (!_ui.IsAvailable)
        {
            _fallback?.Invoke("OFCM native overlay failed. Shop, POI and notification data were generated, but the UI could not be created.");
        }
    }

    private async void RequestPurchase(string itemId)
    {
        if (_purchase is null || string.IsNullOrWhiteSpace(_shopModId) || string.IsNullOrWhiteSpace(_shopId))
        {
            _ui.ShowNotification("OFCM purchase service is unavailable.", 4);
            return;
        }
        // A second click would generate a new RPC ID. Keep the row pending
        // across page changes, and release the original key even after navigation.
        var key = (Mod: _shopModId, Shop: _shopId, Row: itemId);
        if (!_pending.TryAdd(key, 0))
        {
            _ui.ShowNotification("OFCM purchase pending.", 2);
            return;
        }
        try
        {
            var result = await _purchase(key.Mod, key.Shop, key.Row);
            if (result.Ok)
            {
                _ui.ShowNotification("OFCM purchase completed.", 4);
            }
            else
            {
                _ui.ShowNotification($"OFCM purchase failed: {result.Error ?? "unknown error"}", 6);
            }
        }
        catch (Exception exception)
        {
            _ui.ShowNotification($"OFCM purchase failed: {exception.Message}", 6);
        }
        finally
        {
            _pending.TryRemove(key, out _);
        }
    }

    private static string ReadString(string payloadJson, string propertyName)
    {
        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(payloadJson);
            if (document.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object &&
                document.RootElement.TryGetProperty(propertyName, out var property) &&
                property.ValueKind == System.Text.Json.JsonValueKind.String)
            {
                return property.GetString()?.Trim() ?? string.Empty;
            }
        }
        catch (System.Text.Json.JsonException)
        {
        }
        return string.Empty;
    }

    public void Dispose()
    {
        _ui.PurchaseRequested = null;
        _ui.ClearPanels();
    }
}

