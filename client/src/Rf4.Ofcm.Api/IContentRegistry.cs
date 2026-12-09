namespace Rf4.Ofcm.Api;

public sealed class ContentDefinition
{
    public ContentDefinition(
        string ownerModId,
        string id,
        string kind,
        string displayName,
        IReadOnlyDictionary<string, string>? properties = null,
        string? dataJson = null)
    {
        OwnerModId = ownerModId;
        Id = id;
        Kind = kind;
        DisplayName = displayName;
        Properties = properties ?? new Dictionary<string, string>(StringComparer.Ordinal);
        DataJson = string.IsNullOrWhiteSpace(dataJson) ? "{}" : dataJson;
    }

    public string OwnerModId { get; }
    public string Id { get; }
    public string Kind { get; }
    public string DisplayName { get; }
    public IReadOnlyDictionary<string, string> Properties { get; }
    public string DataJson { get; }
}

public interface IContentCatalog
{
    bool TryGet(string id, out ContentDefinition? definition);
    IReadOnlyList<ContentDefinition> All { get; }
    IReadOnlyList<ItemContentDefinition> Items => Array.Empty<ItemContentDefinition>();
    IReadOnlyList<GearContentDefinition> Gears => Array.Empty<GearContentDefinition>();
    IReadOnlyList<MapContentDefinition> Maps => Array.Empty<MapContentDefinition>();
    IReadOnlyList<AssetContentDefinition> Assets => Array.Empty<AssetContentDefinition>();
    IReadOnlyList<FishContentDefinition> Fish => Array.Empty<FishContentDefinition>();
}

public interface IContentRegistry : IContentCatalog
{
    void Register(
        string id,
        string kind,
        string displayName,
        IReadOnlyDictionary<string, string>? properties = null,
        string? dataJson = null);

    void RegisterAsset(AssetContentDefinition asset) =>
        throw new NotSupportedException("This content registry does not support file-backed assets.");

    void RegisterItem(ItemContentDefinition item) =>
        throw new NotSupportedException("This content registry does not support typed item definitions.");

    void RegisterGear(GearContentDefinition gear) =>
        throw new NotSupportedException("This content registry does not support typed gear definitions.");

    void RegisterMap(MapContentDefinition map) =>
        throw new NotSupportedException("This content registry does not support map definitions.");

    void RegisterFish(FishContentDefinition fish) =>
        throw new NotSupportedException("This content registry does not support fish definitions.");
}
