using System.Runtime.CompilerServices;
using System.Text.Json;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

/// <summary>A prefab mounted at an exact, scene-local Transform path.</summary>
public sealed record MapSceneObject(string Id, string AssetId, string AnchorPath)
{
    private static readonly ConditionalWeakTable<MapContentDefinition, IReadOnlyList<MapSceneObject>> Cache = new();

    public static IReadOnlyList<MapSceneObject> ForMap(MapContentDefinition map) => Cache.GetValue(map, Parse);

    private static IReadOnlyList<MapSceneObject> Parse(MapContentDefinition map)
    {
        if (!map.DataJson.AsSpan().TrimStart().StartsWith("{")) return Array.Empty<MapSceneObject>();
        using var doc = JsonDocument.Parse(map.DataJson);
        if (!doc.RootElement.TryGetProperty("sceneObjects", out var rows)) return Array.Empty<MapSceneObject>();
        if (string.IsNullOrWhiteSpace(map.AssetBundleFile) || rows.ValueKind != JsonValueKind.Array)
            throw Invalid("requires an independent scene bundle and an array");

        var items = new List<MapSceneObject>();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var anchors = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in rows.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object || row.EnumerateObject().Count() != 3)
                throw Invalid("expected id, assetId and anchorPath");
            var id = Required(row, "id");
            var assetId = Required(row, "assetId");
            var path = Required(row, "anchorPath");
            if (!ids.Add(id) || id.IndexOfAny(new[] { '/', '\\' }) >= 0)
                throw Invalid($"invalid or duplicate object ID '{id}'");
            if (path.Contains('\\') || path.Split('/').Any(s => string.IsNullOrWhiteSpace(s) || s is "." or ".."))
                throw Invalid($"'{id}' requires a path from a scene root, separated by '/'");
            if (!anchors.Add(path)) throw Invalid($"duplicate anchor '{path}'");
            items.Add(new MapSceneObject(id, assetId, path));
        }
        return items.AsReadOnly();

        InvalidDataException Invalid(string message) => new($"Map '{map.Id}' data.sceneObjects: {message}.");

        string Required(JsonElement row, string key)
        {
            if (!row.TryGetProperty(key, out var value) || value.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(value.GetString()) || value.GetString()!.Any(char.IsControl))
                throw Invalid($"invalid {key}");
            return value.GetString()!;
        }
    }

    // A global GameObject.Find could resolve a persistent object from another map.
    public T Resolve<T>(IEnumerable<T> roots, Func<T, string> name, Func<T, IEnumerable<T>> children)
        where T : class => TransformPath.Resolve(Id, AnchorPath, roots, name, children);
}

public static class TransformPath
{
    public static T Resolve<T>(string id, string path, IEnumerable<T> roots,
        Func<T, string> name, Func<T, IEnumerable<T>> children) where T : class
    {
        T? node = null;
        foreach (var part in path.Split('/'))
        {
            var matches = (node == null ? roots : children(node)).Where(t => name(t) == part).Take(2).ToArray();
            if (matches.Length != 1)
                throw new InvalidDataException($"Object '{id}' needs one '{part}' in '{path}', found {matches.Length}.");
            node = matches[0];
        }
        return node!;
    }
}
