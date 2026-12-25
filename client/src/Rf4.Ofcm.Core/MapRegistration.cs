using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

/// <summary>Validate the entire enabled map set before patching assets or starting any map code.</summary>
internal static class MapRegistration
{
    internal static readonly string[] Fields =
    {
        "mapKey", "sceneName", "serverLocationKey", "sceneAssetPath",
        "navigationKey", "waterKey", "waterId", "placeKey", "travelId", "mapId"
    };

    internal static string Normalize(string value) => value.Trim().Replace('\\', '/');

    internal static HashSet<string> Aliases(string id, IReadOnlyDictionary<string, string> properties)
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Normalize(id) };
        foreach (var field in Fields)
            if (properties.TryGetValue(field, out var value) && !string.IsNullOrWhiteSpace(value))
                keys.Add(Normalize(value));
        return keys;
    }

    internal static string Conflict(string alias, string left, string right) =>
        $"OFCM map key conflict: '{alias}' is used by '{left}' and '{right}'.";

    internal static IReadOnlyList<OfcmIssue> Check(IEnumerable<ModManifest> manifests, List<MapMedia>? output = null, FishModelPlan? fish = null, NativeResourceRegistry? resources = null)
    {
        fish ??= new FishModelPlan();
        resources ??= new NativeResourceRegistry();
        var issues = new List<OfcmIssue>();
        var papers = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        var aliases = new Dictionary<string, (string Owner, string Id)>(StringComparer.OrdinalIgnoreCase);
        var scenes = new List<(string Owner, string Name, string Path)>();
        var maps = new List<(string Owner, MapContentDefinition Map)>();
        foreach (var manifest in manifests)
        {
            if (manifest.Native is { } native)
            {
                foreach (var s in native.ManagedScenes)
                    scenes.Add((manifest.Id, Normalize(s.SceneName), Normalize(s.SceneAssetPath)));
                foreach (var s in native.BuildScenes)
                    scenes.Add((manifest.Id, Normalize(s.SceneName), Normalize(s.SceneAssetPath)));
            }
            try
            {
                var counters = new CounterRegistration();
                resources.Native(manifest);
                foreach (var map in ContentFileLoader.DeclaredMaps(manifest, counters, fish, resources))
                {
                    var keys = Aliases(map.Id, ContentRegistry.BuildMapProperties(map));
                    foreach (var key in keys)
                    {
                        if (aliases.TryGetValue(key, out var other))
                        {
                            issues.Add(new OfcmIssue("map-registration", Conflict(key, other.Id, map.Id), manifest.Id));
                            break;
                        }
                        aliases.Add(key, (manifest.Id, map.Id));
                    }
                    maps.Add((manifest.Id, map));
                    counters.AddMap(map);
                    fish.AddMap(manifest, map);
                    if (MapMedia.Read(manifest,map) is { } entry)
                    {
                        if (entry.Paper is { } paper && !papers.TryAdd(paper.SystemId,map.Id))
                            throw new InvalidDataException(Conflict(paper.SystemId,papers[paper.SystemId],map.Id));
                        resources.Map(manifest.Id, entry);
                        output?.Add(entry);
                    }
                }
                counters.Validate();
                fish.FinishOwner(manifest);
            }
            catch (Exception error) when (error is InvalidDataException or ArgumentException or InvalidOperationException or System.Text.Json.JsonException or IOException or UnauthorizedAccessException)
            {
                fish.ResetOwner();
                issues.Add(new OfcmIssue("map-registration", error.Message, manifest.Id, error));
            }
        }
        foreach (var scene in scenes)
        {
            foreach (var name in new[] { scene.Name, scene.Path })
                if (aliases.TryGetValue(name, out var other) && other.Owner != scene.Owner)
                    issues.Add(new OfcmIssue("map-registration", Conflict(name, other.Id, scene.Owner), scene.Owner));
        }
        foreach (var (owner,map) in maps)
        {
            var name = Normalize(map.SceneName);
            var path = Normalize(map.SceneAssetPath ?? "");
            foreach (var scene in scenes.Where(s => s.Owner == owner))
            {
                bool sameName = StringComparer.OrdinalIgnoreCase.Equals(scene.Name, name);
                bool samePath = StringComparer.OrdinalIgnoreCase.Equals(scene.Path, path);
                if ((sameName || samePath) && !(scene.Name == name && scene.Path == path))
                    issues.Add(new OfcmIssue("map-registration",
                        $"Map '{map.Id}' has inconsistent native scene name or path for '{scene.Name}'.", owner));
            }
        }
        fish.CheckMaps(issues);
        return issues;
    }
}
