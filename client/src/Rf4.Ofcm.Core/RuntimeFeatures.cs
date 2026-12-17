using System.Text.Json;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

/// <summary>Built-in functionality, distinct from privileges requested by a mod.</summary>
public static class RuntimeFeatures
{
    public static IReadOnlyList<string> Client { get; } = Array.AsReadOnly(new[]
    {
        "content.provider@1", "content.registry@1", "map.primary@1", "placement.fish@1",
        "placement.item@1", "vehicle.seat@1", "water.services@1"
    });

    public static IReadOnlyList<string> Server { get; } = Array.AsReadOnly(new[]
    {
        "map.primary@1", "placement.fish@1", "placement.item@1", "vehicle.seat@1",
        "water.habitat@1", "water.services@1"
    });

    public static OfcmRuntimeRequirements Resolve(ModManifest mod, IEnumerable<ContentDefinition> entries)
    {
        var client = new SortedSet<string>(mod.RequiresRuntime.Client, StringComparer.Ordinal);
        var server = new SortedSet<string>(mod.RequiresRuntime.Server, StringComparer.Ordinal);
        var current = ManifestValidation.TryParseVersion(mod.ApiVersion, out var v) && v.Major == 0 && v.Minor == 9;

        void Both(string key)
        {
            client.Add(key);
            server.Add(key);
        }
        foreach (var row in entries.Where(row => row.OwnerModId == mod.Id))
        {
            if (row.Kind == "item" && row.Properties.GetValueOrDefault("exportItem") == "true")
                Both("placement.item@1");
            if (current && row.Kind == "fish" && row.Properties.GetValueOrDefault("exportFish") == "true")
                Both("placement.fish@1");
            if (row.Kind != "map" || !row.DataJson.AsSpan().TrimStart().StartsWith("{")) continue;
            using var doc = JsonDocument.Parse(row.DataJson);
            var map = doc.RootElement;
            if (!map.TryGetProperty("travel", out var travel) || travel.ValueKind != JsonValueKind.Object ||
                !travel.TryGetProperty("mode", out var mode) || mode.ValueKind != JsonValueKind.String ||
                mode.GetString() != "independent") continue;
            Both("map.primary@1");
            server.Add("water.habitat@1");
            if (map.TryGetProperty("waterRuntime", out var water) && water.ValueKind == JsonValueKind.Object)
            {
                if (water.TryGetProperty("transport", out var fleet) && fleet.ValueKind == JsonValueKind.Object)
                    Both("vehicle.seat@1");
                if (water.TryGetProperty("services", out var shops) && shops.ValueKind == JsonValueKind.Object)
                    Both("water.services@1");
            }
        }
        if (!current && client.Count + server.Count > 0)
            throw new InvalidDataException($"{mod.Id}: requiresRuntime needs apiVersion 0.9.0 or newer.");
        if (server.Count > 0 && mod.Server?.Enabled != true)
            throw new InvalidDataException($"{mod.Id}: requiresRuntime.server requires an enabled server part.");
        foreach (var name in client)
            if (!Client.Contains(name)) throw new InvalidDataException($"{mod.Id}: unsupported requiresRuntime.client '{name}'.");
        foreach (var name in server)
            if (!Server.Contains(name)) throw new InvalidDataException($"{mod.Id}: unsupported requiresRuntime.server '{name}'.");
        return new OfcmRuntimeRequirements(client.ToArray(), server.ToArray());
    }
}
