using System.Text.Json;

namespace Rf4.Ofcm.Api;

public sealed class MapPointOfInterestDefinition
{
    public MapPointOfInterestDefinition(
        string id,
        string kind,
        string displayName,
        double positionX,
        double positionY,
        double positionZ,
        double rotationX,
        double rotationY,
        double rotationZ,
        double rotationW,
        string? interaction,
        IReadOnlyDictionary<string, string>? properties,
        string dataJson)
    {
        Id = id;
        Kind = kind;
        DisplayName = displayName;
        PositionX = positionX;
        PositionY = positionY;
        PositionZ = positionZ;
        RotationX = rotationX;
        RotationY = rotationY;
        RotationZ = rotationZ;
        RotationW = rotationW;
        Interaction = interaction;
        Properties = properties ?? new Dictionary<string, string>(StringComparer.Ordinal);
        DataJson = dataJson;
    }

    public string Id { get; }
    public string Kind { get; }
    public string DisplayName { get; }
    public double PositionX { get; }
    public double PositionY { get; }
    public double PositionZ { get; }
    public double RotationX { get; }
    public double RotationY { get; }
    public double RotationZ { get; }
    public double RotationW { get; }
    public string? Interaction { get; }
    public IReadOnlyDictionary<string, string> Properties { get; }
    public string DataJson { get; }

    public static IReadOnlyList<MapPointOfInterestDefinition> Parse(string? dataJson)
    {
        if (string.IsNullOrWhiteSpace(dataJson))
        {
            return Array.Empty<MapPointOfInterestDefinition>();
        }

        try
        {
            using var document = JsonDocument.Parse(dataJson);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("pointsOfInterest", out var points) ||
                points.ValueKind != JsonValueKind.Array)
            {
                return Array.Empty<MapPointOfInterestDefinition>();
            }

            var result = new List<MapPointOfInterestDefinition>();
            foreach (var point in points.EnumerateArray())
            {
                if (point.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var id = ReadString(point, "id");
                if (string.IsNullOrWhiteSpace(id))
                {
                    continue;
                }

                var position = ReadNumbers(point, "position", 3);
                var rotation = ReadNumbers(point, "rotation", 4, 0, 0, 0, 1);
                var properties = ReadProperties(point);
                result.Add(new MapPointOfInterestDefinition(
                    id,
                    ReadString(point, "kind"),
                    ReadString(point, "displayName"),
                    position[0], position[1], position[2],
                    rotation[0], rotation[1], rotation[2], rotation[3],
                    NullIfWhiteSpace(ReadString(point, "interaction")),
                    properties,
                    point.GetRawText()));
            }

            return result;
        }
        catch (JsonException)
        {
            return Array.Empty<MapPointOfInterestDefinition>();
        }
    }

    private static string ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()?.Trim() ?? string.Empty
            : string.Empty;

    private static string? NullIfWhiteSpace(string value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;

    private static double[] ReadNumbers(JsonElement element, string name, int count, params double[] defaults)
    {
        var result = new double[count];
        for (var i = 0; i < count; i++)
        {
            result[i] = i < defaults.Length ? defaults[i] : 0;
        }

        if (!element.TryGetProperty(name, out var values) || values.ValueKind != JsonValueKind.Array)
        {
            return result;
        }

        var index = 0;
        foreach (var value in values.EnumerateArray())
        {
            if (index >= count)
            {
                break;
            }
            if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number))
            {
                result[index] = number;
            }
            index++;
        }
        return result;
    }

    private static IReadOnlyDictionary<string, string> ReadProperties(JsonElement element)
    {
        if (!element.TryGetProperty("properties", out var properties) ||
            properties.ValueKind != JsonValueKind.Object)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var property in properties.EnumerateObject())
        {
            result[property.Name] = property.Value.ValueKind switch
            {
                JsonValueKind.String => property.Value.GetString() ?? string.Empty,
                JsonValueKind.Number => property.Value.GetRawText(),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                JsonValueKind.Null => string.Empty,
                _ => property.Value.GetRawText()
            };
        }
        return result;
    }
}

public sealed class MapSceneReadyContext
{
    public MapSceneReadyContext(
        MapContentDefinition map,
        SceneSnapshot scene,
        IReadOnlyList<MapPointOfInterestDefinition> pointsOfInterest)
    {
        Map = map;
        Scene = scene;
        PointsOfInterest = pointsOfInterest;
    }

    public MapContentDefinition Map { get; }
    public SceneSnapshot Scene { get; }
    public IReadOnlyList<MapPointOfInterestDefinition> PointsOfInterest { get; }
}

public interface IMapRuntimeService
{
    IReadOnlyList<MapPointOfInterestDefinition> GetPointsOfInterest(string mapIdOrKey);
    IDisposable RegisterSceneReadyHandler(string? mapIdOrKey, Action<MapSceneReadyContext> handler);
    Task<ModRpcResult> TeleportAsync(string mapIdOrKey, CancellationToken cancellationToken = default);
    Task<ModRpcResult> TeleportToSpotAsync(string mapIdOrKey, uint spot, CancellationToken cancellationToken = default) =>
        Task.FromResult(new ModRpcResult(false, "{}", "Spot travel unavailable."));
    Task<ModRpcResult> InteractAsync(
        string mapIdOrKey,
        string pointOfInterestId,
        CancellationToken cancellationToken = default);
}
