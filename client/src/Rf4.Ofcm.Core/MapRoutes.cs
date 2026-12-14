using System.Text.Json;
using System.Text.RegularExpressions;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

public sealed record PlannedMap(string ModId, MapContentDefinition Map);

/// <summary>Common lookup rules for catalog queries, callbacks and Unity scene loading.</summary>
public static class MapRoutes
{
    public static string Normalize(string? value) => value?.Trim().Replace('\\', '/') ?? "";

    public static IEnumerable<string> Aliases(MapContentDefinition map) =>
        new[] { map.Id, map.MapKey, map.SceneName, map.ServerLocationKey, map.SceneAssetPath }
            .Select(Normalize).Where(key => key.Length != 0).Distinct(StringComparer.OrdinalIgnoreCase);

    public static bool Matches(MapContentDefinition map, string key) =>
        Aliases(map).Contains(Normalize(key), StringComparer.OrdinalIgnoreCase);

    public static MapContentDefinition? Find(IEnumerable<MapContentDefinition> maps, string key) =>
        maps.FirstOrDefault(map => Matches(map, key));

    public static MapContentDefinition? ForScene(IReadOnlyList<MapContentDefinition> maps, SceneSnapshot scene)
    {
        // A full Unity path wins over a coincidental short name in another map.
        var path = Normalize(scene.Path);
        if (path.Length != 0)
        {
            var exact = maps.FirstOrDefault(map =>
                path.Equals(Normalize(map.SceneAssetPath), StringComparison.OrdinalIgnoreCase));
            if (exact != null) return exact;
        }
        var candidate = Find(maps, scene.Name);
        if (candidate == null || path.Length == 0 || string.IsNullOrWhiteSpace(candidate.SceneAssetPath))
            return candidate;
        return null;
    }

    public static string LocationKey(MapContentDefinition map) =>
        string.IsNullOrWhiteSpace(map.ServerLocationKey) ? map.MapKey : map.ServerLocationKey;

    public static bool UsesServerTravel(MapContentDefinition map)
    {
        // Programmatic maps historically allowed opaque, non-JSON metadata.
        if (!map.DataJson.AsSpan().TrimStart().StartsWith("{")) return false;
        using var doc = JsonDocument.Parse(map.DataJson);
        if (doc.RootElement.ValueKind != JsonValueKind.Object ||
            !doc.RootElement.TryGetProperty("travel", out var travel)) return false;
        if (travel.ValueKind != JsonValueKind.Object ||
            !travel.TryGetProperty("templateLevelKey", out var template) ||
            template.ValueKind != JsonValueKind.String || !ValidKey(template.GetString()!) ||
            !ValidKey(LocationKey(map)) || !ValidKey(map.SceneName) ||
            string.Equals(template.GetString(), LocationKey(map), StringComparison.OrdinalIgnoreCase) ||
            (travel.TryGetProperty("defaultSpot", out var spot) &&
                (spot.ValueKind != JsonValueKind.Number || !spot.TryGetUInt32(out _))) ||
            travel.EnumerateObject().Any(p => p.Name is not ("templateLevelKey" or "defaultSpot")))
            throw new InvalidDataException($"Map '{map.Id}' requires valid location and scene keys, a distinct data.travel.templateLevelKey and an optional uint32 defaultSpot.");
        return true;

        static bool ValidKey(string key) => Regex.IsMatch(key, @"\A[a-zA-Z0-9_][a-zA-Z0-9_.-]{0,127}\z");
    }

    public static bool MatchesTravelResult(MapContentDefinition map, string json, bool eventPayload)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var result = doc.RootElement;
            if (result.ValueKind != JsonValueKind.Object) return false;
            if (eventPayload)
            {
                if (!result.TryGetProperty("teleported", out var flag) || flag.ValueKind != JsonValueKind.True ||
                    !result.TryGetProperty("mapId", out var id) || id.ValueKind != JsonValueKind.String ||
                    id.GetString() != map.Id || !result.TryGetProperty("result", out var nested)) return false;
                result = nested;
            }
            return result.ValueKind == JsonValueKind.Object &&
                result.TryGetProperty("level", out var level) && level.ValueKind == JsonValueKind.String &&
                string.Equals(level.GetString(), LocationKey(map), StringComparison.OrdinalIgnoreCase) &&
                result.TryGetProperty("scene", out var scene) && scene.ValueKind == JsonValueKind.String &&
                string.Equals(scene.GetString(), map.SceneName, StringComparison.OrdinalIgnoreCase);
        }
        catch (JsonException) { return false; }
    }

    public static string SelectScenePath(MapContentDefinition map, IEnumerable<string> paths)
    {
        var declared = Normalize(map.SceneAssetPath);
        var name = Normalize(map.SceneName);
        var candidates = paths.Select(Normalize).Where(path => path.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .Where(path => declared.Length > 0
                ? path.Equals(declared, StringComparison.OrdinalIgnoreCase)
                : Path.GetFileNameWithoutExtension(path).Equals(name, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (candidates.Length == 1) return candidates[0];
        var target = declared.Length == 0 ? name : declared;
        throw new InvalidDataException($"Map '{map.Id}' expected one scene matching '{target}' in " +
            $"'{map.AssetBundleFile}', found {candidates.Length}. Check sceneAssetPath and the scene bundle.");
    }
}
