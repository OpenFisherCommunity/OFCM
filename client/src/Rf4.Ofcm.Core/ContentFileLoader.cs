using System.Text.Json;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

internal static class PathSafety
{
    public static string ResolveExistingFile(string rootDirectory, string relativePath, string fieldName)
    {
        var root = Path.GetFullPath(rootDirectory);
        var candidate = Path.GetFullPath(Path.Combine(root, relativePath));
        var rootPrefix = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
                         Path.DirectorySeparatorChar;

        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        if (!candidate.StartsWith(rootPrefix, comparison))
        {
            throw new InvalidOperationException(
                $"{fieldName} escapes the mod directory: {relativePath}");
        }

        if (!File.Exists(candidate))
        {
            throw new FileNotFoundException($"{fieldName} not found: {relativePath}", candidate);
        }

        return candidate;
    }
}

internal static class ContentFileLoader
{
    private static readonly JsonDocumentOptions JsonOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip
    };

    public static void Load(ContentRegistry registry, ModManifest manifest)
    {
        var inspected = new Dictionary<string, UnityBundleIdentity?>(StringComparer.Ordinal);
        UnityBundleIdentity? Inspect(string relative, string field)
        {
            var path = PathSafety.ResolveExistingFile(manifest.DirectoryPath, relative, field);
            if (!inspected.TryGetValue(path, out var identity))
                inspected[path] = identity = UnityBundleIdentity.Read(path);
            return identity;
        }

        foreach (var relativePath in manifest.ContentFiles)
        {
            var path = PathSafety.ResolveExistingFile(
                manifest.DirectoryPath,
                relativePath,
                "contentFiles");

            using var stream = File.OpenRead(path);
            using var document = JsonDocument.Parse(stream, JsonOptions);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("content", out var entries) ||
                entries.ValueKind != JsonValueKind.Array)
            {
                throw new InvalidDataException(
                    $"Content file '{relativePath}' must contain a 'content' array.");
            }

            foreach (var entry in entries.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object)
                {
                    throw new InvalidDataException(
                        $"Content file '{relativePath}' contains a non-object entry.");
                }

                var kind = RequiredString(entry, "kind", relativePath);
                var id = ContentId(manifest.Id, kind, entry, relativePath);
                var displayName = OptionalString(entry, "displayName") ?? id;

                switch (kind.Trim().ToLowerInvariant())
                {
                    case "asset":
                        var asset = ParseAsset(id, entry, relativePath);
                        registry.RegisterAsset(manifest.Id, asset, Inspect(asset.BundleFile, "bundleFile"));
                        break;
                    case "item" when !entry.TryGetProperty("id", out _) ||
                                      (entry.TryGetProperty("systemId", out _) && entry.TryGetProperty("categoryId", out _)):
                        registry.RegisterItem(manifest.Id, ParseItem(id, displayName, entry, relativePath));
                        break;
                    case "gear":
                        var gear = ParseGear(manifest.Id, id, displayName, entry, relativePath);
                        // The server emits the embedded item as its own declaration
                        // when either the gear or item omits id. Mirror its duplicate
                        // check so order does not change whether a repeat is accepted.
                        var gearHasExplicitId = entry.TryGetProperty("id", out _);
                        var itemHasExplicitId = entry.TryGetProperty("item", out var itemElement) &&
                            itemElement.ValueKind == JsonValueKind.Object &&
                            itemElement.TryGetProperty("id", out _);
                        if ((!gearHasExplicitId || !itemHasExplicitId) && registry.ContainsItem(gear.Item.Id))
                            throw new InvalidDataException($"Content id is already registered: {gear.Item.Id}");
                        registry.RegisterGear(manifest.Id, gear);
                        break;
                    case "map":
                        var map = ParseMap(manifest.Id, id, displayName, entry, relativePath);
                        registry.RegisterMap(manifest.Id, map, string.IsNullOrWhiteSpace(map.AssetBundleFile)
                            ? null : Inspect(map.AssetBundleFile, "assetBundleFile"));
                        break;
                    case "fish":
                        registry.RegisterFish(manifest.Id, ParseFish(manifest.Id, id, displayName, entry, relativePath));
                        break;
                    default:
                        registry.Register(
                            manifest.Id,
                            id,
                            kind,
                            displayName,
                            ReadProperties(entry, "properties", relativePath),
                            ReadRawObjectJson(entry, "data", relativePath));
                        break;
                }
            }
        }
    }

    // Keep this format in sync with ofcmmod. Array positions and translated names
    // cannot identify saved content when files are reordered or a pack is updated.
    internal static string ContentId(string owner, string kind, JsonElement entry, string path)
    {
        if (entry.TryGetProperty("id", out _)) return RequiredString(entry, "id", path);
        kind = kind.ToLowerInvariant();
        var name = entry.TryGetProperty("localId", out _) ? RequiredString(entry, "localId", path) : kind switch
        {
            "item" => OptionalString(entry, "systemId"),
            "fish" => OptionalString(entry, "fishKey"),
            "map" => OptionalString(entry, "mapKey"),
            "gear" when entry.TryGetProperty("item", out var item) && item.ValueKind == JsonValueKind.Object
                => OptionalString(item, "localId") ?? OptionalString(item, "systemId"),
            _ => null
        };
        if (name?.StartsWith('@') == true) name = name[1..];
        static bool Token(string? value) => !string.IsNullOrEmpty(value) &&
            value.All(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_' or '-');
        var id = $"{owner}.auto.{kind}.{name}";
        if (!Token(kind) || !Token(name) || System.Text.Encoding.UTF8.GetByteCount(id) > 256)
            throw new InvalidDataException($"Cannot derive {kind} id in '{path}'. Supply a stable localId or an explicit id.");
        return id;
    }

    internal static string ContentKey(JsonElement entry, string field, string path)
    {
        if (entry.TryGetProperty(field, out _) || entry.TryGetProperty("id", out _))
            return RequiredString(entry, field, path);
        return "@" + RequiredString(entry, "localId", path).TrimStart('@');
    }

    private static ItemContentDefinition ParseItem(
        string id,
        string displayName,
        JsonElement entry,
        string relativePath)
    {
        var systemId = ContentKey(entry, "systemId", relativePath);
        var categoryId = RequiredInt(entry, "categoryId", relativePath);
        return new ItemContentDefinition(
            id,
            systemId,
            displayName,
            categoryId,
            OptionalString(entry, "configType"),
            OptionalInt(entry, "numericId"),
            OptionalString(entry, "displayNameKey"),
            OptionalString(entry, "descriptionKey"),
            OptionalString(entry, "brandKey"),
            OptionalString(entry, "itemFamilyKey"),
            ReadProperties(entry, "configFields", relativePath),
            ReadStringArray(entry, "assetIds"),
            ReadProperties(entry, "properties", relativePath),
            ReadRawObjectJson(entry, "serverAttributes", relativePath),
            OptionalString(entry, "templateSystemId"));
    }

    private static GearContentDefinition ParseGear(
        string owner,
        string id,
        string displayName,
        JsonElement entry,
        string relativePath)
    {
        var gearKind = RequiredString(entry, "gearKind", relativePath);
        if (!entry.TryGetProperty("item", out var itemElement) || itemElement.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException($"Gear '{id}' must contain an 'item' object in '{relativePath}'.");
        }

        var itemId = ContentId(owner, "item", itemElement, relativePath);
        var itemDisplayName = OptionalString(itemElement, "displayName") ?? displayName;
        var item = ParseItem(itemId, itemDisplayName, itemElement, relativePath);
        return new GearContentDefinition(
            id,
            gearKind,
            displayName,
            item,
            ReadStringArray(entry, "componentItemIds"),
            ReadProperties(entry, "properties", relativePath));
    }

    private static MapContentDefinition ParseMap(
        string owner,
        string id,
        string displayName,
        JsonElement entry,
        string relativePath)
    {
        // Match the server's claimMapAliases rules for shared content files.
        string? MapField(string name, string legacy, bool required = false)
        {
            var value = name == "mapKey" ? ContentKey(entry, name, relativePath) :
                required ? RequiredString(entry, name, relativePath) : OptionalString(entry, name);
            foreach (var section in new[] { "properties", "data" })
            {
                if (!entry.TryGetProperty(section, out var source) || source.ValueKind != JsonValueKind.Object)
                    continue;
                foreach (var key in new[] { name, legacy })
                {
                    if (!source.TryGetProperty(key, out var field) || field.ValueKind == JsonValueKind.Null) continue;
                    if (field.ValueKind != JsonValueKind.String)
                        throw new InvalidDataException($"Map '{id}' requires a string for {name} ({section}.{key}).");
                    var candidate = field.GetString()!.Trim();
                    if (candidate.Length == 0) continue;
                    if (!string.IsNullOrEmpty(value) && value != candidate)
                        throw new InvalidDataException($"Map '{id}' has conflicting {name} ({section}.{key}).");
                    value = candidate;
                }
            }
            return value;
        }

        var key = MapField("mapKey", "map_key")!;
        var mapKey = ContentRegistry.ResolveSystemId(owner, key);
        var properties = ReadProperties(entry, "properties", relativePath);
        var dataJson = ReadRawObjectJson(entry, "data", relativePath);
        if (key != mapKey)
        {
            // Keep duplicated aliases in the handshake consistent with the typed map.
            var scoped = new Dictionary<string, string>(properties, StringComparer.Ordinal);
            var data = dataJson == null ? null : System.Text.Json.Nodes.JsonNode.Parse(dataJson);
            foreach (var alias in new[] { "mapKey", "map_key" })
            {
                if (scoped.GetValueOrDefault(alias)?.Trim() == key) scoped[alias] = mapKey;
                if (data?[alias]?.GetValue<string>().Trim() == key) data[alias] = mapKey;
            }
            properties = scoped;
            dataJson = data?.ToJsonString();
        }
        return new MapContentDefinition(
            id,
            mapKey,
            displayName,
            MapField("sceneName", "scene_name", required: true)!,
            OptionalString(entry, "assetBundleFile"),
            MapField("sceneAssetPath", "scene_asset_path"),
            OptionalString(entry, "thumbnailAssetId"),
            MapField("serverLocationKey", "server_location_key"),
            properties,
            ReadStringArray(entry, "dependencies"),
            dataJson);
    }

    private static AssetContentDefinition ParseAsset(
        string id,
        JsonElement entry,
        string relativePath)
    {
        var kindText = OptionalString(entry, "assetKind") ?? "Generic";
        if (!Enum.TryParse<AssetContentKind>(kindText, ignoreCase: true, out var kind))
        {
            throw new InvalidDataException($"Unknown assetKind '{kindText}' in '{relativePath}'.");
        }

        return new AssetContentDefinition(
            id,
            kind,
            RequiredString(entry, "bundleFile", relativePath),
            RequiredString(entry, "assetPath", relativePath),
            ReadProperties(entry, "properties", relativePath),
            ReadStringArray(entry, "dependencies"),
            OptionalString(entry, "sourceBundle"),
            OptionalString(entry, "sourceAssetId"));
    }

    private static FishContentDefinition ParseFish(
        string owner,
        string id,
        string displayName,
        JsonElement entry,
        string relativePath)
    {
        return new FishContentDefinition(
            id,
            ContentKey(entry, "fishKey", relativePath),
            displayName,
            OptionalString(entry, "scientificName"),
            ReadStringArray(entry, "mapKeys").Select(key => ContentRegistry.ResolveSystemId(owner, key)).ToArray(),
            OptionalDouble(entry, "weight") ?? 1,
            OptionalLong(entry, "minWeightG") ?? 0,
            OptionalLong(entry, "maxWeightG") ?? 0,
            OptionalLong(entry, "trophyWeightG") ?? 0,
            OptionalLong(entry, "trophyLineG") ?? 0,
            OptionalLong(entry, "superTrophyLineG") ?? 0,
            OptionalInt(entry, "rarity") ?? 0,
            OptionalDouble(entry, "lengthK") ?? 0.0355,
            OptionalDouble(entry, "lengthP") ?? 1.0 / 3.0,
            ReadStringArray(entry, "modelAssetIds"),
            ReadStringArray(entry, "baits"),
            ReadProperties(entry, "properties", relativePath));
    }

    private static IReadOnlyDictionary<string, string> ReadProperties(
        JsonElement entry,
        string propertyName,
        string relativePath)
    {
        if (!entry.TryGetProperty(propertyName, out var properties) ||
            properties.ValueKind == JsonValueKind.Null)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        if (properties.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException(
                $"Content '{propertyName}' must be an object in '{relativePath}'.");
        }

        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var property in properties.EnumerateObject())
        {
            result[property.Name] = property.Value.ValueKind switch
            {
                JsonValueKind.String => property.Value.GetString() ?? string.Empty,
                JsonValueKind.Number => property.Value.GetRawText(),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                JsonValueKind.Null => string.Empty,
                _ => throw new InvalidDataException(
                    $"Content property '{property.Name}' must be scalar in '{relativePath}'.")
            };
        }

        return result;
    }

    private static string? ReadRawObjectJson(JsonElement entry, string name, string relativePath)
    {
        if (!entry.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException(
                $"Content '{name}' must be an object in '{relativePath}'.");
        }

        return value.GetRawText();
    }

    private static IReadOnlyList<string> ReadStringArray(JsonElement entry, string name)
    {
        if (!entry.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return Array.Empty<string>();
        }

        if (value.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException($"Content field '{name}' must be an array.");
        }

        return value.EnumerateArray()
            .Where(item => item.ValueKind == JsonValueKind.String)
            .Select(item => item.GetString()?.Trim())
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Cast<string>()
            .ToList();
    }

    private static string RequiredString(JsonElement root, string name, string relativePath)
    {
        var value = OptionalString(root, name);
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidDataException(
                $"Missing required content field '{name}' in '{relativePath}'.");
        }

        return value;
    }

    private static int RequiredInt(JsonElement root, string name, string relativePath)
    {
        var value = OptionalInt(root, name);
        if (!value.HasValue)
        {
            throw new InvalidDataException(
                $"Missing required integer content field '{name}' in '{relativePath}'.");
        }

        return value.Value;
    }

    private static int? OptionalInt(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var result)
            ? result
            : throw new InvalidDataException($"Content field '{name}' must be an integer.");
    }

    private static long? OptionalLong(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var result)
            ? result
            : throw new InvalidDataException($"Content field '{name}' must be an integer.");
    }

    private static double? OptionalDouble(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var result) &&
               double.IsFinite(result)
            ? result
            : throw new InvalidDataException($"Content field '{name}' must be a finite number.");
    }

    private static string? OptionalString(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            throw new InvalidDataException($"Content field '{name}' must be a string.");
        }

        return value.GetString()?.Trim();
    }
}
