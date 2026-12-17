using System.Text.Json;
using System.Text.Json.Nodes;

namespace Rf4.Ofcm.Api;

public enum AssetContentKind
{
    Generic,
    ItemIcon,
    ItemModel,
    MapThumbnail,
    AssetBundle,
    FishModel,
    ItemMaterial,
    ItemTexture,
    AudioClip,
    UiSprite,
    UiTexture
}

public sealed class AssetBundleMetadata
{
    public const string Sha256Property = "sha256";
    public const string UnityVersionProperty = "unityVersion";
    public const string AllowMonoBehaviourProperty = "allowMonoBehaviour";
    public const string BundleDependenciesProperty = "bundleDependencies";
    public const string GameBundleProperty = "gameBundle";
    public const string NativeDependenciesProperty = "nativeDependencies";

    private AssetBundleMetadata(
        string? sha256,
        string? unityVersion,
        bool allowMonoBehaviour,
        IReadOnlyList<string> bundleDependencies, string? gameBundle)
    {
        Sha256 = sha256;
        UnityVersion = unityVersion;
        AllowMonoBehaviour = allowMonoBehaviour;
        BundleDependencies = bundleDependencies;
        GameBundle = gameBundle;
    }

    public string? Sha256 { get; }
    public string? UnityVersion { get; }
    public bool AllowMonoBehaviour { get; }
    public IReadOnlyList<string> BundleDependencies { get; }
    public string? GameBundle { get; }
    public bool HasSha256 => !string.IsNullOrWhiteSpace(Sha256);
    public bool HasUnityVersion => !string.IsNullOrWhiteSpace(UnityVersion);

    public static AssetBundleMetadata FromProperties(
        IReadOnlyDictionary<string, string>? properties)
    {
        properties ??= new Dictionary<string, string>(StringComparer.Ordinal);

        var sha256 = Read(properties, Sha256Property);
        if (!string.IsNullOrWhiteSpace(sha256))
        {
            if (sha256.Length != 64 || sha256.Any(character => !Uri.IsHexDigit(character)))
            {
                throw new InvalidDataException(
                    $"AssetBundle property '{Sha256Property}' must be a 64-character SHA-256 hex digest.");
            }

            sha256 = sha256.ToLowerInvariant();
        }

        var unityVersion = Read(properties, UnityVersionProperty);
        var allowMonoBehaviour = false;
        var allowText = Read(properties, AllowMonoBehaviourProperty);
        if (!string.IsNullOrWhiteSpace(allowText) &&
            !bool.TryParse(allowText, out allowMonoBehaviour))
        {
            throw new InvalidDataException(
                $"AssetBundle property '{AllowMonoBehaviourProperty}' must be true or false.");
        }

        var dependenciesText = Read(properties, BundleDependenciesProperty) ??
                               Read(properties, NativeDependenciesProperty);
        var dependencies = string.IsNullOrWhiteSpace(dependenciesText)
            ? Array.Empty<string>()
            : dependenciesText
                .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.Ordinal)
                .ToArray();

        return new AssetBundleMetadata(
            string.IsNullOrWhiteSpace(sha256) ? null : sha256,
            string.IsNullOrWhiteSpace(unityVersion) ? null : unityVersion,
            allowMonoBehaviour,
            dependencies, Read(properties, GameBundleProperty));
    }

    private static string? Read(IReadOnlyDictionary<string, string> properties, string name) =>
        properties.TryGetValue(name, out var value) ? value?.Trim() : null;
}
public sealed class AssetContentDefinition
{
    public AssetContentDefinition(
        string id,
        AssetContentKind kind,
        string bundleFile,
        string assetPath,
        IReadOnlyDictionary<string, string>? properties = null,
        IReadOnlyList<string>? dependencies = null,
        string? sourceBundle = null,
        string? sourceAssetId = null)
    {
        Id = id;
        Kind = kind;
        BundleFile = bundleFile;
        AssetPath = assetPath;
        Properties = properties ?? new Dictionary<string, string>(StringComparer.Ordinal);
        Dependencies = dependencies ?? Array.Empty<string>();
        SourceBundle = string.IsNullOrWhiteSpace(sourceBundle) ? null : sourceBundle.Trim();
        SourceAssetId = string.IsNullOrWhiteSpace(sourceAssetId) ? null : sourceAssetId.Trim();
        BundleMetadata = AssetBundleMetadata.FromProperties(Properties);
    }

    public string Id { get; }
    public AssetContentKind Kind { get; }
    public string BundleFile { get; }
    public string AssetPath { get; }
    public IReadOnlyDictionary<string, string> Properties { get; }
    public IReadOnlyList<string> Dependencies { get; }
    public AssetBundleMetadata BundleMetadata { get; }
    public string? SourceBundle { get; }
    public string? SourceAssetId { get; }
    public bool IsAssetOverride => !string.IsNullOrWhiteSpace(SourceBundle) &&
                                   !string.IsNullOrWhiteSpace(SourceAssetId);
}

public sealed class ItemContentDefinition
{
    public ItemContentDefinition(
        string id,
        string systemId,
        string displayName,
        int categoryId,
        string? configTypeName = null,
        int? numericId = null,
        string? displayNameKey = null,
        string? descriptionKey = null,
        string? brandKey = null,
        string? itemFamilyKey = null,
        IReadOnlyDictionary<string, string>? configFields = null,
        IReadOnlyList<string>? assetIds = null,
        IReadOnlyDictionary<string, string>? properties = null,
        string? serverAttributesJson = null,
        string? templateSystemId = null)
    {
        Id = id;
        SystemId = systemId;
        DisplayName = displayName;
        CategoryId = categoryId;
        ConfigTypeName = configTypeName;
        NumericId = numericId;
        DisplayNameKey = displayNameKey;
        DescriptionKey = descriptionKey;
        BrandKey = brandKey;
        ItemFamilyKey = itemFamilyKey;
        ConfigFields = configFields ?? new Dictionary<string, string>(StringComparer.Ordinal);
        AssetIds = assetIds ?? Array.Empty<string>();
        Properties = properties ?? new Dictionary<string, string>(StringComparer.Ordinal);
        ServerAttributesJson = string.IsNullOrWhiteSpace(serverAttributesJson)
            ? "{}"
            : serverAttributesJson;
        TemplateSystemId = string.IsNullOrWhiteSpace(templateSystemId) ? null : templateSystemId.Trim();
    }

    public string Id { get; }
    public string SystemId { get; }
    public string DisplayName { get; }
    public int CategoryId { get; }
    public string? ConfigTypeName { get; }
    public int? NumericId { get; }
    public string? DisplayNameKey { get; }
    public string? DescriptionKey { get; }
    public string? BrandKey { get; }
    public string? ItemFamilyKey { get; }
    public IReadOnlyDictionary<string, string> ConfigFields { get; }
    public IReadOnlyList<string> AssetIds { get; }
    public IReadOnlyDictionary<string, string> Properties { get; }
    public string ServerAttributesJson { get; }
    public string? TemplateSystemId { get; }
}

public sealed class GearContentDefinition
{
    public GearContentDefinition(
        string id,
        string gearKind,
        string displayName,
        ItemContentDefinition item,
        IReadOnlyList<string>? componentItemIds = null,
        IReadOnlyDictionary<string, string>? properties = null)
    {
        Id = id;
        GearKind = gearKind;
        DisplayName = displayName;
        Item = item ?? throw new ArgumentNullException(nameof(item));
        ComponentItemIds = componentItemIds ?? Array.Empty<string>();
        Properties = properties ?? new Dictionary<string, string>(StringComparer.Ordinal);
    }

    public string Id { get; }
    public string GearKind { get; }
    public string? ModelAssetId => Properties.GetValueOrDefault("modelAssetId");
    public string? IconAssetId => Properties.GetValueOrDefault("iconAssetId");
    public string? MaterialAssetId => Properties.GetValueOrDefault("materialAssetId");
    public string? TextureAssetId => Properties.GetValueOrDefault("textureAssetId");
    public string DisplayName { get; }
    public ItemContentDefinition Item { get; }
    public IReadOnlyList<string> ComponentItemIds { get; }
    public IReadOnlyDictionary<string, string> Properties { get; }
}

public sealed class MapContentDefinition
{
    public MapContentDefinition(
        string id,
        string mapKey,
        string displayName,
        string sceneName,
        string? assetBundleFile = null,
        string? sceneAssetPath = null,
        string? thumbnailAssetId = null,
        string? serverLocationKey = null,
        IReadOnlyDictionary<string, string>? properties = null,
        IReadOnlyList<string>? dependencies = null,
        string? dataJson = null)
    {
        Id = id;
        MapKey = mapKey;
        DisplayName = displayName;
        SceneName = sceneName;
        AssetBundleFile = assetBundleFile;
        SceneAssetPath = sceneAssetPath;
        ThumbnailAssetId = thumbnailAssetId;
        ServerLocationKey = serverLocationKey;
        Properties = properties ?? new Dictionary<string, string>(StringComparer.Ordinal);
        Dependencies = dependencies ?? Array.Empty<string>();
        BundleMetadata = AssetBundleMetadata.FromProperties(Properties);
        DataJson = string.IsNullOrWhiteSpace(dataJson) ? "{}" : dataJson;
        PointsOfInterest = MapPointOfInterestDefinition.Parse(DataJson);
        // Registration resolves local @ references from data.fishRoster, not just the typed projection.
        JsonNode? normalized = null;
        FishRoster = MapFishRosterEntryDefinition.Parse(DataJson, (index, key) =>
        {
            normalized ??= JsonNode.Parse(DataJson)!;
            normalized["fishRoster"]![index]!["fishKey"] = key;
        });
        if (normalized != null) DataJson = normalized.ToJsonString();
    }

    public string Id { get; }
    public string MapKey { get; }
    public string DisplayName { get; }
    public string SceneName { get; }
    public string? AssetBundleFile { get; }
    public string? SceneAssetPath { get; }
    public string? ThumbnailAssetId { get; }
    public string? ServerLocationKey { get; }
    public IReadOnlyDictionary<string, string> Properties { get; }
    public IReadOnlyList<string> Dependencies { get; }
    public AssetBundleMetadata BundleMetadata { get; }
    public string DataJson { get; }
    public IReadOnlyList<MapPointOfInterestDefinition> PointsOfInterest { get; }
    public IReadOnlyList<MapFishRosterEntryDefinition> FishRoster { get; }
}

public sealed class MapFishRosterEntryDefinition
{
    private static readonly string[] LocalAliases = { "fish_key", "systemId", "id" };

    public MapFishRosterEntryDefinition(string fishKey, double weight)
    {
        FishKey = fishKey;
        Weight = double.IsFinite(weight) && weight > 0 ? weight : 1;
    }

    public string FishKey { get; }
    public double Weight { get; }
    public string? ProviderModId { get; init; }

    public static IReadOnlyList<MapFishRosterEntryDefinition> Parse(string? dataJson) => Parse(dataJson, null);

    internal static IReadOnlyList<MapFishRosterEntryDefinition> Parse(string? dataJson, Action<int, string>? onAlias)
    {
        if (string.IsNullOrWhiteSpace(dataJson))
        {
            return Array.Empty<MapFishRosterEntryDefinition>();
        }

        try
        {
            using var document = JsonDocument.Parse(dataJson);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("fishRoster", out var roster) ||
                roster.ValueKind != JsonValueKind.Array)
            {
                return Array.Empty<MapFishRosterEntryDefinition>();
            }

            var result = new List<MapFishRosterEntryDefinition>();
            var index = -1;
            foreach (var entry in roster.EnumerateArray())
            {
                index++;
                string? fishKey = null;
                string? provider = null;
                if (entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty("providerModId", out var source))
                {
                    provider = source.ValueKind == JsonValueKind.String ? source.GetString()?.Trim() : null;
                    if (string.IsNullOrEmpty(provider) ||
                        !entry.TryGetProperty("fishKey", out var key) || key.ValueKind != JsonValueKind.String ||
                        string.IsNullOrWhiteSpace(key.GetString()))
                        throw new InvalidDataException("fishRoster requires a providerModId and fishKey.");
                    if (entry.TryGetProperty("weight", out var w) && (w.ValueKind != JsonValueKind.Number ||
                        !w.TryGetDouble(out var n) || !double.IsFinite(n) || n <= 0))
                        throw new InvalidDataException($"fishRoster '{provider}' requires a positive weight.");
                }
                var weight = 1.0;
                if (entry.ValueKind == JsonValueKind.String)
                {
                    fishKey = entry.GetString();
                }
                else if (entry.ValueKind == JsonValueKind.Object)
                {
                    if (entry.TryGetProperty("fishKey", out var keyValue) && keyValue.ValueKind != JsonValueKind.Null)
                    {
                        if (keyValue.ValueKind != JsonValueKind.String) continue;
                        fishKey = keyValue.GetString();
                    }
                    if (provider == null && string.IsNullOrWhiteSpace(fishKey))
                    {
                        foreach (var field in LocalAliases)
                        {
                            if (!entry.TryGetProperty(field, out var alias) || alias.ValueKind != JsonValueKind.String ||
                                string.IsNullOrWhiteSpace(alias.GetString())) continue;
                            fishKey = alias.GetString()!.Trim();
                            onAlias?.Invoke(index, fishKey);
                            break;
                        }
                    }
                    if (entry.TryGetProperty("weight", out var weightValue) &&
                        weightValue.ValueKind == JsonValueKind.Number &&
                        weightValue.TryGetDouble(out var parsedWeight))
                    {
                        weight = parsedWeight;
                    }
                }

                fishKey = fishKey?.Trim();
                if (!string.IsNullOrWhiteSpace(fishKey))
                {
                    result.Add(new MapFishRosterEntryDefinition(fishKey, weight) { ProviderModId = provider });
                }
            }
            return result;
        }
        catch (JsonException)
        {
            return Array.Empty<MapFishRosterEntryDefinition>();
        }
    }
}

public delegate ChatCommandResult ChatCommandHandler(ChatCommandContext context);

public sealed class ChatCommandDescriptor
{
    public ChatCommandDescriptor(
        string name,
        string? description,
        IReadOnlyList<string> aliases,
        string? usage,
        string? ownerModId)
    {
        Name = name;
        Description = description;
        Aliases = aliases;
        Usage = usage;
        OwnerModId = ownerModId;
    }

    public string Name { get; }
    public string? Description { get; }
    public IReadOnlyList<string> Aliases { get; }
    public string? Usage { get; }
    public string? OwnerModId { get; }
}

public sealed class ChatCommandContext
{
    public ChatCommandContext(
        string rawText,
        string commandName,
        IReadOnlyList<string> arguments,
        ISessionContext? session)
    {
        RawText = rawText;
        CommandName = commandName;
        Arguments = arguments;
        Session = session;
    }

    public string RawText { get; }
    public string CommandName { get; }
    public IReadOnlyList<string> Arguments { get; }
    public ISessionContext? Session { get; }
}

public sealed class ChatCommandResult
{
    private ChatCommandResult(bool handled, bool suppressMessage, string? response, bool broadcast)
    {
        Handled = handled;
        SuppressMessage = suppressMessage;
        Response = response;
        Broadcast = broadcast;
    }

    public bool Handled { get; }
    public bool SuppressMessage { get; }
    public string? Response { get; }
    public bool Broadcast { get; }

    public static ChatCommandResult NotHandled { get; } = new(false, false, null, false);

    public static ChatCommandResult HandledLocal(string? response = null) =>
        new(true, true, response, false);

    public static ChatCommandResult HandledAndForward(string? response = null) =>
        new(true, false, response, false);

    public static ChatCommandResult HandledBroadcast(string? response = null) =>
        new(true, true, response, true);
}

public interface IChatCommandRegistry
{
    IDisposable Register(
        string name,
        ChatCommandHandler handler,
        string? description = null,
        IReadOnlyList<string>? aliases = null,
        string? usage = null);

    bool TryExecute(
        string input,
        ISessionContext? session,
        out ChatCommandContext? context,
        out ChatCommandResult? result);

    IReadOnlyList<ChatCommandDescriptor> Commands { get; }
}

public sealed class ContentPackSummary
{
    public ContentPackSummary(string id, string version, string sha256)
    {
        Id = id;
        Version = version;
        Sha256 = sha256;
    }

    public string Id { get; }
    public string Version { get; }
    public string Sha256 { get; }
}


public sealed class OfcmItemSummary
{
    public OfcmItemSummary(
        string id,
        string systemId,
        string displayName,
        string kind,
        string brand,
        int categoryId,
        int numericId,
        string configType,
        IReadOnlyDictionary<string, string> configFields,
        string serverAttributesJson,
        IReadOnlyList<string> assetIds,
        string? templateSystemId)
    {
        Id = id;
        SystemId = systemId;
        DisplayName = displayName;
        Kind = kind;
        Brand = brand;
        CategoryId = categoryId;
        NumericId = numericId;
        ConfigType = configType;
        ConfigFields = configFields;
        ServerAttributesJson = serverAttributesJson;
        AssetIds = assetIds;
        TemplateSystemId = templateSystemId;
    }

    public string Id { get; }
    public string SystemId { get; }
    public string DisplayName { get; }
    public string Kind { get; }
    public string Brand { get; }
    public int CategoryId { get; }
    public int NumericId { get; }
    public string ConfigType { get; }
    public IReadOnlyDictionary<string, string> ConfigFields { get; }
    public string ServerAttributesJson { get; }
    public IReadOnlyList<string> AssetIds { get; }
    public string? TemplateSystemId { get; }
}

/// <summary>Versioned built-ins needed on each side, independent of package permissions.</summary>
public sealed record OfcmRuntimeRequirements(IReadOnlyList<string> Client, IReadOnlyList<string> Server)
{
    public static OfcmRuntimeRequirements None { get; } = new(Array.Empty<string>(), Array.Empty<string>());
}

public sealed class OfcmModSummary
{
    public OfcmModSummary(
        string id,
        string version,
        string? contentHash = null,
        string? contractHash = null,
        IReadOnlyList<string>? sides = null)
    {
        Id = id;
        Version = version;
        ContentHash = contentHash ?? string.Empty;
        ContractHash = contractHash ?? string.Empty;
        Sides = sides ?? Array.Empty<string>();
    }

    public string Id { get; }
    public string Version { get; }
    public string ContentHash { get; }
    public string ContractHash { get; }
    public IReadOnlyList<string> Sides { get; }
    public OfcmRuntimeRequirements RequiresRuntime { get; init; } = OfcmRuntimeRequirements.None;
}

public sealed class OfcmContentManifest
{
    public OfcmContentManifest(
        string apiVersion,
        string sha256,
        IReadOnlyList<ContentDefinition> content,
        IReadOnlyList<ChatCommandDescriptor> chatCommands,
        IReadOnlyList<OfcmModSummary>? mods = null,
        IReadOnlyList<string>? capabilities = null,
        IReadOnlyList<OfcmItemSummary>? items = null)
    {
        ApiVersion = apiVersion;
        Sha256 = sha256;
        Content = content;
        ChatCommands = chatCommands;
        Mods = mods ?? Array.Empty<OfcmModSummary>();
        Capabilities = capabilities ?? Array.Empty<string>();
        Items = items ?? Array.Empty<OfcmItemSummary>();
    }

    public string ApiVersion { get; }
    public string Sha256 { get; }
    public IReadOnlyList<ContentDefinition> Content { get; }
    public IReadOnlyList<ChatCommandDescriptor> ChatCommands { get; }
    public IReadOnlyList<OfcmModSummary> Mods { get; }
    public IReadOnlyList<string> Capabilities { get; }
    public IReadOnlyList<OfcmItemSummary> Items { get; }
}


