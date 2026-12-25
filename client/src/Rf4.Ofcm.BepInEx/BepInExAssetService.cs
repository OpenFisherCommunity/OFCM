using System.Collections;
using System.Reflection;
using Il2CppInterop.Runtime.InteropTypes;
using BepInEx.Logging;
using Rf4.Ofcm.Api;
using Rf4.Ofcm.Core;
using UnityEngine.SceneManagement;

namespace Rf4.Ofcm.BepInEx;

internal sealed partial class BepInExAssetService : IAssetService
{
    private sealed record BundleSpec(
        string ContentId,
        string BundleFile,
        string AssetPath,
        IReadOnlyList<string> Dependencies,
        AssetBundleMetadata Metadata,
        AssetContentKind Kind = AssetContentKind.Generic,
        MapContentDefinition? Map = null);

    private readonly ManualLogSource _log;
    private readonly Dictionary<string, object> _loadedBundles = new(StringComparer.Ordinal);
    private readonly Dictionary<string, object> _loadedBundlesByHash = new(StringComparer.Ordinal);
    private readonly Dictionary<string, BundleSpec> _specs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _assetOverrides = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, GearModelRoute> _gearModels = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, UnityEngine.Object> _originalBundles = new(StringComparer.Ordinal);
    internal IEnumerable<string> GearComponents => _gearItems.Values.SelectMany(g => g.RequestComponents).Distinct();
    internal AssetLoaderPlan LoaderPlan(bool enableLegacyGeneric) => AssetLoaderPlan.Create(
        _assetOverrides.Count != 0 || _gearModels.Count != 0,
        _host!.Content.Maps.Any(map => MapViews.ForMap(map).MinimapAssetId != null),
        _host.Content.Assets.Any(asset => asset.IsAssetOverride &&
            string.Equals(asset.SourceBundle, "maps", StringComparison.OrdinalIgnoreCase)),
        enableLegacyGeneric);
    private bool _gearMetadataFailed;
    private readonly Dictionary<string, GearModelRoute> _gearIdentity = new(StringComparer.Ordinal);
    internal bool HasGearModel(string systemId) => _gearIdentity.ContainsKey(systemId);
    private readonly Dictionary<string, MapContentDefinition> _mapsByScene = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _scenePaths = new(StringComparer.Ordinal);
    private readonly HashSet<string> _loading = new(StringComparer.Ordinal);
    private readonly Dictionary<string, object> _singleAssets = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyList<object>> _assetCache = new(StringComparer.Ordinal);
    private readonly HashSet<string> _fishModels = new(StringComparer.Ordinal);
    private readonly HashSet<(string Path, string Hash, string? Unity, string? Runtime)> _verifiedBundles = new();
    private readonly Dictionary<string, object> _fishFamilies = new(StringComparer.Ordinal);
    private OfcmHost? _host;
    private OfcmAssetDownloader? _downloader;
    private string? _runtimeUnityVersion;
    private bool _runtimeUnityVersionLoaded;
    private DateTime _nextFishCatalogRetryUtc = DateTime.MinValue;
    private DateTime _nextMapCatalogRetryUtc = DateTime.MinValue;

    public BepInExAssetService(ManualLogSource log)
    {
        _log = log;
    }

    public void AttachDownloader(OfcmAssetDownloader downloader) => _downloader = downloader;

    public void Attach(OfcmHost host)
    {
        _host = host;
        _specs.Clear();
        _assetOverrides.Clear();
        _gearModels.Clear();
        _originalBundles.Clear();
        ClearGearVisuals();
        ClearMapViews();
        _singleAssets.Clear();
        _gearIdentity.Clear();
        _gearMetadataFailed = false;
        _mapsByScene.Clear();
        _scenePaths.Clear();
        _loadedBundles.Clear();
        _loadedBundlesByHash.Clear();
        _fishModels.Clear();
#if OFCM_RF4_25034
        ClearSwimmers();
#endif
        _fishFamilies.Clear();
        _verifiedBundles.Clear();
        _assetCache.Clear();
        _nextMapCatalogRetryUtc = DateTime.MinValue;
        foreach (var asset in host.Content.Assets)
        {
            _specs[asset.Id] = new BundleSpec(
                asset.Id,
                asset.BundleFile,
                asset.AssetPath,
                asset.Dependencies,
                asset.BundleMetadata,
                asset.Kind);
            if (asset.IsAssetOverride)
            {
                var key = OverrideKey(asset.SourceBundle!, asset.SourceAssetId!);
                if (!_assetOverrides.TryAdd(key, asset.Id))
                {
                    _log.LogWarning(
                        $"Duplicate OFCM asset override ignored: {asset.SourceBundle}/{asset.SourceAssetId} -> {asset.Id}.");
                }
            }
        }
        foreach (var gear in GearModelRoutes.Build(host.Content))
        {
            _gearIdentity.Add(gear.SystemId, gear);
            _gearItems.Add(gear.ItemId, gear);
            foreach (var bundle in gear.RequestBundles)
                _gearModels.Add(OverrideKey(bundle, gear.SystemId), gear);
        }
        _shopIcons = GearModelRoutes.ShopIcons(_gearItems.Values, host.Content.Items);
        foreach (var route in FishModelRoutes.Build(host.Content.Fish, host.Content.Assets))
        {
            _assetOverrides.Add(OverrideKey("fishes", route.RequestId), route.AssetId);
            if (!route.Family) _fishModels.Add(route.AssetId);
#if OFCM_RF4_25034
            if (host.Content.Assets.Any(a => a.Id == route.AssetId && a.Properties.GetValueOrDefault("rig") == "legacy-swim-v1"))
                _swimmers.Add(route.AssetId, route);
#endif
        }
        foreach (var map in host.Content.Maps.Where(map => !string.IsNullOrWhiteSpace(map.AssetBundleFile)))
        {
            _specs[map.Id] = new BundleSpec(
                map.Id,
                map.AssetBundleFile!,
                map.SceneAssetPath ?? string.Empty,
                map.Dependencies,
                map.BundleMetadata,
                Map: map);
        }
        foreach (var map in host.Content.Maps)
            foreach (var alias in MapRoutes.Aliases(map))
                _mapsByScene.Add(alias, map);
    }

    public bool TryGetMap(string sceneName, out MapContentDefinition map) =>
        _mapsByScene.TryGetValue(MapRoutes.Normalize(sceneName), out map!);

    public bool TryPrepareMapScene(string sceneName)
    {
        if (!TryGetMap(sceneName, out var map))
        {
            return false;
        }

#if OFCM_RF4_25034
        if (WaterRoutes.IsIndependent(map))
        {
            return TryGetBundle(map.Id, out var prepared) && prepared != null &&
                ReadScenePaths(map, prepared).Contains(map.SceneAssetPath, StringComparer.OrdinalIgnoreCase) &&
                UnityEngine.Application.CanStreamedLevelBeLoaded(map.SceneName);
        }
#endif

        if (string.IsNullOrWhiteSpace(map.AssetBundleFile))
        {
            _log.LogInfo($"OFCM map scene accepted from built-in scenes: {map.Id} -> {sceneName}");
            return true;
        }

        return TryResolveMapScene(map, out _);
    }

    public string? GetMapOceanRenderer(string sceneName)
    {
        if (!TryGetMap(sceneName, out var map))
        {
            return null;
        }

        foreach (var key in new[] { "oceanRenderer", "ocean_renderer", "renderer" })
        {
            var pair = map.Properties.FirstOrDefault(candidate =>
                string.Equals(candidate.Key, key, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(pair.Value))
            {
                return pair.Value.Trim();
            }
        }

        return null;
    }

    public string? ResolveBundleNameForType(Type type)
    {
        return type.Name switch
        {
            "FishAsset" or "FishFamilyAsset" => "fishes",
            "PaperMapAsset" or "MapAsset" => "maps",
            _ => GearModelRoutes.BundleForComponent(type.Name)
        };
    }

    public void LogAsyncCallbackFailure(Exception exception)
    {
        _log.LogWarning($"OFCM async asset callback failed: {exception.GetBaseException().Message}");
    }

    // Metadata callbacks may be typed as GameAsset even for a typed model.
    // Read the registered item identity rather than a localised display/asset alias.
    internal GearModelRoute? ResolveGearRequest(object? meta, Type callback)
    {
        if (_gearIdentity.Count == 0 || meta == null || callback == typeof(object)) return null;
        try
        {
            if (meta.GetType().GetProperty(OfcmGameSymbols.Map("chfafilgifj"))?.GetValue(meta) is string id &&
                _gearIdentity.TryGetValue(id, out var gear) &&
                FindType("RF4.Client.Assets." + gear.Component) is { } component &&
                callback.IsAssignableFrom(component))
                return gear;
        }
        catch (Exception e)
        {
            if (!_gearMetadataFailed)
                _log.LogWarning($"OFCM gear metadata unavailable, using native lookup: {e.GetBaseException().Message}");
            _gearMetadataFailed = true;
        }
        return null;
    }

    public object? TryLoadOverrideAsset(string sourceBundle, string sourceAssetId, Type componentType)
    {
        if (componentType is null ||
            string.IsNullOrWhiteSpace(sourceBundle) ||
            string.IsNullOrWhiteSpace(sourceAssetId))
            return null;

        if (componentType.FullName == "MapAsset" && sourceBundle.Equals("maps", StringComparison.OrdinalIgnoreCase) &&
            TryGetMinimap(sourceAssetId, componentType) is { } minimap) return minimap;

        var key = OverrideKey(sourceBundle, sourceAssetId);
        string? contentId;
        if (_gearModels.TryGetValue(key, out var gear))
        {
            if (!gear.RequestComponents.Contains(componentType.Name)) return null;
            contentId = gear.ModelAssetId;
        }
        else if (!_assetOverrides.TryGetValue(key, out contentId))
        {
            return null;
        }

        try
        {
#if OFCM_RF4_25034
            if (_swimmers.TryGetValue(contentId, out var swimmer))
            {
                var fish = RigFish(swimmer);
                return componentType.IsInstanceOfType(fish) ? fish : null;
            }
#endif
            var loaded = gear == null ? LoadAsset(contentId) : PrepareGearModel(gear);
            if (loaded is null)
            {
                return null;
            }
            if (componentType.IsInstanceOfType(loaded))
            {
                return loaded;
            }

            var component = GetComponent(loaded, componentType);
            if (component is not null)
            {
                _log.LogInfo(
                    $"OFCM asset override resolved: {sourceBundle}/{sourceAssetId} -> " +
                    $"{contentId}/{componentType.Name}.");
            }
            else if (gear != null)
            {
                _log.LogWarning($"OFCM gear '{gear.GearId}' ({gear.SystemId}) needs {gear.Component} " +
                    $"on the root of '{contentId}' ({_specs[contentId].AssetPath}).");
            }
            return component;
        }
        catch (Exception exception)
        {
            _log.LogWarning(
                $"OFCM asset override failed: {sourceBundle}/{sourceAssetId}: {exception.Message}");
            return null;
        }
    }

    private static object? GetComponent(object loaded, Type componentType)
    {
        var getComponent = loaded.GetType().GetMethod(
            "GetComponent",
            BindingFlags.Public | BindingFlags.Instance,
            binder: null,
            types: new[] { typeof(Type) },
            modifiers: null);
        var component = getComponent?.Invoke(loaded, new object[] { componentType });
        // IL2CPP exposes the generic overload even when System.Type is not supported.
        if (component is null)
        {
            var generic = loaded.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .FirstOrDefault(m => m.Name == "GetComponent" && m.IsGenericMethodDefinition &&
                    m.GetGenericArguments().Length == 1 && m.GetParameters().Length == 0);
            component = generic?.MakeGenericMethod(componentType).Invoke(loaded, null);
        }
        return component;
    }

    public bool TryLoadMapScene(MapContentDefinition map)
    {
        if (map is null || WaterRoutes.IsTrip(map) || string.IsNullOrWhiteSpace(map.AssetBundleFile))
        {
            return false;
        }
        if (!TryResolveMapScene(map, out var path)) return false;
        try
        {
            if (SceneManager.LoadSceneAsync(path, (LoadSceneMode)0 /* Single */) != null)
            {
                _log.LogInfo($"Loading OFCM scene from bundle: {map.Id} -> {path}");
                return true;
            }
            _log.LogWarning($"OFCM scene async load unavailable: {map.Id} -> {path}");
        }
        catch (Exception exception)
        {
            _log.LogWarning($"OFCM scene load failed: {map.Id} -> {path}: {exception.GetBaseException().Message}");
        }
        return false;
    }

    internal bool TryResolveMapScene(MapContentDefinition map, out string path)
    {
        if (_scenePaths.TryGetValue(map.Id, out path!)) return true;
        path = string.Empty;
        if (!TryGetBundle(map.Id, out var bundle) || bundle is null)
        {
            _log.LogWarning($"OFCM map bundle unavailable: {map.Id} -> {map.AssetBundleFile}");
            return false;
        }
        try
        {
            path = MapRoutes.SelectScenePath(map, ReadScenePaths(map, bundle));
            _scenePaths.Add(map.Id, path);
            return true;
        }
        catch (Exception exception)
        {
            _log.LogWarning($"OFCM map scene unavailable: {map.Id}: {exception.GetBaseException().Message}");
            return false;
        }
    }

    private IReadOnlyList<string> ReadScenePaths(MapContentDefinition map, object bundle)
    {
        var method = bundle.GetType().GetMethod("GetAllScenePaths", BindingFlags.Public | BindingFlags.Instance,
            binder: null, types: Type.EmptyTypes, modifiers: null);
        if (method == null)
        {
            // RF4 4.0.25034 strips GetAllScenePaths. Inspect the verified UnityFS index.
            var file = ResolveModFile(map.Id, map.AssetBundleFile!) ??
                throw new FileNotFoundException($"Missing scene bundle for '{map.Id}'.");
            return MapRoutes.ReadStreamedScenePaths(file);
        }
        var value = method.Invoke(bundle, null);
        if (value is string text) return new[] { text };
        var values = value is IEnumerable enumerable ? enumerable.Cast<object?>() : EnumerateArrayValues(value);
        return values.Select(item => item?.ToString()).OfType<string>().ToArray();
    }

    public bool TryInjectFishCatalog()
    {
        if (DateTime.UtcNow < _nextFishCatalogRetryUtc)
        {
            return false;
        }

        var type = FindType("RF4.Client.Assets.FishAssetCollection");
        if (type is null)
        {
            _nextFishCatalogRetryUtc = DateTime.UtcNow.AddSeconds(2);
            return false;
        }

        var instance = GetStaticMember(type, OfcmGameSymbols.Map("ehjeienekge"));
        if (instance is null)
        {
            _nextFishCatalogRetryUtc = DateTime.UtcNow.AddSeconds(2);
            return false;
        }

        var injected = TryInjectFishAssets(instance);
        _nextFishCatalogRetryUtc = injected
            ? DateTime.UtcNow.AddSeconds(10)
            : DateTime.UtcNow.AddSeconds(2);
        return injected;
    }

    public bool TryInjectFishAssets(object collection)
    {
        if (collection is null)
        {
            return false;
        }

        var member = FindInstanceMember(collection.GetType(), "assets");
        if (member is null)
        {
            return false;
        }

        var memberType = GetMemberType(member);
        if (memberType is null)
        {
            return false;
        }

        var current = GetMemberValue(member, collection);
        var elementType = GetArrayElementType(memberType) ??
                          FindType("RF4.Client.Assets.FishFamilyAsset");
        if (elementType is null)
        {
            return false;
        }

        // A collection can be recreated after a scene change. Deduplicate against
        // that collection, including distinct managed wrappers for the same native object.
        var existing = EnumerateArrayValues(current).OfType<object>().ToList();
        var pointers = existing.OfType<Il2CppObjectBase>().Select(asset => asset.Pointer).ToHashSet();
        var additions = new List<object>();
        var complete = true;
        foreach (var (sourceBundle, sourceAssetId, contentId) in EnumerateAssetOverrides())
        {
            if (!string.Equals(sourceBundle, "fishes", StringComparison.OrdinalIgnoreCase) ||
                _fishModels.Contains(contentId)) continue;
            if (!_fishFamilies.TryGetValue(contentId, out var loaded) || !IsAlive(loaded))
            {
                _fishFamilies.Remove(contentId);
                loaded = TryLoadOverrideAsset(sourceBundle, sourceAssetId, elementType);
                if (loaded is null || !elementType.IsInstanceOfType(loaded))
                {
                    complete = false;
                    continue;
                }
                _fishFamilies.Add(contentId, loaded);
            }
            if (loaded is Il2CppObjectBase native ? !pointers.Add(native.Pointer) : existing.Contains(loaded))
                continue;
            additions.Add(loaded);
        }
        if (additions.Count == 0) return complete;
        if (!TrySetArrayMember(member, collection, current, additions, elementType)) return false;
        _log.LogInfo($"OFCM fish catalog injected: {additions.Count} asset(s).");
        return complete;
    }

    public bool TryInjectMapCatalog()
    {
        if (DateTime.UtcNow < _nextMapCatalogRetryUtc)
        {
            return false;
        }

        var type = FindType(OfcmGameSymbols.Map("chjdjiohcbo"));
        if (type is null || _mapsByScene.Count == 0)
        {
            _nextMapCatalogRetryUtc = DateTime.UtcNow.AddSeconds(2);
            return false;
        }

        var scenes = _mapsByScene.Values
            .Where(map => !WaterRoutes.IsTrip(map))
            .Select(map => map.SceneName)
            .Where(scene => !string.IsNullOrWhiteSpace(scene))
            .Cast<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (scenes.Count == 0)
        {
            _nextMapCatalogRetryUtc = DateTime.UtcNow.AddSeconds(10);
            return true;
        }

        var injected = 0;
        var changed = 0;
        foreach (var memberName in new[] { "difbojhlonk", "lnoceaahppi", "oekoihiijjj" }.Select(OfcmGameSymbols.Map))
        {
            var member = FindStaticMember(type, memberName);
            if (member is null)
            {
                continue;
            }

            var current = GetMemberValue(member, null);
            var memberType = GetMemberType(member);
            if (memberType is null)
            {
                continue;
            }

            var elementType = GetArrayElementType(memberType);
            if (elementType != typeof(string) && elementType != FindType("System.String"))
            {
                // Il2Cpp string arrays are returned as generated string-array wrappers.
                if (elementType is null || elementType.Name != "String")
                {
                    continue;
                }
            }

            var existing = EnumerateArrayValues(current)
                .Select(value => value?.ToString())
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Cast<string>()
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var additions = scenes
                .Where(scene => !existing.Contains(scene))
                .Cast<object>()
                .ToList();
            if (additions.Count == 0)
            {
                injected++;
                continue;
            }

            if (TrySetArrayMember(member, null!, current, additions, elementType!))
            {
                injected++;
                changed++;
            }
        }

        if (injected == 0)
        {
            _nextMapCatalogRetryUtc = DateTime.UtcNow.AddSeconds(2);
            return false;
        }

        _nextMapCatalogRetryUtc = DateTime.UtcNow.AddSeconds(10);
        if (changed > 0) _log.LogInfo($"OFCM map catalog updated: {scenes.Count} scene(s) across {changed} list(s).");
        return true;
    }

    private IEnumerable<(string SourceBundle, string SourceAssetId, string ContentId)> EnumerateAssetOverrides()
    {
        foreach (var pair in _assetOverrides)
        {
            var separator = pair.Key.IndexOf('\0');
            if (separator <= 0 || separator >= pair.Key.Length - 1)
            {
                continue;
            }

            yield return (
                pair.Key[..separator],
                pair.Key[(separator + 1)..],
                pair.Value);
        }
    }

    private bool TrySetArrayMember(
        MemberInfo member,
        object target,
        object? current,
        IReadOnlyList<object> additions,
        Type elementType)
    {
        try
        {
            var currentLength = GetArrayLength(current);
            var arrayType = current?.GetType() ??
                            GetMemberType(member) ??
                            TryMakeArrayType(elementType);
            if (arrayType is null)
            {
                return false;
            }

            var capacity = currentLength + additions.Count;
            var replacement = CreateArray(arrayType, capacity);
            if (replacement is null)
            {
                return false;
            }

            for (var index = 0; index < currentLength; index++)
            {
                SetArrayValue(replacement, index, GetArrayValue(current!, index));
            }
            for (var index = 0; index < additions.Count; index++)
            {
                SetArrayValue(replacement, currentLength + index, additions[index]);
            }

            SetMemberValue(member, target, replacement);
            return true;
        }
        catch (Exception exception)
        {
            _log.LogWarning($"OFCM catalog array injection failed: {exception.GetBaseException().Message}");
            return false;
        }
    }

    private static Type? TryMakeArrayType(Type elementType)
    {
        try
        {
            return elementType.MakeArrayType();
        }
        catch
        {
            return null;
        }
    }

    private static Type? GetArrayElementType(Type memberType)
    {
        if (memberType.IsArray)
        {
            return memberType.GetElementType();
        }

        var itemProperty = memberType.GetProperty(
            "Item",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (itemProperty is not null)
        {
            return itemProperty.PropertyType;
        }

        return null;
    }

    private static IEnumerable<object?> EnumerateArrayValues(object? array)
    {
        if (array is null)
        {
            yield break;
        }

        var length = GetArrayLength(array);
        for (var index = 0; index < length; index++)
        {
            yield return GetArrayValue(array, index);
        }
    }

    private static Type? GetMemberType(MemberInfo member) =>
        member switch
        {
            FieldInfo field => field.FieldType,
            PropertyInfo property => property.PropertyType,
            _ => null
        };

    private static int GetArrayLength(object? array)
    {
        if (array is null)
        {
            return 0;
        }
        if (array is Array managedArray)
        {
            return managedArray.Length;
        }

        var length = array.GetType().GetProperty(
            "Length",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(array) ??
                     array.GetType().GetProperty(
                         "Count",
                         BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(array);
        return length is null ? 0 : Convert.ToInt32(length);
    }

    private static object? GetArrayValue(object array, int index)
    {
        if (array is Array managedArray)
        {
            return managedArray.GetValue(index);
        }

        var item = array.GetType().GetProperty(
            "Item",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        return item?.GetValue(array, new object[] { index });
    }

    private static object? CreateArray(Type arrayType, int length)
    {
        if (arrayType.IsArray)
        {
            return Array.CreateInstance(arrayType.GetElementType()!, length);
        }

        // Il2CppReferenceArray<T> takes an Int64 length, distinct from its pointer constructor.
        var ctor = arrayType.GetConstructor(new[] { typeof(long) });
        return ctor != null ? ctor.Invoke(new object[] { (long)length })
            : arrayType.GetConstructor(new[] { typeof(int) })?.Invoke(new object[] { length });
    }

    private static void SetArrayValue(object array, int index, object? value)
    {
        if (array is Array managedArray)
        {
            managedArray.SetValue(value, index);
            return;
        }

        var item = array.GetType().GetProperty(
            "Item",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (item is not null && item.CanWrite)
        {
            item.SetValue(array, value, new object[] { index });
            return;
        }

        var setter = array.GetType().GetMethod(
            "Set",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
            binder: null,
            types: new[] { typeof(int), item?.PropertyType ?? typeof(object) },
            modifiers: null);
        if (setter is null) throw new MissingMethodException(array.GetType().FullName, "set_Item");
        setter.Invoke(array, new[] { index, value });
    }

    private static MemberInfo? FindInstanceMember(Type type, string name)
    {
        var field = type.GetField(
            name,
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (field is not null)
        {
            return field;
        }

        var property = type.GetProperty(
            name,
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        return property;
    }

    private static object? GetStaticMember(Type type, string name)
    {
        var field = type.GetField(
            name,
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        if (field is not null)
        {
            return field.GetValue(null);
        }

        var property = type.GetProperty(
            name,
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        return property?.GetValue(null);
    }

    private static MemberInfo? FindStaticMember(Type type, string name)
    {
        var field = type.GetField(
            name,
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        if (field is not null)
        {
            return field;
        }

        var property = type.GetProperty(
            name,
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        return property;
    }

    private static object? GetMemberValue(MemberInfo member, object? target) =>
        member switch
        {
            FieldInfo field => field.GetValue(target),
            PropertyInfo property => property.GetValue(target),
            _ => null
        };

    private static void SetMemberValue(MemberInfo member, object? target, object? value)
    {
        switch (member)
        {
            case FieldInfo field:
                field.SetValue(target, value);
                break;
            case PropertyInfo property when property.CanWrite:
                property.SetValue(target, value);
                break;
            default:
                throw new InvalidOperationException($"Catalog member '{member.Name}' is not writable.");
        }
    }

    public bool PreloadAll()
    {
        var success = true;
        foreach (var contentId in _specs.Keys.OrderBy(value => value, StringComparer.Ordinal))
        {
            success &= TryGetBundle(contentId, out _);
        }

        return success;
    }

    public bool TryLoadAsset(string contentId, out object? asset)
    {
        asset = LoadAsset(contentId);
        return asset is not null;
    }

    public object? LoadAsset(string contentId)
    {
        if (!_specs.TryGetValue(contentId, out var spec) || string.IsNullOrWhiteSpace(spec.AssetPath))
        {
            _log.LogWarning($"OFCM asset not found or has no assetPath: {contentId}");
            return null;
        }

        // LoadAllAssets can return a different object first, e.g. a material instead of the prefab.
        // Assets loaded from bundles can be collected on scene changes while managed wrappers survive.
        if (_singleAssets.TryGetValue(contentId, out var cached))
        {
            if (IsAlive(cached))
            {
                return cached;
            }

            _singleAssets.Remove(contentId);
            _log.LogDebug($"OFCM asset cache expired: {contentId}.");
        }

        if (!TryGetBundle(contentId, out var bundle) || bundle is null)
        {
            return null;
        }

        try
        {
            var expected = AssetLoadPlan.For(spec.Kind, spec.AssetPath) switch
            {
                AssetLoadType.Sprite => typeof(UnityEngine.Sprite),
                AssetLoadType.Texture2D => typeof(UnityEngine.Texture2D),
                AssetLoadType.AudioClip => typeof(UnityEngine.AudioClip),
                AssetLoadType.GameObject => typeof(UnityEngine.GameObject),
                _ => null
            };
            var method = FindLoadAssetMethod(bundle.GetType(), expected);
            if (method is null)
            {
                _log.LogWarning($"AssetBundle.LoadAsset method not found for {contentId}.");
                return null;
            }

            var value = method.Invoke(bundle, new[] { (object)spec.AssetPath });
            if (value is null)
            {
                _log.LogWarning($"Asset not found: {contentId} -> {spec.AssetPath}");
                return null;
            }

            _singleAssets[contentId] = value;
            return value;
        }
        catch (Exception exception)
        {
            _log.LogWarning($"LoadAsset failed: {contentId} -> {spec.AssetPath}: {exception.Message}");
            return null;
        }
    }

    public IReadOnlyList<object> LoadAllAssets(string contentId)
    {
        if (_assetCache.TryGetValue(contentId, out var cached))
        {
            return cached;
        }
        if (!TryGetBundle(contentId, out var bundle) || bundle is null)
        {
            return Array.Empty<object>();
        }

        try
        {
            var method = bundle.GetType().GetMethod("LoadAllAssets", Type.EmptyTypes);
            if (method is null)
            {
                return Array.Empty<object>();
            }
            var value = method.Invoke(bundle, null);
            var assets = ToObjectList(value);
            _assetCache[contentId] = assets;
            return assets;
        }
        catch (Exception exception)
        {
            _log.LogWarning($"LoadAllAssets failed: {contentId}: {exception.Message}");
            return Array.Empty<object>();
        }
    }

    private void EnsureOriginalBundle(string name)
    {
        if (_originalBundles.TryGetValue(name, out var cached) && cached) return;

        // Hold the verified file open through the Unity load. The manifest cannot supply a path or digest.
        using var file = GameBaseline.OpenOriginalBundle(global::BepInEx.Paths.GameRootPath, name);
        var type = FindType("UnityEngine.AssetBundle") ??
            throw new InvalidOperationException("UnityEngine.AssetBundle is unavailable.");
        var find = typeof(UnityEngine.Resources).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Single(m => m.Name == "FindObjectsOfTypeAll" && m.IsGenericMethodDefinition &&
                m.GetParameters().Length == 0);
        var loaded = find.MakeGenericMethod(type).Invoke(null, null);
        var original = ToObjectList(loaded).OfType<UnityEngine.Object>()
            .SingleOrDefault(value => value && string.Equals(value.name, name, StringComparison.OrdinalIgnoreCase));
        if (original == null)
        {
            var load = type.GetMethod("LoadFromFile", new[] { typeof(string) });
            original = load?.Invoke(null, new object[] { file.Name }) as UnityEngine.Object;
            if (!original || !string.Equals(original!.name, name, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Could not load original gameBundle '{name}' from '{file.Name}'.");
        }
        _originalBundles[name] = original;
        _log.LogInfo($"OFCM original gameBundle ready: {name}.");
    }

    private bool TryGetBundle(string contentId, out object? bundle)
    {
        if (_loadedBundles.TryGetValue(contentId, out bundle))
        {
            if (IsAlive(bundle))
            {
                return true;
            }

            ForgetBundle(bundle);
            bundle = null;
        }
        if (!_specs.TryGetValue(contentId, out var spec))
        {
            _log.LogWarning($"OFCM bundle content not registered: {contentId}");
            return false;
        }
        var bundleKey = spec.Metadata.Sha256 ?? contentId;
#if OFCM_RF4_25034
        var map = spec.Map;
        var primary = map != null && WaterRoutes.IsIndependent(map);
        if (primary) bundleKey = "scene:" + contentId;
#endif
        if (!_loading.Add(contentId))
        {
            _log.LogWarning($"OFCM bundle dependency cycle detected at {contentId}.");
            return false;
        }

        try
        {
            foreach (var dependency in spec.Dependencies)
            {
                if (!TryGetBundle(dependency, out _))
                {
                    _log.LogWarning($"OFCM bundle dependency failed: {contentId} -> {dependency}");
                    return false;
                }
            }

            var path = ResolveModFile(contentId, spec.BundleFile);
            if (path is null)
            {
                return false;
            }

            var runtime = GetRuntimeUnityVersion();
            var identity = (path, bundleKey, spec.Metadata.UnityVersion, runtime);
            // Reuse only a verified, already loaded bundle from this same path and metadata.
            if (!_verifiedBundles.Contains(identity) || !_loadedBundlesByHash.ContainsKey(bundleKey))
            {
                var integrity = AssetBundleIntegrityVerifier.Verify(path, spec.Metadata, runtime);
                if (!integrity.IsValid)
                {
                    _log.LogError($"OFCM AssetBundle integrity check failed for {contentId}: {integrity.Error}");
                    return false;
                }
                _verifiedBundles.Add(identity);
            }

            if (spec.Metadata.GameBundle is { } original)
                EnsureOriginalBundle(original);

            if (_loadedBundlesByHash.TryGetValue(bundleKey, out bundle))
            {
                _loadedBundles[contentId] = bundle;
                return true;
            }

#if OFCM_RF4_25034
            if (primary) path = StreamedWaterScene.Prepare(map!, path, line => _log.LogInfo(line));
#endif
            var bundleType = FindType("UnityEngine.AssetBundle");
            var loadFromFile = bundleType?.GetMethod(
                "LoadFromFile",
                BindingFlags.Public | BindingFlags.Static,
                binder: null,
                types: new[] { typeof(string) },
                modifiers: null);
            if (loadFromFile is null)
            {
                _log.LogWarning("UnityEngine.AssetBundle.LoadFromFile is unavailable.");
                return false;
            }

            bundle = loadFromFile.Invoke(null, new object[] { path });
            if (bundle is null)
            {
                _log.LogWarning($"AssetBundle failed to load: {path}");
                return false;
            }

            _loadedBundles[contentId] = bundle;
            _loadedBundlesByHash[bundleKey] = bundle;
            _log.LogInfo($"Loaded OFCM AssetBundle: {contentId} -> {path}");
            return true;
        }
        catch (Exception exception)
        {
            _log.LogWarning($"OFCM AssetBundle loading failed for {contentId}: {exception.Message}");
            return false;
        }
        finally
        {
            _loading.Remove(contentId);
        }
    }

    private static string OverrideKey(string sourceBundle, string sourceAssetId) =>
        sourceBundle.Trim() + "\0" + sourceAssetId.Trim();

    private static bool IsAlive(object? value) =>
        value switch
        {
            null => false,
            UnityEngine.Object unity => unity != null,
            _ => true
        };

    private void ForgetBundle(object? bundle)
    {
        if (bundle is UnityEngine.Object dead)
        {
            var pointer = dead.Pointer;
            foreach (var key in _loadedBundles
                         .Where(pair => pair.Value is UnityEngine.Object value && value.Pointer == pointer)
                         .Select(pair => pair.Key)
                         .ToList())
            {
                _loadedBundles.Remove(key);
                _assetCache.Remove(key);
            }

            foreach (var key in _loadedBundlesByHash
                         .Where(pair => pair.Value is UnityEngine.Object value && value.Pointer == pointer)
                         .Select(pair => pair.Key)
                         .ToList())
            {
                _loadedBundlesByHash.Remove(key);
            }

            return;
        }

        foreach (var key in _loadedBundles
                     .Where(pair => ReferenceEquals(pair.Value, bundle))
                     .Select(pair => pair.Key)
                     .ToList())
        {
            _loadedBundles.Remove(key);
            _assetCache.Remove(key);
        }
    }

    private string? ResolveModFile(string contentId, string relativePath)
    {
        var host = _host;
        if (host is null)
        {
            return null;
        }

        var modDirectory = host.GetContentDirectory(contentId);
        if (modDirectory is null)
        {
            _log.LogWarning($"Unable to resolve owning mod directory for asset '{contentId}'.");
            return null;
        }

        var root = Path.GetFullPath(modDirectory);
        var candidate = Path.GetFullPath(Path.Combine(root, relativePath));
        var prefix = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
                     Path.DirectorySeparatorChar;
        if (candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && File.Exists(candidate))
        {
            return candidate;
        }

        if (_specs.TryGetValue(contentId, out var spec))
        {
            var cached = _downloader?.GetCachedPath(spec.Metadata.Sha256);
            if (!string.IsNullOrWhiteSpace(cached))
            {
                return cached;
            }
            // Installed packs work offline, even before the first login token.
            _downloader?.EnsureQueued(spec.Metadata.Sha256);
        }
        _log.LogWarning($"OFCM asset file not found locally or in cache: {relativePath}");
        return null;
    }

    private string? GetRuntimeUnityVersion()
    {
        if (_runtimeUnityVersionLoaded)
        {
            return _runtimeUnityVersion;
        }

        _runtimeUnityVersionLoaded = true;
        try
        {
            var applicationType = FindType("UnityEngine.Application");
            var property = applicationType?.GetProperty(
                "unityVersion",
                BindingFlags.Public | BindingFlags.Static);
            _runtimeUnityVersion = property?.GetValue(null) as string;
        }
        catch (Exception exception)
        {
            _log.LogWarning($"Unable to read UnityEngine.Application.unityVersion: {exception.Message}");
        }

        if (string.IsNullOrWhiteSpace(_runtimeUnityVersion))
        {
            _log.LogWarning("Game Unity version is unavailable; bundle Unity-version metadata cannot be checked.");
            _runtimeUnityVersion = null;
        }

        return _runtimeUnityVersion;
    }

    private static MethodInfo? FindLoadAssetMethod(Type bundleType, Type? expected)
    {
        var methods = bundleType.GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(m => m.Name == "LoadAsset" && m.GetParameters() is [{ ParameterType: var t }] && t == typeof(string))
            .ToList();
        var generic = methods.FirstOrDefault(m => m.IsGenericMethodDefinition && m.GetGenericArguments().Length == 1);
        if (expected != null && generic != null)
            return generic.MakeGenericMethod(expected);
        return methods.FirstOrDefault(m => !m.IsGenericMethod) ??
            generic?.MakeGenericMethod(FindType("UnityEngine.Object") ?? typeof(object));
    }

    private static IReadOnlyList<object> ToObjectList(object? value)
    {
        if (value is null)
        {
            return Array.Empty<object>();
        }
        if (value is object[] array)
        {
            return array;
        }
        if (value is IEnumerable enumerable)
        {
            return enumerable.Cast<object?>().Where(item => item is not null).Cast<object>().ToList();
        }
        return new[] { value };
    }

    private static Type? FindType(string fullName)
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            try
            {
                var type = assembly.GetType(fullName, throwOnError: false, ignoreCase: false);
                if (type is not null)
                {
                    return type;
                }
            }
            catch
            {
                // ignore partially loaded assemblies
            }
        }
        return null;
    }
}
