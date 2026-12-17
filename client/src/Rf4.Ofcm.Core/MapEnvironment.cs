using System.Runtime.CompilerServices;
using System.Text.Json;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

public sealed record MapEnvironment(string? WeatherTemplate, string? OceanRenderer, int WaterRects,
    bool? Fog, float? FogDensity, float? AmbientIntensity, float? ReflectionIntensity)
{
    public bool HasOverrides => Fog.HasValue || FogDensity.HasValue || AmbientIntensity.HasValue || ReflectionIntensity.HasValue;
    private static readonly ConditionalWeakTable<MapContentDefinition, MapEnvironment> Cache = new();
    public static MapEnvironment ForMap(MapContentDefinition map) => Cache.GetValue(map, Parse);

    private static MapEnvironment Parse(MapContentDefinition map)
    {
        InvalidDataException Invalid(string field) => new($"Map '{map.Id}' has invalid {field}.");
        var ocean = map.Properties.GetValueOrDefault("oceanRenderer")?.Trim().ToLowerInvariant();
        if (ocean is not (null or "" or "none" or "crest" or "crest-old"))
            throw Invalid("properties.oceanRenderer");
        using var doc = JsonDocument.Parse(map.DataJson.AsSpan().TrimStart().StartsWith("{") ? map.DataJson : "{}");
        var root = doc.RootElement;
        var weather = MapRoutes.UsesServerTravel(map) && !MapRoutes.IsIndependent(map) ? root.GetProperty("travel").GetProperty("templateLevelKey").GetString() : null;
        var count = 0;
        foreach (var name in new[] { "waterRects", "waterBounds" })
        {
            if (!root.TryGetProperty(name, out var rects)) continue;
            if (rects.ValueKind == JsonValueKind.Object)
            {
                var matches = rects.EnumerateObject().Where(p => p.Name.Equals(MapRoutes.LocationKey(map),
                    StringComparison.OrdinalIgnoreCase)).ToArray();
                if (matches.Length != 1) throw Invalid($"data.{name} for '{MapRoutes.LocationKey(map)}'");
                rects = matches[0].Value;
            }
            if (rects.ValueKind != JsonValueKind.Array) throw Invalid($"data.{name}");
            var i = 0;
            foreach (var rect in rects.EnumerateArray())
            {
                foreach (var key in new[] { "x", "z", "sx", "sz" })
                    if (rect.ValueKind != JsonValueKind.Object || !rect.TryGetProperty(key, out var value) ||
                        value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out var n) || !double.IsFinite(n) ||
                        (key is "sx" or "sz" && n <= 0)) throw Invalid($"data.{name}[{i}].{key}");
                i++;
            }
            if (count == 0) count = i;
        }
        if (!root.TryGetProperty("environment", out var env))
            return new(weather, ocean, count, null, null, null, null);
        if (string.IsNullOrWhiteSpace(map.AssetBundleFile) || env.ValueKind != JsonValueKind.Object ||
            env.EnumerateObject().Any(p => p.Name is not ("fog" or "fogDensity" or "ambientIntensity" or "reflectionIntensity")))
            throw Invalid("data.environment (requires an independent scene and known fields)");
        bool? fog = null;
        if (env.TryGetProperty("fog", out var flag))
        {
            if (flag.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw Invalid("data.environment.fog");
            fog = flag.GetBoolean();
        }
        float? Read(string key, float max)
        {
            if (!env.TryGetProperty(key, out var value)) return null;
            if (value.ValueKind != JsonValueKind.Number || !value.TryGetSingle(out var n) ||
                !float.IsFinite(n) || n < 0 || n > max) throw Invalid($"data.environment.{key}");
            return n;
        }
        return new(weather, ocean, count, fog, Read("fogDensity", 1), Read("ambientIntensity", 8), Read("reflectionIntensity", 1));
    }
}
