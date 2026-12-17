using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

internal static class ContentManifestBuilder
{
    // 0.8 server policies can pin both the combined and the per-package digest.
    // A host upgrade alone must not change that contract for legacy packages.
    private const string LegacyDigestVersion = "0.8.0";

    private static bool Legacy(LoadedModInfo mod) =>
        ManifestValidation.TryParseVersion(mod.Manifest.ApiVersion, out var version) && version.Minor < 9;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false
    };

    public static OfcmContentManifest Build(
        IContentCatalog catalog,
        IChatCommandRegistry chat,
        IReadOnlyList<LoadedModInfo> loadedMods)
    {
        var content = catalog.All
            .OrderBy(definition => definition.Id, StringComparer.Ordinal)
            .Select(definition => new
            {
                definition.Id,
                definition.OwnerModId,
                definition.Kind,
                definition.DisplayName,
                definition.DataJson,
                Properties = definition.Properties
                    .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                    .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal)
            })
            .ToList();

        var modChatCommands = chat.Commands
            .Where(command => !string.Equals(command.OwnerModId, "ofcm.host", StringComparison.Ordinal))
            .OrderBy(command => command.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var chatCommands = modChatCommands
            .Select(command => new
            {
                command.Name,
                command.Description,
                command.Aliases,
                command.Usage,
                command.OwnerModId
            })
            .ToList();
        var items = catalog.Items
            .OrderBy(item => item.SystemId, StringComparer.Ordinal)
            .Select(item => new OfcmItemSummary(
                item.Id,
                item.SystemId,
                item.DisplayName,
                "item",
                item.ItemFamilyKey ?? string.Empty,
                item.CategoryId,
                0, // Live catalog bindings are submitted separately after allocation.
                item.ConfigTypeName ?? string.Empty,
                item.ConfigFields
                    .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                    .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal),
                item.ServerAttributesJson,
                item.AssetIds.OrderBy(value => value, StringComparer.Ordinal).ToList(),
                item.TemplateSystemId))
            .ToList();

        var mods = loadedMods
            .OrderBy(mod => mod.Manifest.Id, StringComparer.Ordinal)
            .Select(mod => new
            {
                id = mod.Manifest.Id,
                version = mod.Manifest.Version
            })
            .ToList();

        var capabilities = new List<string>();
        if (catalog.Items.Count > 0)
        {
            capabilities.Add("content.items");
        }

        if (catalog.Gears.Count > 0)
        {
            capabilities.Add("content.gears");
        }

        if (catalog.Maps.Count > 0)
        {
            capabilities.Add("content.maps");
        }

        if (catalog.Assets.Count > 0)
        {
            capabilities.Add("content.assets");
        }

        if (catalog.Fish.Count > 0)
        {
            capabilities.Add("content.fish");
        }

        if (modChatCommands.Count > 0)
        {
            capabilities.Add("chat.commands");
        }

        capabilities.AddRange(loadedMods.SelectMany(mod => mod.Manifest.Capabilities));
        var normalizedCapabilities = capabilities
            .Distinct(StringComparer.Ordinal)
            .OrderBy(value => value, StringComparer.Ordinal)
            .ToList();
        var payload = JsonSerializer.Serialize(new
        {
            apiVersion = loadedMods.All(Legacy) ? LegacyDigestVersion : OfcmApi.CurrentVersion,
            mods,
            capabilities,
            content,
            items,
            chatCommands
        }, JsonOptions);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload)))
            .ToLowerInvariant();
        return new OfcmContentManifest(
            OfcmApi.CurrentVersion,
            hash,
            catalog.All.OrderBy(definition => definition.Id, StringComparer.Ordinal).ToList(),
            modChatCommands,
            loadedMods
                .OrderBy(mod => mod.Manifest.Id, StringComparer.Ordinal)
                .Select(mod => new OfcmModSummary(
                    mod.Manifest.Id,
                    mod.Manifest.Version,
                    ComputeModContentHash(mod, content, items, chatCommands),
                    ContractHasher.ComputeContractHash(mod.Manifest),
                    ModSides(mod.Manifest))
                {
                    RequiresRuntime = RuntimeFeatures.Resolve(mod.Manifest, catalog.All)
                })
                .ToList(),
            normalizedCapabilities,
            items);
    }

    private static string ComputeModContentHash(
        LoadedModInfo mod,
        IReadOnlyList<dynamic> content,
        IReadOnlyList<OfcmItemSummary> items,
        IReadOnlyList<dynamic> chatCommands)
    {
        var modContent = content
            .Where(item => string.Equals((string)item.OwnerModId, mod.Manifest.Id, StringComparison.Ordinal))
            .ToList();
        var ownedIds = modContent.Select(item => (string)item.Id).ToHashSet(StringComparer.Ordinal);
        var modItems = items
            .Where(item => ownedIds.Contains(item.Id))
            .ToList();
        var modCommands = chatCommands
            .Where(item => string.Equals((string)item.OwnerModId, mod.Manifest.Id, StringComparison.Ordinal))
            .ToList();
        var modCapabilities = new List<string>(mod.Manifest.Capabilities);
        if (modItems.Count > 0)
        {
            modCapabilities.Add("content.items");
        }
        if (modContent.Any(item => ((string)item.Kind).StartsWith("gear.", StringComparison.Ordinal)))
        {
            modCapabilities.Add("content.gears");
        }
        if (modContent.Any(item => string.Equals((string)item.Kind, "map", StringComparison.Ordinal)))
        {
            modCapabilities.Add("content.maps");
        }
        if (modContent.Any(item => ((string)item.Kind).StartsWith("asset.", StringComparison.Ordinal)))
        {
            modCapabilities.Add("content.assets");
        }
        if (modContent.Any(item => string.Equals((string)item.Kind, "fish", StringComparison.Ordinal)))
        {
            modCapabilities.Add("content.fish");
        }
        if (modCommands.Count > 0)
        {
            modCapabilities.Add("chat.commands");
        }
        modCapabilities = modCapabilities.Distinct(StringComparer.Ordinal).OrderBy(value => value, StringComparer.Ordinal).ToList();

        var payload = JsonSerializer.Serialize(new
        {
            apiVersion = Legacy(mod) ? LegacyDigestVersion : OfcmApi.CurrentVersion,
            mods = new[]
            {
                new
                {
                    id = mod.Manifest.Id,
                    version = mod.Manifest.Version
                }
            },
            capabilities = modCapabilities,
            content = modContent,
            items = modItems,
            chatCommands = modCommands
        }, JsonOptions);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload)))
            .ToLowerInvariant();
    }

    private static IReadOnlyList<string> ModSides(ModManifest manifest)
    {
        var sides = new List<string>();
        if (!string.IsNullOrWhiteSpace(manifest.EntryAssembly) ||
            manifest.ContentFiles.Count > 0)
        {
            sides.Add("client");
        }
        if (manifest.Server is { Enabled: true })
        {
            sides.Add("server");
        }
        if (sides.Count == 0)
        {
            sides.Add("client");
        }
        sides.Sort(StringComparer.Ordinal);
        return sides;
    }
}
