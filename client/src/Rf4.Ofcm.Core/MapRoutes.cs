using System.Runtime.CompilerServices;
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
        // A built-in scene can share its entire path with a scene in an external bundle.
        bool Eligible(MapContentDefinition map) =>
            scene.BuildIndex < 0 || string.IsNullOrWhiteSpace(map.AssetBundleFile);

        // A full Unity path wins over a coincidental short name in another map.
        var path = Normalize(scene.Path);
        if (path.Length != 0)
        {
            var exact = maps.FirstOrDefault(map => Eligible(map) &&
                path.Equals(Normalize(map.SceneAssetPath), StringComparison.OrdinalIgnoreCase));
            if (exact != null) return exact;
        }
        // A catalog alias is not a scene name.
        if (string.IsNullOrWhiteSpace(scene.Name)) return null;
        var matches = maps.Where(map =>
            Eligible(map) &&
            (path.Length == 0 || string.IsNullOrWhiteSpace(map.SceneAssetPath)) &&
            (string.Equals(map.SceneName, scene.Name, StringComparison.OrdinalIgnoreCase) ||
             (path.Length == 0 && string.Equals(Path.GetFileNameWithoutExtension(Normalize(map.SceneAssetPath)),
                scene.Name, StringComparison.OrdinalIgnoreCase)))).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    public static string LocationKey(MapContentDefinition map) =>
        string.IsNullOrWhiteSpace(map.ServerLocationKey) ? map.MapKey : map.ServerLocationKey;

    private sealed record Travel(IReadOnlyDictionary<uint, MapSpawn> Spawns, bool Independent = false);

    public static bool IsIndependent(MapContentDefinition map) =>
        TravelByMap.GetValue(map, ParseTravel).Independent;

    public static string TravelKey(MapContentDefinition map) =>
        IsIndependent(map) ? map.MapKey : LocationKey(map);
    private static readonly ConditionalWeakTable<MapContentDefinition, Travel> TravelByMap = new();
    private static readonly Travel Local = new(new System.Collections.ObjectModel.ReadOnlyDictionary<uint, MapSpawn>(
        new Dictionary<uint, MapSpawn>()));

    public static bool UsesServerTravel(MapContentDefinition map) =>
        !ReferenceEquals(TravelByMap.GetValue(map, ParseTravel), Local);

    public static IReadOnlyDictionary<uint, MapSpawn> SpotSpawns(MapContentDefinition map) =>
        TravelByMap.GetValue(map, ParseTravel).Spawns;

    private static Travel ParseTravel(MapContentDefinition map)
    {
        // Programmatic maps historically allowed opaque, non-JSON metadata.
        if (!map.DataJson.AsSpan().TrimStart().StartsWith("{")) return Local;
        using var doc = JsonDocument.Parse(map.DataJson);
        var root = doc.RootElement;
        if (!root.TryGetProperty("travel", out var travel))
        {
            if (map.Properties.GetValueOrDefault("travelMode") == "independent")
                throw new InvalidDataException($"Map '{map.Id}' requires data.travel.mode=independent; migrate the legacy travelMode declaration.");
            if (root.TryGetProperty("spotSpawns", out _))
                throw new InvalidDataException($"Map '{map.Id}' requires data.travel for data.spotSpawns.");
            return Local;
        }
        var primary = travel.ValueKind == JsonValueKind.Object && travel.TryGetProperty("mode", out var mode) &&
            mode.ValueKind == JsonValueKind.String && mode.GetString() == "independent";
        var legacy = map.Properties.GetValueOrDefault("travelMode");
        if (primary)
        {
            if (travel.EnumerateObject().Any(p => p.Name is not ("mode" or "defaultSpot")) ||
                legacy is not (null or "independent") || !string.IsNullOrEmpty(map.Properties.GetValueOrDefault("hostLevel")) ||
                map.Properties.GetValueOrDefault("fareSilver") is not (null or "" or "0") ||
                !ValidKey(map.ServerLocationKey ?? "") || map.SceneName != map.MapKey ||
                !Regex.IsMatch(map.MapKey, @"\Alevel_[a-zA-Z0-9_-]{1,90}\z") ||
                !root.TryGetProperty("waterRuntime", out var runtime) || runtime.ValueKind != JsonValueKind.Object ||
                (travel.TryGetProperty("defaultSpot", out var index) &&
                    (index.ValueKind != JsonValueKind.Number || !index.TryGetUInt32(out _))))
                throw new InvalidDataException($"Invalid independent travel for map '{map.Id}': expected a free destination with mapKey=sceneName, serverLocationKey, waterRuntime, and no template or host.");
        }
        else if (legacy == "independent" || travel.ValueKind != JsonValueKind.Object ||
            !travel.TryGetProperty("templateLevelKey", out var template) ||
            template.ValueKind != JsonValueKind.String || !ValidKey(template.GetString()!) ||
            !ValidKey(LocationKey(map)) || !ValidKey(map.SceneName) ||
            string.Equals(template.GetString(), LocationKey(map), StringComparison.OrdinalIgnoreCase) ||
            (travel.TryGetProperty("defaultSpot", out var spot) &&
                (spot.ValueKind != JsonValueKind.Number || !spot.TryGetUInt32(out _))) ||
            travel.EnumerateObject().Any(p => p.Name is not ("templateLevelKey" or "defaultSpot")))
            throw new InvalidDataException($"Map '{map.Id}' requires valid location and scene keys, a distinct data.travel.templateLevelKey and an optional uint32 defaultSpot.");
        var bindings = MapSpawn.Parse(map, root);
        var defaultSpot = travel.TryGetProperty("defaultSpot", out var number) ? number.GetUInt32() : 0;
        if (bindings.Count > 0 && !bindings.ContainsKey(defaultSpot))
            throw new InvalidDataException($"Map '{map.Id}' data.spotSpawns is missing defaultSpot {defaultSpot}.");
        return new Travel(bindings, primary);

        static bool ValidKey(string key) => Regex.IsMatch(key, @"\A[a-zA-Z0-9_][a-zA-Z0-9_.-]{0,127}\z");
    }

    public static bool MatchesTravelResult(MapContentDefinition map, string json, bool eventPayload) =>
        TryReadTravelResult(map, json, eventPayload, out _);

    public static bool TryReadTravelResult(MapContentDefinition map, string json, bool eventPayload, out uint? spot)
    {
        spot = null;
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
            if (result.ValueKind != JsonValueKind.Object ||
                !result.TryGetProperty("level", out var level) || level.ValueKind != JsonValueKind.String ||
                !string.Equals(level.GetString(), TravelKey(map), StringComparison.OrdinalIgnoreCase) ||
                !result.TryGetProperty("scene", out var scene) || scene.ValueKind != JsonValueKind.String ||
                !string.Equals(scene.GetString(), map.SceneName, StringComparison.OrdinalIgnoreCase)) return false;

            // Only the gameserver result can select a spawn. Never infer a spot from a default or POI order.
            if (!result.TryGetProperty("spot", out var number)) return SpotSpawns(map).Count == 0;
            if (number.ValueKind != JsonValueKind.Number || !number.TryGetUInt32(out var confirmed)) return false;
            if (eventPayload && doc.RootElement.TryGetProperty("spot", out var outer) &&
                (outer.ValueKind != JsonValueKind.Number || !outer.TryGetUInt32(out var requested) ||
                 requested != confirmed)) return false;
            var bindings = SpotSpawns(map);
            if (bindings.Count > 0 && !bindings.ContainsKey(confirmed)) return false;
            spot = confirmed;
            return true;
        }
        catch (JsonException) { return false; }
    }

    public static IReadOnlyList<string> ReadStreamedScenePaths(string bundleFile)
    {
        using var stream = File.OpenRead(bundleFile);
        var paths = new List<string>();
        UnityBundleIdentity.Read(stream, bundleFile, paths);
        return paths;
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
