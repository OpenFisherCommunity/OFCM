using System.Text.Json;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

public sealed class OfcmShopPresentation
{
    public OfcmShopPresentation(string id, string title, IReadOnlyList<OfcmShopItemPresentation> items)
    {
        Id = id;
        Title = title;
        Items = items;
    }

    public string Id { get; }
    public string Title { get; }
    public IReadOnlyList<OfcmShopItemPresentation> Items { get; }
    public string MapId { get; init; } = "";
    public string PoiId { get; init; } = "";
    public int Page { get; init; }
    public int Pages { get; init; } = 1;
    public string Heading => Pages > 1 ? $"{Title}   {Page + 1} / {Pages}" : Title;
    public string ChatText => $"{Heading} ({Id}) " + string.Join("; ",
        Items.Take(4).Select(item =>
        {
            var key = item.Id.Length == 0 ? "" : $" [{item.Id}]";
            return $"{item.Title}{key} {item.Detail.Split('\n')[0]}";
        }));
}

public sealed class OfcmShopItemPresentation
{
    public OfcmShopItemPresentation(string id, string title, string detail)
    {
        Id = id;
        IconItemId = id;
        Title = title;
        Detail = detail;
    }

    public string Id { get; }
    public string IconItemId { get; init; }
    public string Title { get; }
    public string Detail { get; }
}

public sealed class OfcmInteractionPresentation
{
    public OfcmInteractionPresentation(string title, string detail, double durationSeconds)
    {
        Title = title;
        Detail = detail;
        DurationSeconds = durationSeconds;
    }

    public string Title { get; }
    public string Detail { get; }
    public double DurationSeconds { get; }
}

public sealed class OfcmNotificationPresentation
{
    public OfcmNotificationPresentation(string message, double durationSeconds)
    {
        Message = message;
        DurationSeconds = durationSeconds;
    }

    public string Message { get; }
    public double DurationSeconds { get; }
}

public static class OfcmUiPresentationParser
{
    public static OfcmShopPresentation? ParseShop(string payloadJson)
    {
        if (!TryParseObject(payloadJson, out var root))
        {
            return null;
        }
        var id = ReadString(root, "shopId");
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }
        var title = ReadString(root, "displayName");
        if (string.IsNullOrWhiteSpace(title))
        {
            title = id;
        }

        var items = new List<OfcmShopItemPresentation>();
        if (root.TryGetProperty("data", out var data) &&
            data.ValueKind == JsonValueKind.Object &&
            data.TryGetProperty("items", out var itemArray) &&
            itemArray.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in itemArray.EnumerateArray())
            {
                if (items.Count >= 50)
                {
                    break;
                }
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }
                var itemId = ReadString(item, "id");
                if (itemId.Length == 0) itemId = ReadString(item, "itemId");
                if (itemId.Length == 0) itemId = ReadString(item, "systemId");
                var itemName = ReadString(item, "displayName");
                if (string.IsNullOrWhiteSpace(itemName))
                {
                    itemName = string.IsNullOrWhiteSpace(itemId) ? "Item" : itemId;
                }
                var description = ReadString(item, "description");
                var price = ReadScalar(item, "price");
                var currency = ReadString(item, "currency").ToLowerInvariant();
                if (currency.Length == 0) currency = "silver";
                if (currency is "silver" or "gold" && ReadDouble(item, currency, 0) > 0)
                    price = ReadScalar(item, currency);
                var detail = string.IsNullOrWhiteSpace(price)
                    ? description
                    : string.IsNullOrWhiteSpace(currency) ? $"Price: {price}" : $"Price: {price} {currency}";
                if (!string.IsNullOrWhiteSpace(description) && detail != description)
                {
                    detail += $"\n{description}";
                }
                // Match the server shelf lookup without replacing the purchase row ID.
                var iconItemId = ReadString(item, "itemId");
                if (iconItemId.Length == 0) iconItemId = ReadString(item, "systemId");
                if (iconItemId.Length == 0) iconItemId = itemId;
                items.Add(new OfcmShopItemPresentation(
                    itemId,
                    Truncate(itemName, 96),
                    Truncate(string.IsNullOrWhiteSpace(detail) ? "No description." : detail, 512))
                    { IconItemId = iconItemId });
            }
        }
        var map = ReadString(root, "mapId");
        var poi = ReadString(root, "poiId");
        if (map.Length > 0 && poi.Length > 0 &&
            root.TryGetProperty("page", out var page) && page.ValueKind == JsonValueKind.Number &&
            page.TryGetInt32(out var index) && index >= 0 &&
            root.TryGetProperty("pages", out var pages) && pages.ValueKind == JsonValueKind.Number &&
            pages.TryGetInt32(out var count) && count > index)
            return new OfcmShopPresentation(id, title, items)
                { MapId = map, PoiId = poi, Page = index, Pages = count };
        return new OfcmShopPresentation(id, title, items);
    }

    public static OfcmInteractionPresentation? ParseInteraction(string payloadJson) =>
        TryParseObject(payloadJson, out var root) ? ParseInteraction(root, null) : null;

    public static OfcmInteractionPresentation? ParseInteraction(JsonElement root, MapContentDefinition? map)
    {
        if (root.ValueKind != JsonValueKind.Object) return null;
        var mapId = ReadString(root, "mapId");
        var poiId = ReadString(root, "poiId");
        if (string.IsNullOrWhiteSpace(mapId) || string.IsNullOrWhiteSpace(poiId))
        {
            return null;
        }

        var title = string.Empty;
        var detail = string.Empty;
        if (root.TryGetProperty("properties", out var properties) && properties.ValueKind == JsonValueKind.Object)
        {
            title = ReadString(properties, "displayName");
            detail = ReadString(properties, "prompt");
        }
        // The gateway sends the point's properties, but not its top-level displayName.
        if (string.IsNullOrWhiteSpace(title) && map != null && map.Id == mapId)
        {
            title = map.PointsOfInterest.FirstOrDefault(point => point.Id == poiId)?.DisplayName ?? "";
        }
        if (string.IsNullOrWhiteSpace(title))
        {
            title = ReadString(root, "kind");
        }
        if (string.IsNullOrWhiteSpace(title))
        {
            title = poiId;
        }
        var interaction = ReadString(root, "interaction");
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(detail))
        {
            parts.Add(detail);
        }
        if (!string.IsNullOrWhiteSpace(interaction))
        {
            parts.Add($"Interaction: {interaction}");
        }
        parts.Add($"{mapId}/{poiId}");
        return new OfcmInteractionPresentation(
            Truncate(title, 160),
            Truncate(string.Join("\n", parts), 512),
            10);
    }

    public static OfcmNotificationPresentation? ParseNotification(string payloadJson)
    {
        if (!TryParseObject(payloadJson, out var root))
        {
            return null;
        }
        var message = ReadString(root, "message");
        if (string.IsNullOrWhiteSpace(message))
        {
            return null;
        }
        return new OfcmNotificationPresentation(
            Truncate(message, 512),
            Math.Clamp(ReadDouble(root, "durationSeconds", 5), 1, 30));
    }

    private static bool TryParseObject(string payloadJson, out JsonElement root)
    {
        try
        {
            using var document = JsonDocument.Parse(
                string.IsNullOrWhiteSpace(payloadJson) ? "{}" : payloadJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                root = default;
                return false;
            }
            root = document.RootElement.Clone();
            return true;
        }
        catch (JsonException)
        {
            root = default;
            return false;
        }
    }

    private static string ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()?.Trim() ?? string.Empty
            : string.Empty;

    private static double ReadDouble(JsonElement element, string name, double fallback) =>
        element.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.Number &&
        value.TryGetDouble(out var number)
            ? number
            : fallback;

    private static string ReadScalar(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value))
        {
            return string.Empty;
        }
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString()?.Trim() ?? string.Empty,
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => string.Empty
        };
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength] + "...";
}
