using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

internal sealed class ContentRegistry : IContentCatalog
{
    private readonly object _gate = new();
    private readonly Dictionary<string, PlannedBundle> _bundles = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ContentEntry> _entries = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TypedEntry<ItemContentDefinition>> _items = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TypedEntry<GearContentDefinition>> _gears = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TypedEntry<MapContentDefinition>> _maps = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TypedEntry<AssetContentDefinition>> _assets = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TypedEntry<FishContentDefinition>> _fish = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _itemSystemOwners = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _fishKeyOwners = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _mapIdsByAlias = new(StringComparer.OrdinalIgnoreCase);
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

    internal static string ResolveSystemId(string owner, string id)
    {
        id = id.Trim();
        if (!id.StartsWith('@')) return id;
        var local = id[1..];
        if (local.Length is < 1 or > 74 || local.Any(c => !(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_')))
            throw new InvalidDataException($"Invalid local content name '{id}'. Use @ followed by 1-74 lowercase letters, digits or underscores.");
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(owner));
        return "ofcm_" + Convert.ToHexString(hash, 0, 8).ToLowerInvariant() + "_" + local;
    }

    private static ItemContentDefinition ResolveItem(string owner, ItemContentDefinition item)
    {
        var systemId = ResolveSystemId(owner, item.SystemId);
        var template = item.TemplateSystemId is null ? null : ResolveSystemId(owner, item.TemplateSystemId);
        if (systemId == item.SystemId && template == item.TemplateSystemId) return item;
        return new ItemContentDefinition(item.Id, systemId, item.DisplayName, item.CategoryId, item.ConfigTypeName,
            item.NumericId, item.DisplayNameKey, item.DescriptionKey, item.BrandKey, item.ItemFamilyKey,
            item.ConfigFields, item.AssetIds, item.Properties, item.ServerAttributesJson, template);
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

        item = ResolveItem(owner, item);
        lock (_gate)
        {
            if (_itemSystemOwners.TryGetValue(item.SystemId, out var existing))
                throw new InvalidOperationException($"Item systemId '{item.SystemId}' already belongs to '{existing}'. Use @name for a local ID.");
            AddEntry(owner, new ContentDefinition(
                owner,
                item.Id,
                "item",
                item.DisplayName,
                BuildItemProperties(item)));
            AddTypedEntry(_items, owner, item.Id, item);
            _itemSystemOwners.Add(item.SystemId, owner);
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
                RegisterItem(owner, gear.Item);
            var registered = _items[gear.Item.Id];
            if (registered.OwnerModId != owner || registered.Definition.SystemId != ResolveSystemId(owner, gear.Item.SystemId))
                throw new InvalidOperationException($"Gear '{gear.Id}' conflicts with item '{gear.Item.Id}'.");
            gear = new GearContentDefinition(gear.Id, gear.GearKind, gear.DisplayName, registered.Definition,
                gear.ComponentItemIds, gear.Properties);

            AddEntry(owner, new ContentDefinition(
                owner,
                gear.Id,
                "gear." + gear.GearKind,
                gear.DisplayName,
                BuildGearProperties(gear)));
            AddTypedEntry(_gears, owner, gear.Id, gear);
        }
    }

    public void RegisterMap(string ownerModId, MapContentDefinition map, UnityBundleIdentity? identity = null)
    {
        ArgumentNullException.ThrowIfNull(map);
        var owner = ownerModId;
        ValidateId(owner, map.Id);
        if (map.FishRoster.Any(row => row.FishKey.StartsWith('@')))
        {
            var data = System.Text.Json.Nodes.JsonNode.Parse(map.DataJson)!;
            var roster = data["fishRoster"]!.AsArray();
            var aliases = new Dictionary<string, string?>(StringComparer.Ordinal);
            string Bind(string provider, string key)
            {
                var resolved = ResolveSystemId(provider, key);
                if (key.StartsWith('@'))
                    aliases[key] = aliases.TryGetValue(key, out var prior) && prior != resolved ? null : resolved;
                return resolved;
            }
            for (var i = 0; i < roster.Count; i++)
            {
                if (roster[i] is System.Text.Json.Nodes.JsonObject row)
                {
                    if (row["fishKey"] is System.Text.Json.Nodes.JsonValue value && value.TryGetValue<string>(out var id))
                        row["fishKey"] = Bind(row["providerModId"]?.GetValue<string>().Trim() ?? owner, id);
                }
                else if (roster[i] is System.Text.Json.Nodes.JsonValue value && value.TryGetValue<string>(out var id))
                    roster[i] = Bind(owner, id);
            }
            if (WaterRoutes.IsIndependent(map) && data["waterRuntime"]?["zones"] is System.Text.Json.Nodes.JsonArray zones)
                foreach (var zone in zones)
                {
                    if (zone?["weights"] is not System.Text.Json.Nodes.JsonObject weights) continue;
                    foreach (var pair in weights.Where(p => p.Key.StartsWith('@')).ToArray())
                    {
                        if (!aliases.TryGetValue(pair.Key, out var id) || id == null || weights.ContainsKey(id))
                            throw new InvalidDataException($"Map '{map.Id}': unknown, ambiguous or repeated zone fish '{pair.Key}'.");
                        weights.Remove(pair.Key);
                        weights[id] = pair.Value;
                    }
                }
            map = new MapContentDefinition(map.Id, map.MapKey, map.DisplayName, map.SceneName, map.AssetBundleFile,
                map.SceneAssetPath, map.ThumbnailAssetId, map.ServerLocationKey, map.Properties, map.Dependencies, data.ToJsonString());
        }
        foreach (var group in map.FishRoster.GroupBy(row => row.FishKey))
            if (group.Any(row => row.ProviderModId != null) && group.Count() > 1)
                throw new InvalidDataException($"Map '{map.Id}' repeats imported fish '{group.Key}'.");
        _ = MapRoutes.UsesServerTravel(map);
        _ = MapSceneObject.ForMap(map);
        _ = MapSceneMedia.ForMap(map);
        _ = MapViews.ForMap(map);
        _ = MapPlace.List(map);
        _ = MapEnvironment.ForMap(map);
        if (string.IsNullOrWhiteSpace(map.MapKey) || string.IsNullOrWhiteSpace(map.SceneName))
        {
            throw new ArgumentException("Map key and scene name are required.", nameof(map));
        }

        PlannedBundle? planned = null;
        if (!string.IsNullOrWhiteSpace(map.AssetBundleFile))
        {
            ValidateRelativeAssetPath(map.AssetBundleFile, "assetBundleFile");
            ValidateBundleMetadata("map", map.BundleMetadata);
            planned = PlannedBundle.From(owner, map.Id, map.AssetBundleFile, map.BundleMetadata, map.Properties, identity);
        }

        lock (_gate)
        {
            var aliases = MapRoutes.Aliases(map).ToArray();
            foreach (var alias in aliases)
                if (_mapIdsByAlias.TryGetValue(alias, out var existing))
                    throw new InvalidOperationException(
                        $"OFCM map key conflict: '{alias}' identifies both '{existing}' and '{map.Id}'.");
            AddEntry(owner, new ContentDefinition(
                owner,
                map.Id,
                "map",
                map.DisplayName,
                BuildMapProperties(map),
                map.DataJson));
            AddTypedEntry(_maps, owner, map.Id, map);
            foreach (var alias in aliases) _mapIdsByAlias.Add(alias, map.Id);
            if (planned != null) _bundles.Add(map.Id, planned);
        }
    }

    public void RegisterAsset(string ownerModId, AssetContentDefinition asset, UnityBundleIdentity? identity = null)
    {
        ArgumentNullException.ThrowIfNull(asset);
        var owner = ownerModId;
        ValidateId(owner, asset.Id);
        if (string.IsNullOrWhiteSpace(asset.BundleFile) || string.IsNullOrWhiteSpace(asset.AssetPath))
        {
            throw new ArgumentException("Asset bundle file and asset path are required.", nameof(asset));
        }
        ValidateRelativeAssetPath(asset.BundleFile, "bundleFile");
        if (!string.IsNullOrWhiteSpace(asset.SourceBundle))
        {
            ValidateRelativeAssetPath(asset.SourceBundle, "sourceBundle");
        }
        if ((asset.SourceBundle is null) != (asset.SourceAssetId is null))
        {
            throw new InvalidDataException(
                $"Asset '{asset.Id}' must declare both sourceBundle and sourceAssetId, or neither.");
        }

        ValidateBundleMetadata("asset", asset.BundleMetadata);
        var planned = PlannedBundle.From(owner, asset.Id, asset.BundleFile, asset.BundleMetadata, asset.Properties, identity);

        lock (_gate)
        {
            // Bundle files are private to the declaring Mod. Only overrides claim global targets.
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
            _bundles.Add(asset.Id, planned);
        }
    }

    public void RegisterFish(string ownerModId, FishContentDefinition fish)
    {
        ArgumentNullException.ThrowIfNull(fish);
        var owner = ownerModId;
        ValidateId(owner, fish.Id);
        var key = ResolveSystemId(owner, fish.FishKey);
        if (key != fish.FishKey)
            fish = new FishContentDefinition(fish.Id, key, fish.DisplayName, fish.ScientificName, fish.MapKeys,
                fish.Weight, fish.MinWeightG, fish.MaxWeightG, fish.TrophyWeightG, fish.TrophyLineG,
                fish.SuperTrophyLineG, fish.Rarity, fish.LengthK, fish.LengthP, fish.ModelAssetIds, fish.Baits, fish.Properties);
        if (string.IsNullOrWhiteSpace(fish.FishKey))
        {
            throw new ArgumentException("Fish key is required.", nameof(fish));
        }
        if (fish.MapKeys.Count == 0 && !ExportsFish(fish))
        {
            throw new ArgumentException("Fish definitions require a map key or properties.exportFish=true.", nameof(fish));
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

    internal IEnumerable<PlannedBundle> Bundles() => _bundles.Values;

    internal static bool ExportsFish(FishContentDefinition fish) =>
        fish.Properties.GetValueOrDefault("exportFish") == "true";

    internal void ValidateFishProviders(ModManifest manifest,
        IReadOnlyDictionary<string, ContentRegistry>? registries = null, bool singlePackage = false)
    {
        foreach (var entry in _maps.Values.Where(m => m.OwnerModId == manifest.Id))
        foreach (var row in entry.Definition.FishRoster)
        {
            if (row.ProviderModId is not { } provider) continue;
            var label = $"Map '{entry.Definition.Id}' fish '{row.FishKey}'";
            if (provider == manifest.Id || !manifest.Dependencies.Contains(provider, StringComparer.Ordinal))
                throw new InvalidDataException($"{label} requires a direct dependency on '{provider}'.");
            if (singlePackage) continue;
            var source = registries == null ? this : registries.GetValueOrDefault(provider);
            if (source == null || !source._fish.Values.Any(f => f.OwnerModId == provider &&
                f.Definition.FishKey == row.FishKey && ExportsFish(f.Definition)))
                throw new InvalidDataException($"{label} is not exported by '{provider}' (properties.exportFish).");
        }
    }

    public void ValidateOwnerReferences(string ownerModId, Func<string, bool>? externalAsset = null,
        IReadOnlyDictionary<string, AssetContentDefinition>? providers = null)
    {
        bool Missing(string id) => !_assets.ContainsKey(id) && externalAsset?.Invoke(id) != true;
        void Require(string source, string field, string id)
        {
            if (Missing(id))
                throw new InvalidDataException($"OFCM asset missing: '{source}' {field} requires '{id}'.");
        }

        lock (_gate)
        {
            foreach (var conflict in PlannedBundle.Conflicts(Bundles()))
                throw new InvalidDataException(conflict.Message);
            foreach (var entry in _items.Values.Where(e => e.OwnerModId == ownerModId))
                foreach (var id in entry.Definition.AssetIds)
                    Require(entry.Definition.Id, "assetIds", id);
            foreach (var entry in _maps.Values.Where(e => e.OwnerModId == ownerModId))
            {
                var map = entry.Definition;
                if (WaterRoutes.IsIndependent(map))
                {
                    var chart = WaterRoutes.Describe(map);
                    _ = WaterDepthGrid.Read(map, chart);
                    _ = WaterTransport.Read(map, chart);
                    _ = WaterClimate.Read(map);
                    WaterHabitats.Validate(map, ownerModId, _fishKeyOwners);
                    Require(map.Id, "chartAssetId", chart.AssetId);
                    if (!_assets.TryGetValue(chart.AssetId, out var asset) || asset.OwnerModId != ownerModId)
                        throw new InvalidDataException("An independent chart must belong to its map package.");
                    if (map.Properties.TryGetValue("minimapAssetId", out var inset))
                    {
                        Require(map.Id, "minimapAssetId", inset);
                        if (!_assets.TryGetValue(inset, out var hud) || hud.OwnerModId != ownerModId ||
                            hud.Definition.Kind != AssetContentKind.MapThumbnail)
                            throw new InvalidDataException("A minimap must be a map texture from its own package.");
                    }
                }
                if (!string.IsNullOrWhiteSpace(map.ThumbnailAssetId))
                {
                    var thumbnail = MapAsset("thumbnailAssetId", map.ThumbnailAssetId);
                    // Sprites, textures and paper map prefabs are all supported by the menu.
                    if (thumbnail != null && AssetLoadPlan.For(thumbnail.Kind, thumbnail.AssetPath) == AssetLoadType.AudioClip)
                        throw new InvalidDataException($"Map '{map.Id}' thumbnailAssetId '{map.ThumbnailAssetId}' " +
                            $"loads as AudioClip at '{thumbnail.AssetPath}'.");
                }
                foreach (var id in map.Dependencies)
                    Require(map.Id, "dependencies", id);
                var views = MapViews.ForMap(map);
                CheckTexture("previewAssetId", views.PreviewAssetId);
                CheckTexture("minimapAssetId", views.MinimapAssetId);
                CheckTexture("maskAssetId", views.MaskAssetId);

                AssetContentDefinition? MapAsset(string field, string id)
                {
                    Require(map.Id, field, id);
                    return _assets.TryGetValue(id, out var local) ? local.Definition : providers?.GetValueOrDefault(id);
                }

                void CheckTexture(string field, string? id)
                {
                    if (id == null) return;
                    var asset = MapAsset($"mapViews.{field}", id);
                    // Untyped legacy textures and assets provided at runtime remain valid.
                    if (asset == null) return;
                    if (AssetLoadPlan.For(asset.Kind, asset.AssetPath) is not (AssetLoadType.Untyped or AssetLoadType.Texture2D))
                        throw new InvalidDataException($"Map '{map.Id}' mapViews.{field} requires Texture2D; " +
                            $"'{id}' loads as {asset.Kind} at '{asset.AssetPath}'.");
                }
                foreach (var media in MapSceneMedia.ForMap(map))
                {
                    Require(map.Id, $"sceneMedia[{media.Id}].assetId", media.AssetId);
                    var asset = _assets.TryGetValue(media.AssetId, out var local)
                        ? local.Definition : providers?.GetValueOrDefault(media.AssetId);
                    if (asset != null && (asset.Kind != media.AssetKind || asset.IsAssetOverride))
                        throw new InvalidDataException($"Map '{map.Id}' sceneMedia '{media.Id}' requires an independent " +
                            $"{media.AssetKind} at '{media.AssetId}'.");
                }
                foreach (var obj in MapSceneObject.ForMap(map))
                {
                    Require(map.Id, $"sceneObjects[{obj.Id}].assetId", obj.AssetId);
                    var prefab = _assets.TryGetValue(obj.AssetId, out var asset)
                        ? asset.Definition : providers?.GetValueOrDefault(obj.AssetId);
                    if (prefab != null && AssetLoadPlan.For(prefab.Kind, prefab.AssetPath) != AssetLoadType.GameObject)
                        throw new InvalidDataException($"Map '{map.Id}' object '{obj.Id}' requires a prefab at '{obj.AssetId}'.");
                }
            }
            WaterServiceBindings.Validate(ownerModId,
                _maps.Values.Where(e => e.OwnerModId == ownerModId).Select(e => e.Definition),
                _entries.Values.Where(e => e.OwnerModId == ownerModId).Select(e => e.Definition),
                _items.Values.Where(e => e.OwnerModId == ownerModId).Select(e => e.Definition));
            var ownedAssets = _assets.Values
                .Where(entry => string.Equals(entry.OwnerModId, ownerModId, StringComparison.Ordinal))
                .Select(entry => entry.Definition)
                .ToList();
            foreach (var asset in ownedAssets)
            {
                foreach (var dependency in asset.Dependencies)
                {
                    if (string.Equals(dependency, asset.Id, StringComparison.Ordinal))
                    {
                        throw new InvalidDataException($"OFCM asset dependency cycle: asset '{asset.Id}' depends on itself.");
                    }
                    if (Missing(dependency))
                    {
                        throw new InvalidDataException(
                            $"OFCM asset dependency missing: '{asset.Id}' requires '{dependency}'.");
                    }
                }
            }

            foreach (var fish in _fish.Values
                         .Where(entry => string.Equals(entry.OwnerModId, ownerModId, StringComparison.Ordinal))
                         .Select(entry => entry.Definition))
            {
                foreach (var assetId in fish.ModelAssetIds)
                {
                    if (_assets.TryGetValue(assetId, out var model) && model.OwnerModId == ownerModId)
                        continue;
                    // Preflight registers one Mod at a time; the live host shares one registry.
                    var external = model?.Definition ?? providers?.GetValueOrDefault(assetId);
                    if (external?.Properties.ContainsKey("fishRole") == true)
                        throw new InvalidDataException($"Fish '{fish.Id}' must own its routed prefab '{assetId}'.");
                    if (Missing(assetId))
                    {
                        throw new InvalidDataException(
                            $"OFCM fish model asset missing: fish '{fish.Id}' requires '{assetId}'.");
                    }
                }
            }

            FishModelRoutes.Build(Fish, Assets);
            GearModelRoutes.Build(this);
            ItemTemplateOrder.Build(Items);
            var states = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var asset in ownedAssets)
            {
                VisitAsset(asset.Id, states);
            }
        }
    }

    private void VisitAsset(string assetId, IDictionary<string, int> states)
    {
        if (states.TryGetValue(assetId, out var state))
        {
            if (state == 1)
            {
                throw new InvalidDataException($"OFCM asset dependency cycle detected at '{assetId}'.");
            }
            return;
        }

        states[assetId] = 1;
        if (_assets.TryGetValue(assetId, out var entry))
        {
            foreach (var dependency in entry.Definition.Dependencies)
            {
                VisitAsset(dependency, states);
            }
        }
        states[assetId] = 2;
    }

    private static void ValidateRelativeAssetPath(string path, string fieldName)
    {
        var normalized = path.Trim().Replace('\\', '/');
        if (normalized.Length == 0 || normalized.StartsWith("/", StringComparison.Ordinal) ||
            normalized.Split('/').Any(part => part == "..") ||
            (normalized.Length >= 2 && normalized[1] == ':'))
        {
            throw new InvalidDataException(
                $"Asset {fieldName} must be a relative path inside the Mod: {path}");
        }
    }

    public void RemoveAllByOwner(string ownerModId)
    {
        lock (_gate)
        {
            foreach (var bundle in _bundles.Values.Where(b => b.ModId == ownerModId).ToList())
                _bundles.Remove(bundle.ContentId);
            RemoveOwned(_entries, ownerModId);
            RemoveOwned(_items, ownerModId);
            RemoveOwned(_gears, ownerModId);
            RemoveOwned(_maps, ownerModId);
            RemoveOwned(_assets, ownerModId);
            RemoveOwned(_fish, ownerModId);
            RemoveOwnedKeys(_itemSystemOwners, ownerModId);
            RemoveOwnedKeys(_fishKeyOwners, ownerModId);
            foreach (var key in _mapIdsByAlias.Where(pair => !_maps.ContainsKey(pair.Value)).Select(pair => pair.Key).ToList())
                _mapIdsByAlias.Remove(key);
            RemoveOwnedKeys(_assetOverrideOwners, ownerModId);
        }
    }

    internal bool ContainsItem(string id)
    {
        lock (_gate)
        {
            return _items.ContainsKey(id);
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

    internal static string NormalizeResourceKey(string bundleFile, string assetPath) =>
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
            ["numericId"] = string.Empty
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

internal sealed class ScopedContentRegistry : IContentRegistry, IDisposable
{
    private readonly object _gate = new();
    private readonly ContentRegistry _inner;
    private bool _disposed;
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
        Write(() => _inner.Register(_ownerModId, id, kind, displayName, properties, dataJson));

    public void RegisterAsset(AssetContentDefinition asset) =>
        Write(() => _inner.RegisterAsset(_ownerModId, asset));

    public void RegisterItem(ItemContentDefinition item) =>
        Write(() => _inner.RegisterItem(_ownerModId, item));

    public void RegisterGear(GearContentDefinition gear) =>
        Write(() => _inner.RegisterGear(_ownerModId, gear));

    public void RegisterMap(MapContentDefinition map) =>
        Write(() => _inner.RegisterMap(_ownerModId, map));

    public void RegisterFish(FishContentDefinition fish) =>
        Write(() => _inner.RegisterFish(_ownerModId, fish));

    // A shared provider can outlive a failed pack. Serialize the last write with
    // rollback so a retained callback cannot bring back a removed owner's entries.
    private void Write(Action register)
    {
        lock (_gate)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(ScopedContentRegistry));
            register();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _inner.RemoveAllByOwner(_ownerModId);
        }
    }

    public bool TryGet(string id, out ContentDefinition? definition) => _inner.TryGet(id, out definition);
    public IReadOnlyList<ContentDefinition> All => _inner.All;
    public IReadOnlyList<ItemContentDefinition> Items => _inner.Items;
    public IReadOnlyList<GearContentDefinition> Gears => _inner.Gears;
    public IReadOnlyList<MapContentDefinition> Maps => _inner.Maps;
    public IReadOnlyList<AssetContentDefinition> Assets => _inner.Assets;
    public IReadOnlyList<FishContentDefinition> Fish => _inner.Fish;
}
