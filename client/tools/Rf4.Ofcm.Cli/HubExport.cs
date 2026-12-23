#if !PLAYER
using System.Text.Json;
using System.Text.Json.Nodes;
using Rf4.Ofcm.Core;

// RF4 Hub indexes public content before OFCM starts. Older versions require
// explicit IDs, including in packages that use the SDK's local-name syntax.
internal static class HubExport
{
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
        if (mod.Id.EndsWith('.') || name.Length > 100 || mod.Version.Length > 60)
            throw new InvalidDataException("RF4 Hub requires an ID without a trailing dot, a name up to 100 characters and a version up to 60.");
        if (input.RootElement.TryGetProperty("contentFiles", out var legacy) &&
            legacy.ValueKind == JsonValueKind.Array && legacy.GetArrayLength() > 0)
            throw new InvalidDataException("Move top-level contentFiles to client.contentFiles for RF4 Hub.");
        if (mod.Server?.Enabled == true && (!input.RootElement.GetProperty("server").TryGetProperty("enabled", out var enabled) ||
            enabled.ValueKind != JsonValueKind.True))
            throw new InvalidDataException("RF4 Hub requires server.enabled=true.");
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
