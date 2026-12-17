using System.Text.Json;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

// Validate after all declarations have been registered. Native IDs are
// checked against the actual static catalog on the server before entry.
internal static class WaterHabitats
{
    public static void Validate(MapContentDefinition map, string owner, IReadOnlyDictionary<string, string> fishOwners)
    {
        try { Read(map, owner, fishOwners); }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or FormatException or JsonException)
        {
            throw new InvalidDataException($"Malformed habitat in '{map.Id}'.", ex);
        }
    }

    private static void Read(MapContentDefinition map, string owner, IReadOnlyDictionary<string, string> fishOwners)
    {
        using var doc = JsonDocument.Parse(map.DataJson);
        var root = doc.RootElement;
        if (!root.TryGetProperty("fishRoster", out var rows) || rows.ValueKind != JsonValueKind.Array ||
            !rows.EnumerateArray().Any(r => r.ValueKind == JsonValueKind.Object && r.TryGetProperty("habitat", out _)))
            return;
        var keys = new HashSet<string>(StringComparer.Ordinal);
        if (rows.GetArrayLength() > 256)
            throw new InvalidDataException("A water can declare at most 256 habitats.");
        foreach (var row in rows.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty("habitat", out var p))
                throw new InvalidDataException("Every species in a mixed water needs a habitat.");
            var key = row.GetProperty("fishKey").GetString()!;
            var source = p.GetProperty("source").GetString();
            var imported = row.TryGetProperty("providerModId", out var provider);
            // Imported keys are checked against direct dependencies and exported definitions
            // in ValidateFishProviders, including when this is a single-package inspection.
            var custom = fishOwners.TryGetValue(key, out var mod);
            var depth = p.GetProperty("depthM").EnumerateArray().Select(n => n.GetDouble()).ToArray();
            var activity = p.GetProperty("activity").EnumerateArray().Select(n => n.GetDouble()).ToArray();
            if (string.IsNullOrWhiteSpace(key) || !keys.Add(key) ||
                row.GetProperty("weight").GetDouble() is <= 0 or > 1e6 ||
                (source == "pack" ? (imported ? custom && mod != provider.GetString()?.Trim() : mod != owner) : source != "native" || custom || imported) ||
                depth.Length != 2 || depth[0] < 0 || depth[1] <= depth[0] || depth[1] > 300 ||
                activity.Length != 6 || activity.Any(n => n is < .05 or > 5) ||
                p.GetProperty("rainFactor").GetDouble() is < .1 or > 5)
                throw new InvalidDataException($"Invalid habitat for '{key}' in '{map.Id}'.");
        }
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var zone in root.GetProperty("waterRuntime").GetProperty("zones").EnumerateArray())
        {
            var weights = zone.GetProperty("weights").EnumerateObject();
            if (!weights.Any()) throw new InvalidDataException("Empty habitat zone.");
            foreach (var weight in weights)
            {
                if (!keys.Contains(weight.Name) || weight.Value.GetDouble() is <= 0 or > 100)
                    throw new InvalidDataException("Invalid habitat zone entry: " + weight.Name);
                seen.Add(weight.Name);
            }
        }
        if (!keys.SetEquals(seen)) throw new InvalidDataException("Some species have no habitat.");
    }
}
