using System.Runtime.CompilerServices;
using System.Text.Json;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

/// <summary>Bind an asset to one existing component of a streamed scene.</summary>
public sealed record MapSceneMedia(string Id, string AssetId, string AnchorPath, string Target,
    bool PlayOnEnter, bool? Loop)
{
    public AssetContentKind AssetKind => Target switch
    {
        "audioSource" => AssetContentKind.AudioClip,
        "image" => AssetContentKind.UiSprite,
        "rawImage" => AssetContentKind.UiTexture,
        _ => throw new InvalidDataException($"Unknown scene media target '{Target}'.")
    };

    private static readonly ConditionalWeakTable<MapContentDefinition, IReadOnlyList<MapSceneMedia>> Cache = new();
    public static IReadOnlyList<MapSceneMedia> ForMap(MapContentDefinition map) => Cache.GetValue(map, Parse);

    private static IReadOnlyList<MapSceneMedia> Parse(MapContentDefinition map)
    {
        if (!map.DataJson.AsSpan().TrimStart().StartsWith("{")) return Array.Empty<MapSceneMedia>();
        using var doc = JsonDocument.Parse(map.DataJson);
        if (!doc.RootElement.TryGetProperty("sceneMedia", out var rows)) return Array.Empty<MapSceneMedia>();
        if (string.IsNullOrWhiteSpace(map.AssetBundleFile) || rows.ValueKind != JsonValueKind.Array)
            throw Invalid("requires an independent scene bundle and an array");

        var bindings = new List<MapSceneMedia>();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var targets = new HashSet<(string, string)>();
        foreach (var row in rows.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object) throw Invalid("expected an object");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var field in row.EnumerateObject())
                if (!seen.Add(field.Name) || field.Name is not ("id" or "assetId" or "anchorPath" or "target" or "loop" or "playOnEnter"))
                    throw Invalid($"unknown or duplicate field '{field.Name}'");
            var id = Required(row, "id");
            var asset = Required(row, "assetId");
            var path = Required(row, "anchorPath");
            var target = Required(row, "target");
            if (!ids.Add(id)) throw Invalid($"duplicate ID '{id}'");
            if (path.Contains('\\') || path.Split('/').Any(p => string.IsNullOrWhiteSpace(p) || p is "." or ".." || p != p.Trim()))
                throw Invalid($"invalid path '{path}' for '{id}'");
            if (target is not ("audioSource" or "image" or "rawImage") || !targets.Add((path, target)))
                throw Invalid($"unknown or duplicate target '{target}' at '{path}'");
            var play = Flag(row, "playOnEnter");
            var loop = Flag(row, "loop");
            if (target != "audioSource" && (play.HasValue || loop.HasValue))
                throw Invalid($"'{id}' accepts audio options only on audioSource");
            bindings.Add(new(id, asset, path, target, play ?? false, loop));
        }
        return bindings.AsReadOnly();

        InvalidDataException Invalid(string detail) => new($"Map '{map.Id}' data.sceneMedia: {detail}.");
        string Required(JsonElement row, string key) =>
            row.TryGetProperty(key, out var prop) && prop.ValueKind == JsonValueKind.String &&
            prop.GetString() is { } s && !string.IsNullOrWhiteSpace(s) && s.Trim() == s && !s.Any(char.IsControl)
                ? s : throw Invalid($"invalid {key}");
        bool? Flag(JsonElement row, string key) => !row.TryGetProperty(key, out var prop) ? null :
            prop.ValueKind is JsonValueKind.True or JsonValueKind.False ? prop.GetBoolean() : throw Invalid($"invalid {key}");
    }
}
