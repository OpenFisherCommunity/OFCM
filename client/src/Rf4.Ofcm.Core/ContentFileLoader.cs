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

                var id = RequiredString(entry, "id", relativePath);
                var kind = RequiredString(entry, "kind", relativePath);
                var displayName = OptionalString(entry, "displayName") ?? id;

                switch (kind.Trim().ToLowerInvariant())
                {
                    case "asset":
                        var asset = ParseAsset(id, entry, relativePath);
                        PathSafety.ResolveExistingFile(manifest.DirectoryPath, asset.BundleFile, "bundleFile");
                        registry.RegisterAsset(manifest.Id, asset);
                        break;
                    case "item" when entry.TryGetProperty("systemId", out _) &&
                                       entry.TryGetProperty("categoryId", out _):
                        registry.RegisterItem(manifest.Id, ParseItem(id, displayName, entry, relativePath));
                        break;
                    case "gear":
                        registry.RegisterGear(manifest.Id, ParseGear(id, displayName, entry, relativePath));
                        break;
                    case "map":
                        var map = ParseMap(id, displayName, entry, relativePath);
                        if (!string.IsNullOrWhiteSpace(map.AssetBundleFile))
                        {
                            PathSafety.ResolveExistingFile(manifest.DirectoryPath, map.AssetBundleFile, "assetBundleFile");
                        }
                        registry.RegisterMap(manifest.Id, map);
                        break;
                    case "fish":
                        registry.RegisterFish(manifest.Id, ParseFish(id, displayName, entry, relativePath));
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

    private static ItemContentDefinition ParseItem(
        string id,
        string displayName,
        JsonElement entry,
        string relativePath)
    {
        var systemId = RequiredString(entry, "systemId", relativePath);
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

        var itemId = OptionalString(itemElement, "id") ??
                     throw new InvalidDataException($"Gear item in '{relativePath}' is missing 'id'.");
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

    // Collect counter references during the existing scan, before any resources are patched.
    internal static IEnumerable<MapContentDefinition> DeclaredMaps(ModManifest manifest, CounterRegistration counters, FishModelPlan fish, NativeResourceRegistry resources)
    {
        foreach (var relativePath in manifest.ContentFiles)
        {
            var path = PathSafety.ResolveExistingFile(manifest.DirectoryPath, relativePath, "contentFiles");
            using var file = File.OpenRead(path);
            using var json = JsonDocument.Parse(file, JsonOptions);
            if (json.RootElement.ValueKind != JsonValueKind.Object ||
                !json.RootElement.TryGetProperty("content", out var rows) || rows.ValueKind != JsonValueKind.Array)
                continue;
            foreach (var row in rows.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty("kind", out var kind) ||
                    kind.ValueKind != JsonValueKind.String)
                    continue;
                var type = kind.GetString()?.Trim().ToLowerInvariant();
                if (type != "map")
                {
                    if (type == "asset") resources.Asset(manifest, row);
                    counters.Collect(type, row);
                    fish.Collect(type, row, relativePath);
                    continue;
                }
                string id = RequiredString(row, "id", relativePath);
                yield return ParseMap(id, OptionalString(row, "displayName") ?? id, row, relativePath);
            }
        }
    }

    private static MapContentDefinition ParseMap(
        string id,
        string displayName,
        JsonElement entry,
        string relativePath)
    {
        var properties = new Dictionary<string, string>(ReadProperties(entry, "properties", relativePath), StringComparer.Ordinal);
        foreach (var field in MapRegistration.Fields)
        {
            var top = OptionalString(entry, field);
            properties.TryGetValue(field, out var nested);
            if (top != null && nested != null && MapRegistration.Normalize(top) != MapRegistration.Normalize(nested))
                throw new InvalidDataException($"Map '{id}' has conflicting '{field}' values in '{relativePath}'.");
            if ((top ?? nested) is { } value)
                properties[field] = MapRegistration.Normalize(value);
        }
        string Required(string field) => properties.TryGetValue(field, out var key) && key.Length > 0
            ? key : throw new InvalidDataException($"Map '{id}' requires '{field}' in '{relativePath}'.");
        return new MapContentDefinition(
            id,
            Required("mapKey"),
            displayName,
            Required("sceneName"),
            OptionalString(entry, "assetBundleFile"),
            properties.GetValueOrDefault("sceneAssetPath"),
            OptionalString(entry, "thumbnailAssetId"),
            properties.GetValueOrDefault("serverLocationKey"),
            properties,
            ReadStringArray(entry, "dependencies"),
            ReadRawObjectJson(entry, "data", relativePath));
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

    internal static FishContentDefinition ParseFish(
        string id,
        string displayName,
        JsonElement entry,
        string relativePath)
    {
        return new FishContentDefinition(
            id,
            RequiredString(entry, "fishKey", relativePath),
            displayName,
            OptionalString(entry, "scientificName"),
            ReadStringArray(entry, "mapKeys"),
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
