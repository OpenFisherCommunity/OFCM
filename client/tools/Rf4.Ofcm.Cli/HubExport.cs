#if !PLAYER
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Rf4.Ofcm.Core;

// RF4 Hub indexes public content before OFCM starts. Older versions require
// explicit IDs, including in packages that use the SDK's local-name syntax.
internal static class HubExport
{
    private static readonly Regex HubIdPattern = new(@"\A[a-z0-9][a-z0-9._-]{2,127}\z", RegexOptions.CultureInvariant);
    private static readonly Regex HubFeaturePattern = new(@"\A[a-z][a-z0-9._-]*@[1-9][0-9]*\z", RegexOptions.CultureInvariant);

    private static bool ValidHubId(string? value) =>
        value is { Length: >= 3 and <= 128 } && !value.EndsWith('.') && HubIdPattern.IsMatch(value);

    private static bool ValidHubFeature(string? value) =>
        value is { Length: > 2 and <= 96 } && HubFeaturePattern.IsMatch(value);

    private static void ValidateHubIds(JsonElement manifest)
    {
        foreach (var field in new[] { "dependencies", "loadAfter" })
        {
            if (!manifest.TryGetProperty(field, out var list)) continue;
            if (list.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException($"RF4 Hub requires {field} to be an array of IDs.");
            foreach (var item in list.EnumerateArray())
                if (item.ValueKind != JsonValueKind.String || !ValidHubId(item.GetString()))
                    throw new InvalidDataException($"RF4 Hub requires valid IDs in {field} (3-128 lowercase letters, digits, '.', '_' or '-', no trailing dot).");
        }
    }

    private static void ValidateHubRequirements(ModManifest mod, JsonElement manifest)
    {
        if (!manifest.TryGetProperty("requiresRuntime", out var rule)) return;
        if (rule.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("RF4 Hub requires requiresRuntime to be an object.");
        var client = 0;
        var server = 0;
        foreach (var side in rule.EnumerateObject())
        {
            if (side.Name is not ("client" or "server"))
                throw new InvalidDataException("RF4 Hub requires requiresRuntime keys to be client or server.");
            if (side.Value.ValueKind != JsonValueKind.Array || side.Value.GetArrayLength() > 32)
                throw new InvalidDataException($"RF4 Hub requires requiresRuntime.{side.Name} to be an array of at most 32 feature names.");
            foreach (var row in side.Value.EnumerateArray())
            {
                var feature = row.ValueKind == JsonValueKind.String ? row.GetString()?.Trim() : null;
                if (!ValidHubFeature(feature))
                    throw new InvalidDataException($"RF4 Hub requires valid runtime features in requiresRuntime.{side.Name}.");
                if (side.Name == "client") client++;
                else server++;
            }
        }
        if (client + server == 0) return;
        var apiVersion = manifest.TryGetProperty("apiVersion", out var api) && api.ValueKind == JsonValueKind.String ? api.GetString() : null;
        if (apiVersion != "0.9.0")
            throw new InvalidDataException("RF4 Hub requires apiVersion 0.9.0 when requiresRuntime is used.");
        if (server > 0 && mod.Server?.Enabled != true)
            throw new InvalidDataException("RF4 Hub requires an enabled server section for requiresRuntime.server.");
    }

    internal static int Materialize(ModManifest mod)
    {
        var manifest = Path.Combine(mod.DirectoryPath, "mod.json");
        if (new FileInfo(manifest).Length > 1048576)
            throw new InvalidDataException("RF4 Hub requires mod.json to be at most 1 MiB.");
        using var input = JsonDocument.Parse(File.ReadAllBytes(manifest));
        var hasClient = input.RootElement.TryGetProperty("client", out var client) &&
            client.ValueKind == JsonValueKind.Object && mod.Client?.Enabled == true;
        if (!hasClient && mod.Server?.Enabled != true)
            throw new InvalidDataException("RF4 Hub requires an enabled client or server section.");
        if (mod.EntryAssembly != null && (!hasClient || !client.TryGetProperty("entry", out var entry) ||
            entry.GetString() != mod.EntryAssembly))
            throw new InvalidDataException("RF4 Hub requires the managed entry in client.entry.");
        if (hasClient && client.TryGetProperty("requiredFiles", out var required) &&
            (required.GetArrayLength() > 4096 || required.EnumerateArray().Any(f => f.GetString()!.Contains('\\')) ||
             mod.Client!.RequiredFiles.Distinct(StringComparer.OrdinalIgnoreCase).Count() != required.GetArrayLength()))
            throw new InvalidDataException("RF4 Hub requires at most 4096 distinct client.requiredFiles paths using '/'.");
        var name = input.RootElement.TryGetProperty("name", out var title) ? title.GetString() ?? mod.Id : mod.Id;
        var rawId = input.RootElement.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String ? id.GetString() : null;
        if (!ValidHubId(rawId) || name.Length > 100 || mod.Version.Length > 60)
            throw new InvalidDataException("RF4 Hub requires an ID matching [a-z0-9][a-z0-9._-]{2,127} without a trailing dot, a name up to 100 characters and a version up to 60.");
        ValidateHubIds(input.RootElement);
        if (input.RootElement.TryGetProperty("contentFiles", out var legacy) &&
            legacy.ValueKind == JsonValueKind.Array && legacy.GetArrayLength() > 0)
            throw new InvalidDataException("Move top-level contentFiles to client.contentFiles for RF4 Hub.");
        if (mod.Server?.Enabled == true && (!input.RootElement.GetProperty("server").TryGetProperty("enabled", out var enabled) ||
            enabled.ValueKind != JsonValueKind.True))
            throw new InvalidDataException("RF4 Hub requires server.enabled=true.");
        ValidateHubRequirements(mod, input.RootElement);
        var count = 0;
        var serverFiles = (mod.Server?.ContentFiles ?? []).Select(Resolve).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string Resolve(string relative) => PathSafety.ResolveExistingFile(mod.DirectoryPath, relative, "contentFiles");
        foreach (var path in mod.ContentFiles.Select(Resolve).Concat(serverFiles).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var root = JsonNode.Parse(File.ReadAllBytes(path))?.AsObject();
            if (root?["content"] is not JsonArray content)
                throw new InvalidDataException($"RF4 Hub requires a content array in {path}.");
            var changed = false;
            var rows = new JsonArray();
            foreach (var node in content)
            {
                var row = node!.AsObject();
                var kind = row["kind"]!.GetValue<string>().Trim().ToLowerInvariant();
                bool generated = !row.ContainsKey("id");
                Expand(row, kind);
                if (kind == "gear" && row["item"] is JsonObject item)
                {
                    var generatedItem = !item.ContainsKey("id");
                    Expand(item, "item");
                    if (serverFiles.Contains(path) && (generated || generatedItem))
                    {
                        // Old server installers read standalone items, not gear.item.
                        var separate = item.DeepClone().AsObject();
                        separate["kind"] = "item";
                        separate["displayName"] ??= row["displayName"]?.DeepClone() ?? row["id"]!.DeepClone();
                        rows.Add(separate);
                    }
                }
                if (row["id"]?.GetValue<string>().Length is not (> 0 and <= 256))
                    throw new InvalidDataException($"RF4 Hub requires a valid content ID in {path}.");
                rows.Add(row.DeepClone());
            }
            if (changed)
            {
                root["content"] = rows;
                File.WriteAllText(path, root.ToJsonString());
            }

            void Expand(JsonObject row, string kind)
            {
                var auto = !row.ContainsKey("id");
                if (!auto && kind is not ("map" or "fish")) return;
                var entry = JsonSerializer.SerializeToElement(row);
                if (auto)
                {
                    row["id"] = ContentFileLoader.ContentId(mod.Id, kind, entry, path);
                    var field = kind switch { "item" => "systemId", "fish" => "fishKey", "map" => "mapKey", _ => null };
                    if (field != null) row[field] = ContentFileLoader.ContentKey(entry, field, path);
                    count++;
                    changed = true;
                }
                if (kind == "map" && row["mapKey"]?.GetValue<string>().Trim() is { } key && key.StartsWith('@'))
                {
                    var resolved = ContentRegistry.ResolveSystemId(mod.Id, key);
                    row["mapKey"] = resolved;
                    changed = true;
                    foreach (var section in new[] { "properties", "data" })
                    foreach (var alias in new[] { "mapKey", "map_key" })
                        if (row[section]?[alias]?.GetValue<string>().Trim() == key) row[section]![alias] = resolved;
                }
                if (kind == "fish" && row["mapKeys"] is JsonArray maps)
                    for (var i = 0; i < maps.Count; i++)
                        if (maps[i]?.GetValue<string>()?.Trim() is { } name && name.StartsWith('@'))
                        {
                            maps[i] = ContentRegistry.ResolveSystemId(mod.Id, name);
                            changed = true;
                        }
            }
        }
        return count;
    }
}
#endif
