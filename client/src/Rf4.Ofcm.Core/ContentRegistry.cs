using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

internal sealed class ContentRegistry : IContentCatalog
{
    private readonly object _gate = new();
    private readonly Dictionary<string, ContentEntry> _entries = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TypedEntry<ItemContentDefinition>> _items = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TypedEntry<GearContentDefinition>> _gears = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TypedEntry<MapContentDefinition>> _maps = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TypedEntry<AssetContentDefinition>> _assets = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TypedEntry<FishContentDefinition>> _fish = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _itemSystemOwners = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _itemNumericOwners = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _fishKeyOwners = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _mapKeyOwners = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _assetResourceOwners = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _assetOverrideOwners = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<ContentDefinition> All => Snapshot(_entries.Values.Select(entry => entry.Definition));
    public IReadOnlyList<ItemContentDefinition> Items => Snapshot(_items.Values.Select(entry => entry.Definition));
    public IReadOnlyList<GearContentDefinition> Gears => Snapshot(_gears.Values.Select(entry => entry.Definition));
    public IReadOnlyList<MapContentDefinition> Maps => Snapshot(_maps.Values.Select(entry => entry.Definition));
    public IReadOnlyList<AssetContentDefinition> Assets => Snapshot(_assets.Values.Select(entry => entry.Definition));
    public IReadOnlyList<FishContentDefinition> Fish => Snapshot(_fish.Values.Select(entry => entry.Definition));

    public void Register(
        string ownerModId,
        string id,
        string kind,
        string displayName,
        IReadOnlyDictionary<string, string>? properties = null,
        string? dataJson = null)
    {
        ValidateId(ownerModId, id);
        if (string.IsNullOrWhiteSpace(kind))
        {
            throw new ArgumentException("Content kind is required.", nameof(kind));
        }

        var definition = new ContentDefinition(
            ownerModId,
            id,
            kind.Trim(),
            string.IsNullOrWhiteSpace(displayName) ? id : displayName.Trim(),
            properties,
            dataJson);

        lock (_gate)
        {
            AddEntry(ownerModId, definition);
        }
    }

    public void RegisterItem(string ownerModId, ItemContentDefinition item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var owner = ownerModId;
        ValidateId(owner, item.Id);
        if (string.IsNullOrWhiteSpace(item.SystemId))
        {
            throw new ArgumentException("Item systemId is required.", nameof(item));
        }

        lock (_gate)
        {
            ReserveUnique(_itemSystemOwners, item.SystemId, owner, "item systemId");
            if (item.NumericId > 0)
            {
                ReserveUnique(_itemNumericOwners, item.NumericId.Value.ToString(), owner, "item numericId");
            }
            AddEntry(owner, new ContentDefinition(
                owner,
                item.Id,
                "item",
                item.DisplayName,
                BuildItemProperties(item)));
            AddTypedEntry(_items, owner, item.Id, item);
        }
    }

    public void RegisterGear(string ownerModId, GearContentDefinition gear)
    {
        ArgumentNullException.ThrowIfNull(gear);
        var owner = ownerModId;
        ValidateId(owner, gear.Id);
        ValidateId(owner, gear.Item.Id);

        lock (_gate)
        {
            if (!_items.ContainsKey(gear.Item.Id))
            {
                AddEntry(owner, new ContentDefinition(
                    owner,
                    gear.Item.Id,
                    "item",
                    gear.Item.DisplayName,
                    BuildItemProperties(gear.Item)));
                AddTypedEntry(_items, owner, gear.Item.Id, gear.Item);
            }

            AddEntry(owner, new ContentDefinition(
                owner,
                gear.Id,
                "gear." + gear.GearKind,
                gear.DisplayName,
                BuildGearProperties(gear)));
            AddTypedEntry(_gears, owner, gear.Id, gear);
        }
    }

    public void RegisterMap(string ownerModId, MapContentDefinition map)
    {
        ArgumentNullException.ThrowIfNull(map);
        var owner = ownerModId;
        ValidateId(owner, map.Id);
        if (string.IsNullOrWhiteSpace(map.MapKey) || string.IsNullOrWhiteSpace(map.SceneName))
        {
            throw new ArgumentException("Map key and scene name are required.", nameof(map));
        }

        if (!string.IsNullOrWhiteSpace(map.AssetBundleFile))
        {
            ValidateBundleMetadata("map", map.BundleMetadata);
        }

        lock (_gate)
        {
            ReserveUnique(_mapKeyOwners, map.MapKey, owner, "map key");
            ReserveUnique(_mapKeyOwners, map.SceneName, owner, "map scene");
            if (!string.IsNullOrWhiteSpace(map.ServerLocationKey))
            {
                ReserveUnique(_mapKeyOwners, map.ServerLocationKey, owner, "map server location");
            }
            AddEntry(owner, new ContentDefinition(
                owner,
                map.Id,
                "map",
                map.DisplayName,
                BuildMapProperties(map),
                map.DataJson));
            AddTypedEntry(_maps, owner, map.Id, map);
        }
    }

    public void RegisterAsset(string ownerModId, AssetContentDefinition asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        var owner = ownerModId;
        ValidateId(owner, asset.Id);
        if (string.IsNullOrWhiteSpace(asset.BundleFile) || string.IsNullOrWhiteSpace(asset.AssetPath))
        {
            throw new ArgumentException("Asset bundle file and asset path are required.", nameof(asset));
        }

        ValidateBundleMetadata("asset", asset.BundleMetadata);

        lock (_gate)
        {
            ReserveUnique(
                _assetResourceOwners,
                NormalizeResourceKey(asset.BundleFile, asset.AssetPath),
                owner,
                "asset resource");
            if (asset.IsAssetOverride)
            {
                ReserveUnique(
                    _assetOverrideOwners,
                    NormalizeResourceKey(asset.SourceBundle!, asset.SourceAssetId!),
                    owner,
                    "asset override");
            }
            AddEntry(owner, new ContentDefinition(
                owner,
                asset.Id,
                "asset." + asset.Kind,
                asset.Id,
                BuildAssetProperties(asset)));
            AddTypedEntry(_assets, owner, asset.Id, asset);
        }
    }

    public void RegisterFish(string ownerModId, FishContentDefinition fish)
    {
        ArgumentNullException.ThrowIfNull(fish);
        var owner = ownerModId;
        ValidateId(owner, fish.Id);
        if (string.IsNullOrWhiteSpace(fish.FishKey))
        {
            throw new ArgumentException("Fish key is required.", nameof(fish));
        }
        if (fish.MapKeys.Count == 0)
        {
            throw new ArgumentException("Fish definitions require at least one map key.", nameof(fish));
        }

        lock (_gate)
        {
            ReserveUnique(_fishKeyOwners, fish.FishKey, owner, "fish key");
            AddEntry(owner, new ContentDefinition(
                owner,
                fish.Id,
                "fish",
                fish.DisplayName,
                BuildFishProperties(fish),
                fish.DataJson));
            AddTypedEntry(_fish, owner, fish.Id, fish);
        }
    }

    public bool TryGet(string id, out ContentDefinition? definition)
    {
        lock (_gate)
        {
            if (_entries.TryGetValue(id, out var entry))
            {
                definition = entry.Definition;
                return true;
            }
        }

        definition = null;
        return false;
    }

    public void RemoveAllByOwner(string ownerModId)
    {
        lock (_gate)
        {
            RemoveOwned(_entries, ownerModId);
            RemoveOwned(_items, ownerModId);
            RemoveOwned(_gears, ownerModId);
            RemoveOwned(_maps, ownerModId);
            RemoveOwned(_assets, ownerModId);
            RemoveOwned(_fish, ownerModId);
            RemoveOwnedKeys(_itemSystemOwners, ownerModId);
            RemoveOwnedKeys(_itemNumericOwners, ownerModId);
            RemoveOwnedKeys(_fishKeyOwners, ownerModId);
            RemoveOwnedKeys(_mapKeyOwners, ownerModId);
            RemoveOwnedKeys(_assetResourceOwners, ownerModId);
            RemoveOwnedKeys(_assetOverrideOwners, ownerModId);
        }
    }

    private static void ReserveUnique(
        IDictionary<string, string> owners,
        string key,
        string ownerModId,
        string kind)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return;
        }

        if (owners.TryGetValue(key, out var existingOwner))
        {
            if (string.Equals(existingOwner, ownerModId, StringComparison.Ordinal))
            {
                return;
            }

            throw new InvalidOperationException(
                $"OFCM {kind} conflict: '{key}' is already owned by '{existingOwner}'.");
        }

        owners[key] = ownerModId;
    }

    private static string NormalizeResourceKey(string bundleFile, string assetPath) =>
        bundleFile.Trim().Replace('\\', '/').TrimStart('/', '.').ToLowerInvariant() + "|" +
        assetPath.Trim().Replace('\\', '/').TrimStart('/', '.').ToLowerInvariant();

    private static void RemoveOwnedKeys(IDictionary<string, string> owners, string ownerModId)
    {
        foreach (var key in owners
                     .Where(pair => string.Equals(pair.Value, ownerModId, StringComparison.Ordinal))
                     .Select(pair => pair.Key)
                     .ToList())
        {
            owners.Remove(key);
        }
    }

    private void AddEntry(string ownerModId, ContentDefinition definition)
    {
        if (_entries.ContainsKey(definition.Id))
        {
            throw new InvalidOperationException($"Content id is already registered: {definition.Id}");
        }

        _entries.Add(definition.Id, new ContentEntry(ownerModId, definition));
    }

    private static void AddTypedEntry<T>(
        IDictionary<string, TypedEntry<T>> entries,
        string ownerModId,
        string id,
        T definition)
    {
        if (entries.ContainsKey(id))
        {
            throw new InvalidOperationException($"Typed content id is already registered: {id}");
        }

        entries.Add(id, new TypedEntry<T>(ownerModId, definition));
    }

    private static void RemoveOwned<T>(IDictionary<string, TypedEntry<T>> entries, string ownerModId)
    {
        foreach (var key in entries
                     .Where(pair => string.Equals(pair.Value.OwnerModId, ownerModId, StringComparison.Ordinal))
                     .Select(pair => pair.Key)
                     .ToList())
        {
            entries.Remove(key);
        }
    }

    private static void RemoveOwned(IDictionary<string, ContentEntry> entries, string ownerModId)
    {
        foreach (var key in entries
                     .Where(pair => string.Equals(pair.Value.OwnerModId, ownerModId, StringComparison.Ordinal))
                     .Select(pair => pair.Key)
                     .ToList())
        {
            entries.Remove(key);
        }
    }

    private static IReadOnlyList<T> Snapshot<T>(IEnumerable<T> values) =>
        values.ToList();

    private static IReadOnlyDictionary<string, string> BuildItemProperties(ItemContentDefinition item)
    {
        var properties = new Dictionary<string, string>(item.Properties, StringComparer.Ordinal)
        {
            ["systemId"] = item.SystemId,
            ["categoryId"] = item.CategoryId.ToString(),
            ["configType"] = item.ConfigTypeName ?? string.Empty,
            ["numericId"] = item.NumericId?.ToString() ?? string.Empty
        };
        foreach (var pair in item.ConfigFields)
        {
            properties["config." + pair.Key] = pair.Value;
        }

        return properties;
    }

    private static IReadOnlyDictionary<string, string> BuildGearProperties(GearContentDefinition gear)
    {
        var properties = new Dictionary<string, string>(gear.Properties, StringComparer.Ordinal)
        {
            ["gearKind"] = gear.GearKind,
            ["itemId"] = gear.Item.Id,
            ["components"] = string.Join(",", gear.ComponentItemIds)
        };
        return properties;
    }

    private static IReadOnlyDictionary<string, string> BuildAssetProperties(AssetContentDefinition asset)
    {
        var properties = new Dictionary<string, string>(asset.Properties, StringComparer.Ordinal)
        {
            ["assetKind"] = asset.Kind.ToString(),
            ["bundleFile"] = asset.BundleFile,
            ["assetPath"] = asset.AssetPath,
            ["dependencies"] = string.Join(",", asset.Dependencies),
            ["sourceBundle"] = asset.SourceBundle ?? string.Empty,
            ["sourceAssetId"] = asset.SourceAssetId ?? string.Empty
        };
        return properties;
    }

    private static IReadOnlyDictionary<string, string> BuildMapProperties(MapContentDefinition map)
    {
        var properties = new Dictionary<string, string>(map.Properties, StringComparer.Ordinal)
        {
            ["mapKey"] = map.MapKey,
            ["sceneName"] = map.SceneName,
            ["assetBundleFile"] = map.AssetBundleFile ?? string.Empty,
            ["sceneAssetPath"] = map.SceneAssetPath ?? string.Empty,
            ["thumbnailAssetId"] = map.ThumbnailAssetId ?? string.Empty,
            ["serverLocationKey"] = map.ServerLocationKey ?? string.Empty,
            ["dependencies"] = string.Join(",", map.Dependencies),
            ["fishRoster"] = string.Join(",", map.FishRoster.Select(entry => entry.FishKey))
        };
        return properties;
    }

    private static IReadOnlyDictionary<string, string> BuildFishProperties(FishContentDefinition fish)
    {
        return new Dictionary<string, string>(fish.Properties, StringComparer.Ordinal)
        {
            ["fishKey"] = fish.FishKey,
            ["mapKeys"] = string.Join(",", fish.MapKeys),
            ["weight"] = fish.Weight.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["minWeightG"] = fish.MinWeightG.ToString(),
            ["maxWeightG"] = fish.MaxWeightG.ToString(),
            ["trophyWeightG"] = fish.TrophyWeightG.ToString(),
            ["trophyLineG"] = fish.TrophyLineG.ToString(),
            ["superTrophyLineG"] = fish.SuperTrophyLineG.ToString(),
            ["rarity"] = fish.Rarity.ToString(),
            ["lengthK"] = fish.LengthK.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["lengthP"] = fish.LengthP.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["modelAssetIds"] = string.Join(",", fish.ModelAssetIds),
            ["baits"] = string.Join(",", fish.Baits)
        };
    }

    private static void ValidateBundleMetadata(string contentType, AssetBundleMetadata metadata)
    {
        if (!metadata.HasSha256)
        {
            throw new InvalidDataException($"{contentType} Bundle metadata requires '{AssetBundleMetadata.Sha256Property}'.");
        }

        if (!metadata.HasUnityVersion)
        {
            throw new InvalidDataException($"{contentType} Bundle metadata requires '{AssetBundleMetadata.UnityVersionProperty}'.");
        }
    }

    private static void ValidateId(string ownerModId, string id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new ArgumentException("Content id is required.", nameof(id));
        }

        var prefix = ownerModId + ".";
        if (!id.StartsWith(prefix, StringComparison.Ordinal) || id.Length == prefix.Length)
        {
            throw new InvalidOperationException(
                $"Content id '{id}' must start with mod namespace '{prefix}'.");
        }
    }

    private sealed class ContentEntry
    {
        public ContentEntry(string ownerModId, ContentDefinition definition)
        {
            OwnerModId = ownerModId;
            Definition = definition;
        }

        public string OwnerModId { get; }
        public ContentDefinition Definition { get; }
    }

    private sealed class TypedEntry<T>
    {
        public TypedEntry(string ownerModId, T definition)
        {
            OwnerModId = ownerModId;
            Definition = definition;
        }

        public string OwnerModId { get; }
        public T Definition { get; }
    }
}

internal sealed class ScopedContentRegistry : IContentRegistry
{
    private readonly ContentRegistry _inner;
    private readonly string _ownerModId;

    public ScopedContentRegistry(ContentRegistry inner, string ownerModId)
    {
        _inner = inner;
        _ownerModId = ownerModId;
    }

    public void Register(
        string id,
        string kind,
        string displayName,
        IReadOnlyDictionary<string, string>? properties = null,
        string? dataJson = null) =>
        _inner.Register(_ownerModId, id, kind, displayName, properties, dataJson);

    public void RegisterAsset(AssetContentDefinition asset)
    {
        if (!asset.Id.StartsWith(_ownerModId + ".", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Asset '{asset.Id}' is outside mod namespace '{_ownerModId}'.");
        }

        _inner.RegisterAsset(_ownerModId, asset);
    }

    public void RegisterItem(ItemContentDefinition item)
    {
        if (!item.Id.StartsWith(_ownerModId + ".", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Item '{item.Id}' is outside mod namespace '{_ownerModId}'.");
        }

        _inner.RegisterItem(_ownerModId, item);
    }

    public void RegisterGear(GearContentDefinition gear)
    {
        if (!gear.Id.StartsWith(_ownerModId + ".", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Gear '{gear.Id}' is outside mod namespace '{_ownerModId}'.");
        }

        _inner.RegisterGear(_ownerModId, gear);
    }

    public void RegisterMap(MapContentDefinition map)
    {
        if (!map.Id.StartsWith(_ownerModId + ".", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Map '{map.Id}' is outside mod namespace '{_ownerModId}'.");
        }

        _inner.RegisterMap(_ownerModId, map);
    }

    public void RegisterFish(FishContentDefinition fish)
    {
        if (!fish.Id.StartsWith(_ownerModId + ".", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Fish '{fish.Id}' is outside mod namespace '{_ownerModId}'.");
        }

        _inner.RegisterFish(_ownerModId, fish);
    }

    public bool TryGet(string id, out ContentDefinition? definition) => _inner.TryGet(id, out definition);
    public IReadOnlyList<ContentDefinition> All => _inner.All;
    public IReadOnlyList<ItemContentDefinition> Items => _inner.Items;
    public IReadOnlyList<GearContentDefinition> Gears => _inner.Gears;
    public IReadOnlyList<MapContentDefinition> Maps => _inner.Maps;
    public IReadOnlyList<AssetContentDefinition> Assets => _inner.Assets;
    public IReadOnlyList<FishContentDefinition> Fish => _inner.Fish;
}
