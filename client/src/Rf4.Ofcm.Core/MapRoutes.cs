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
