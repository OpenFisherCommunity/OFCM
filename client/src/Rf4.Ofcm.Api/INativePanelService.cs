using System.Globalization;
using System.Text.Json;

namespace Rf4.Ofcm.Api;

public enum NativePanelKind
{
    Unknown = 0,
    Shop,
    FishMarket,
    Cafe,
    Workshop,
    ShopWorkshopStore,
    ShopWorkshopRepair
}

public sealed class NativePanelRequest
{
    public NativePanelRequest(
        NativePanelKind kind,
        string gameObjectId,
        string? sceneName = null,
        string? typeName = null,
        string? idMember = null,
        string? methodName = null,
        string? actionTypeName = null)
    {
        Kind = kind;
        GameObjectId = gameObjectId.Trim();
        SceneName = NullIfWhiteSpace(sceneName);
        TypeName = NullIfWhiteSpace(typeName);
        IdMember = NullIfWhiteSpace(idMember);
        MethodName = NullIfWhiteSpace(methodName);
        ActionTypeName = NullIfWhiteSpace(actionTypeName);
    }

    public NativePanelKind Kind { get; }
    public string GameObjectId { get; }
    public string? SceneName { get; }
    public string? TypeName { get; }
    public string? IdMember { get; }
    public string? MethodName { get; }
    public string? ActionTypeName { get; }

    public static bool TryParse(
        string? json,
        out NativePanelRequest? request,
        out string? error)
    {
        request = null;
        error = null;
        if (string.IsNullOrWhiteSpace(json))
        {
            error = "native panel payload is empty";
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                error = "native panel payload must be an object";
                return false;
            }

            var kindText = ReadString(root, "kind");
            if (!Enum.TryParse<NativePanelKind>(kindText, ignoreCase: true, out var kind) ||
                kind == NativePanelKind.Unknown)
            {
                error = $"unsupported native panel kind: {kindText}";
                return false;
            }

            var gameObjectId = ReadString(root, "gameObjectId");
            if (string.IsNullOrWhiteSpace(gameObjectId))
            {
                error = "native panel gameObjectId is required";
                return false;
            }

            request = new NativePanelRequest(
                kind,
                gameObjectId,
                ReadString(root, "sceneName"),
                ReadString(root, "typeName"),
                ReadString(root, "idMember"),
                ReadString(root, "methodName"),
                ReadString(root, "actionTypeName"));
            return true;
        }
        catch (JsonException exception)
        {
            error = $"invalid native panel payload: {exception.Message}";
            return false;
        }
    }

    public static bool TryParse(
        JsonElement parent,
        string propertyName,
        out NativePanelRequest? request,
        out string? error)
    {
        request = null;
        error = null;
        if (parent.ValueKind != JsonValueKind.Object ||
            !parent.TryGetProperty(propertyName, out var value))
        {
            error = $"missing {propertyName}";
            return false;
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            return TryParse(value.GetString(), out request, out error);
        }
        if (value.ValueKind == JsonValueKind.Object)
        {
            return TryParse(value.GetRawText(), out request, out error);
        }

        error = $"{propertyName} must be an object or JSON string";
        return false;
    }

    private static string ReadString(JsonElement root, string propertyName) =>
        root.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()?.Trim() ?? string.Empty
            : string.Empty;

    private static string? NullIfWhiteSpace(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed class NativePanelResult
{
    public NativePanelResult(
        bool opened,
        NativePanelKind kind,
        string gameObjectId,
        string? openedTypeName = null,
        string? error = null)
    {
        Opened = opened;
        Kind = kind;
        GameObjectId = gameObjectId;
        OpenedTypeName = openedTypeName;
        Error = error;
    }

    public bool Opened { get; }
    public NativePanelKind Kind { get; }
    public string GameObjectId { get; }
    public string? OpenedTypeName { get; }
    public string? Error { get; }
}

public interface INativePanelService
{
    bool IsAvailable { get; }
    string StatusMessage { get; }

    Task<NativePanelResult> OpenAsync(
        NativePanelRequest request,
        CancellationToken cancellationToken = default);
}