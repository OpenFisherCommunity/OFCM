using System.Collections;
using System.Reflection;
using BepInEx.Logging;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Rf4.Ofcm.Api;
using Rf4.Ofcm.Core;

namespace Rf4.Ofcm.BepInEx;

internal sealed partial class BepInExContentRuntime : IDisposable
{
    private static string ItemCatalogTypeName => OfcmGameSymbols.Map("ggpihadkneh");
    private static string ItemCatalogDictionaryField => OfcmGameSymbols.Map("eionfooedch");
    private static string ItemCatalogRebuildMethod => OfcmGameSymbols.Map("nkjkfcopapo");
    private static string BaseItemConfigType => OfcmGameSymbols.Map("jjpjbijlcgl");
    private static string LocalizationCatalogTypeName => OfcmGameSymbols.Map("nnfmkefpbdi");
    private static string LocalizationCatalogMemberName => OfcmGameSymbols.Map("hdnfafhbdnn");
    private static string LocalizationItemsMemberName => OfcmGameSymbols.Map("nbkhfhenbag");
    private const string ItemDescriptionTypeName = "RF4.Shared.ItemDescription";
    private static readonly object CatalogCaptureGate = new();
    private static object? _capturedCatalogDictionary;

    private readonly OfcmHost _host;
    private readonly ManualLogSource _log;
    private readonly BepInExAssetService _assetService;
    internal IContentView? View { get; }
    private object? _catalogDictionary;
    private bool _preparingCatalog;
    private int _catalogVersion = -1;
    private DateTime _nextCatalogRetryUtc = DateTime.MinValue;
    private bool _catalogUnavailableLogged;
    private bool _catalogBindingLogged;
    private IntPtr _localizationCatalogPointer;
    private IntPtr _localizationDictionaryPointer;
    private int _localizationVersion = -1;
    private bool _localizationErrorLogged;

    internal Action<IReadOnlyDictionary<string, int>>? ItemBindingsReady { get; set; }
    internal Action? ShowUiDemo { get; set; }
    private MapContentDefinition? _pendingMap;
    private uint? _pendingSpot;
    private Task<ModRpcResult>? _travelRequest;
    private DateTime _eventDeadline;
    internal OfcmOverlayUi? MapMenu { get; set; }
    internal Func<string, string, int, Task<ModRpcResult>>? PurchaseRequested { get; set; }
    internal Func<string, Task<ModRpcResult>>? ChatSendRequested { get; set; }

    internal static void ObserveCatalogDictionary(object? dictionary)
    {
        if (dictionary is null)
        {
            return;
        }

        lock (CatalogCaptureGate)
        {
            _capturedCatalogDictionary = dictionary;
        }
    }

    public BepInExContentRuntime(OfcmHost host, ManualLogSource log, BepInExAssetService assetService)
    {
        _host = host;
        _log = log;
        _assetService = assetService;
        _hasSceneBindings = host.Content.Maps.Any(map =>
            MapSceneObject.ForMap(map).Count != 0 || MapSceneMedia.ForMap(map).Count != 0 ||
            MapEnvironment.ForMap(map).HasOverrides);
        View = ContentView.Create(host, assetService, m => log.LogInfo(m));
    }

    internal void BeforeCatalogBuild(object dictionary)
    {
        lock (CatalogCaptureGate)
        {
            // Recovery below can invoke the patched rebuild method itself.
            if (_preparingCatalog) return;
            ObserveCatalogDictionary(dictionary);
            _nextCatalogRetryUtc = DateTime.MinValue;
            if (PrepareItemCatalog(dictionary))
                _catalogVersion = _host.Content.Items.Count;
            else
                _catalogVersion = -1;
        }
    }

    public void Tick()
    {
        TryInjectLocalization();
        // The result and place dialogs can open before the gear catalog
        // exists, and a water-only pack may never register any gear.
        View?.RegisterDescriptions();
        if (_host.Content.Items.Count == 0) return;
        lock (CatalogCaptureGate)
        {
            if (_preparingCatalog || DateTime.UtcNow < _nextCatalogRetryUtc) return;
            var dictionary = TryGetCatalogDictionary();
            // When the capture patch is unavailable, poll for readiness every frame.
            // Back off only on real errors, never on an uninitialized base catalog.
            if (dictionary is null) return;
            var itemVersion = _host.Content.Items.Count;
            if (_catalogVersion == itemVersion && ReferenceEquals(_catalogDictionary, dictionary)) return;
            if (TryInjectItemCatalog())
                _catalogVersion = itemVersion;
            else
                _nextCatalogRetryUtc = DateTime.UtcNow.AddSeconds(2);
        }
    }

    private void TryInjectLocalization()
    {
        try
        {
            var owner = FindType(LocalizationCatalogTypeName);
            var catalog = owner is null ? null : GetStaticMember(owner, LocalizationCatalogMemberName);
            var items = catalog is null ? null : GetMember(catalog, LocalizationItemsMemberName);
            if (items is null)
            {
                return;
            }

            var catalogPointer = GetNativePointer(catalog);
            var dictionaryPointer = GetNativePointer(items);
            var version = _host.Content.Fish.Count + _host.Content.Maps.Count;
            if (_localizationVersion == version &&
                _localizationCatalogPointer == catalogPointer &&
                _localizationDictionaryPointer == dictionaryPointer &&
                dictionaryPointer != IntPtr.Zero)
            {
                return;
            }

            var added = 0;
            foreach (var fish in _host.Content.Fish)
            {
                if (string.IsNullOrWhiteSpace(fish.FishKey) ||
                    string.IsNullOrWhiteSpace(fish.DisplayName) ||
                    GetCatalogItemConfig(items, fish.FishKey) is not null)
                {
                    continue;
                }

                AddLocalizationItem(items, fish.FishKey, fish.DisplayName.Trim());
                added++;
            }

            foreach (var map in _host.Content.Maps)
            {
                var displayName = ShortMapName(map.DisplayName);
                if (string.IsNullOrWhiteSpace(displayName))
                {
                    continue;
                }

                foreach (var key in MapLocalizationKeys(map))
                {
                    if (GetCatalogItemConfig(items, key) is not null)
                    {
                        continue;
                    }

                    AddLocalizationItem(items, key, displayName);
                    added++;
                }
            }

            _localizationCatalogPointer = catalogPointer;
            _localizationDictionaryPointer = dictionaryPointer;
            _localizationVersion = version;
            _localizationErrorLogged = false;
            if (added > 0)
            {
                _log.LogInfo(
                    $"OFCM localization catalog updated: added={added}, fish={_host.Content.Fish.Count}, " +
                    $"maps={_host.Content.Maps.Count}, dictionary={dictionaryPointer}.");
            }
        }
        catch (Exception exception)
        {
            if (!_localizationErrorLogged)
            {
                _localizationErrorLogged = true;
                _log.LogWarning($"OFCM localization catalog injection failed: {exception.GetBaseException().Message}");
            }
        }
    }

    private static IEnumerable<string> MapLocalizationKeys(MapContentDefinition map)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var value in new[] { map.SceneName, map.MapKey, map.ServerLocationKey, MapRoutes.LocationKey(map) })
        {
            var key = value?.Trim() ?? string.Empty;
            if (key.Length != 0 && seen.Add(key))
            {
                yield return key;
            }
        }
    }

    private static IntPtr GetNativePointer(object? value) =>
        value is Il2CppObjectBase native ? native.Pointer : IntPtr.Zero;

    private static string ShortMapName(string value)
    {
        var separator = value.IndexOf('·');
        return (separator >= 0 ? value[..separator] : value).Trim();
    }

    private static void AddLocalizationItem(object dictionary, string key, string name)
    {
        var itemType = FindType(ItemDescriptionTypeName) ??
                       throw new InvalidOperationException(
                           $"Localization item type not found: {ItemDescriptionTypeName}.");
        var item = Activator.CreateInstance(itemType) ??
                   throw new InvalidOperationException(
                       $"Unable to instantiate localization item type: {itemType.FullName}.");
        SetMember(item, "systemId", key);
        SetMember(item, "name", name);
        SetMember(item, "description", name);
        SetMember(item, "ready", true);
        SetMember(item, "hidden", false);
        CatalogAdd(dictionary, key, item);
    }

    private static object? GetStaticMember(Type type, string name)
    {
        var field = type.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        if (field is not null) return field.GetValue(null);
        var property = type.GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        if (property is not null) return property.GetValue(null);
        var method = type.GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
            binder: null, types: Type.EmptyTypes, modifiers: null);
        return method?.Invoke(null, null);
    }

    public string Describe()
    {
        var items = _host.Content.Items.Count;
        var gears = _host.Content.Gears.Count;
        var maps = _host.Content.Maps.Count;
        var assets = _host.Content.Assets.Count;
        var fish = _host.Content.Fish.Count;
        return $"items={items}, gears={gears}, maps={maps}, assets={assets}, fish={fish}";
    }

    public ChatCommandResult ExecuteOfcmCommand(ChatCommandContext context)
    {
        var topic = context.Arguments.Count > 0
            ? context.Arguments[0].ToLowerInvariant()
            : string.Empty;
        return topic switch
        {
            "" => ChatCommandResult.HandledLocal(
                $"OFCM: {Describe()}. Commands: !ofcm mods, items, maps, places, shops, commands, ui, chat, buy."),
            "shops" => ChatCommandResult.HandledLocal(DescribeShops()),
            "items" => ChatCommandResult.HandledLocal(DescribeItems()),
            "maps" => ChatCommandResult.HandledLocal(ShowMapList()),
            "places" => ChatCommandResult.HandledLocal(ShowPlaces(context.Arguments)),
            "mods" => ChatCommandResult.HandledLocal(DescribeMods()),
            "commands" => ChatCommandResult.HandledLocal(DescribeCommands()),
            "ui" => ShowUiDemoResult(),
            "chat" => SendChatCommand(context.Arguments),
            "buy" => SendBuyCommand(context.Arguments),
            _ => ChatCommandResult.HandledLocal("Usage: !ofcm [mods|items|maps|places|shops|commands|ui|chat|buy]")
        };
    }

    private ChatCommandResult SendChatCommand(IReadOnlyList<string> arguments)
    {
        var message = string.Join(" ", arguments.Skip(1)).Trim();
        if (message.Length == 0)
        {
            return ChatCommandResult.HandledLocal("Usage: !ofcm chat <message>");
        }
        if (ChatSendRequested is null)
        {
            return ChatCommandResult.HandledLocal("OFCM chat service is unavailable.");
        }
        _ = RunChatSendAsync(message);
        return ChatCommandResult.HandledLocal("OFCM chat message queued.");
    }

    private async Task RunChatSendAsync(string message)
    {
        try
        {
            var result = await ChatSendRequested!(message);
            if (!result.Ok)
            {
                _log.LogWarning($"OFCM chat send failed: {result.Error}");
            }
        }
        catch (Exception exception)
        {
            _log.LogWarning($"OFCM chat send failed: {exception.Message}");
        }
    }

    private ChatCommandResult SendBuyCommand(IReadOnlyList<string> arguments)
    {
        if (arguments.Count < 3)
        {
            return ChatCommandResult.HandledLocal("Usage: !ofcm buy <shopId> <itemId> [quantity]");
        }
        var quantity = 1;
        if (arguments.Count >= 4 && (!int.TryParse(arguments[3], out quantity) || quantity <= 0 || quantity > 99))
        {
            return ChatCommandResult.HandledLocal("Quantity must be 1..99.");
        }
        if (PurchaseRequested is null)
        {
            return ChatCommandResult.HandledLocal("OFCM purchase service is unavailable.");
        }
        _ = RunPurchaseAsync(arguments[1], arguments[2], quantity);
        return ChatCommandResult.HandledLocal("OFCM purchase request queued.");
    }

    private async Task RunPurchaseAsync(string shopId, string itemId, int quantity)
    {
        try
        {
            var result = await PurchaseRequested!(shopId, itemId, quantity);
            if (!result.Ok)
            {
                _log.LogWarning($"OFCM purchase failed: {result.Error}");
            }
        }
        catch (Exception exception)
        {
            _log.LogWarning($"OFCM purchase failed: {exception.Message}");
        }
    }

    private string DescribeMods()
    {
        var manifest = _host.CreateContentManifest();
        if (manifest.Mods.Count == 0)
        {
            return "No OFCM mods loaded.";
        }
        return string.Join("; ", manifest.Mods.Select(mod =>
            $"{mod.Id} {mod.Version} [sides={string.Join(",", mod.Sides)}]"));
    }

    private ChatCommandResult ShowUiDemoResult()
    {
        if (ShowUiDemo is null)
        {
            return ChatCommandResult.HandledLocal("OFCM default UI is disabled.");
        }
        ShowUiDemo();
        return ChatCommandResult.HandledLocal("OFCM UI demo shown.");
    }

    public ChatCommandResult ExecuteMapCommand(ChatCommandContext context)
    {
        if (context.Arguments.Count == 0)
        {
            return ChatCommandResult.HandledLocal(ShowMapList());
        }

        var query = context.Arguments[0];
        var map = MapRoutes.Find(_host.Content.Maps, query);
        if (map is null)
        {
            return ChatCommandResult.HandledLocal($"Map not found: {query}");
        }

        if (WaterRoutes.IsTrip(map))
            return ChatCommandResult.HandledLocal("请从游戏的水域选择界面前往" + map.DisplayName + "。");
        if (context.Arguments.Count == 1) return ChatCommandResult.HandledLocal(RequestMap(map));
        if (context.Arguments.Count == 2 && uint.TryParse(context.Arguments[1], out var spot))
            return ChatCommandResult.HandledLocal(RequestMap(map, spot));
        return ChatCommandResult.HandledLocal("Usage: !map <map-key> [spot]");
    }

    private string ShowMapList()
    {
        var maps = _host.Content.Maps.OrderBy(m => m.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(m => m.Id, StringComparer.Ordinal).ToArray();
        if (maps.Length == 0 || MapMenu == null ||
            !MapMenu.ShowMaps(maps, map => ShowTravelMessage(RequestMap(map)), _assetService.LoadMapThumbnail,
                _assetService.LoadMapPreview))
            return DescribeMaps();
        return $"OFCM maps: {maps.Length}";
    }

    internal void ShowTravelMessage(string message)
    {
        if (MapMenu?.IsAvailable == true) MapMenu.ShowNotification(message, 5);
        else BepInExChatCommandBridge.TryShowLocalMessage(_log, message);
    }

    private string RequestMap(MapContentDefinition map, uint? spot = null)
    {
        if (_pendingMap != null || _arrival != null || _placeRequest != null) return "A map request is already in progress.";
        if (spot.HasValue && !MapRoutes.SpotSpawns(map).ContainsKey(spot.Value))
            return $"No spawn for spot {spot} on {map.DisplayName}.";
        if (!MapRoutes.UsesServerTravel(map))
            return TryLoadUnityScene(map) ? $"Loading map: {map.DisplayName} ({map.SceneName})"
                : $"Failed to load map scene: {map.SceneName}";
        if (!_assetService.TryPrepareMapScene(map.Id)) return $"Map scene unavailable: {map.SceneName}";
        _pendingMap = map;
        _pendingSpot = spot;
        _travelRequest = spot.HasValue ? _host.Maps.TeleportToSpotAsync(map.Id, spot.Value)
            : _host.Maps.TeleportAsync(map.Id);
        return $"Requesting travel to {map.DisplayName}…";
    }

    // Both the command and RPC event bridge run on Unity's main thread. An event
    // can arrive before its HTTP reply. Only the matching event triggers loading.
    internal bool AcceptsMapSpot(MapContentDefinition map, uint? spot) =>
        MapArrival.MatchesRequest(_pendingMap, _pendingSpot, map, spot);

    internal void FinishMapRequest(MapContentDefinition map)
    {
        if (_pendingMap?.Id != map.Id) return;
        _pendingMap = null;
        _pendingSpot = null;
        _travelRequest = null;
    }

    internal void TickMapTravel()
    {
        TickArrival();
        TickSceneObjects();
        TickPlaceRequest();
        if (_pendingMap is not { } map) return;
        if (_travelRequest is { } request)
        {
            if (!request.IsCompleted) return;
            _travelRequest = null;
            try
            {
                var result = request.GetAwaiter().GetResult();
                if (result.Ok)
                {
                    _eventDeadline = DateTime.UtcNow.AddSeconds(15);
                    return;
                }
                ShowTravelMessage($"Travel to {map.DisplayName} failed: {result.Error}");
            }
            catch (Exception exception)
            {
                ShowTravelMessage($"Travel to {map.DisplayName} failed: {exception.GetBaseException().Message}");
            }
        }
        else
        {
            if (DateTime.UtcNow < _eventDeadline) return;
            ShowTravelMessage($"No scene event for {map.DisplayName}. Reconnect to sync your location.");
        }
        FinishMapRequest(map);
    }

    public void Dispose()
    {
        View?.Dispose();
        lock (CatalogCaptureGate)
        {
            _capturedCatalogDictionary = null;
            _catalogDictionary = null;
        }
        CancelArrival();
        ClearSceneMedia();
        RestoreEnvironment();
        ClearSceneObjects();
        // Unity asset bundles live for the process lifetime unless explicitly unloaded.
    }

    private bool TryInjectItemCatalog() => PrepareItemCatalog(null);

    private bool PrepareItemCatalog(object? incoming)
    {
        var items = _host.Content.Items;
        if (items.Count == 0)
        {
            return false;
        }

        _preparingCatalog = true;
        try
        {
            var catalogType = FindType(ItemCatalogTypeName);
            var dictionary = incoming ?? TryGetCatalogDictionary();
            if (catalogType is null || dictionary is null)
            {
                if (!_catalogUnavailableLogged)
                {
                    _catalogUnavailableLogged = true;
                    _log.LogInfo(
                        $"OFCM item catalog not ready yet: type={catalogType?.FullName ?? "null"}, " +
                        $"dictionary={dictionary?.GetType().FullName ?? "null"}.");
                }

                return false;
            }

            var rebuild = catalogType.GetMethod(
                ItemCatalogRebuildMethod,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (rebuild is null || rebuild.GetParameters().Length != 1)
            {
                _log.LogWarning("Item catalog rebuild method was not found.");
                return false;
            }

            var usedIds = GetUsedNumericIds(dictionary);
            var existingCatalogIds = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var item in items)
            {
                if (!CatalogContains(dictionary, item.SystemId))
                {
                    continue;
                }
                var existing = GetExistingItemNumericId(dictionary, item.SystemId);
                if (existing.HasValue)
                {
                    existingCatalogIds[item.SystemId] = existing.Value;
                }
            }

            var allocation = ItemNumericIdAllocator.Allocate(
                _host.ModsDirectory,
                items,
                usedIds,
                existingCatalogIds);
            foreach (var item in items.Where(item => item.NumericId.HasValue))
            {
                _log.LogWarning(
                    $"Ignoring mod-declared numericId={item.NumericId} for '{item.Id}'; OFCM assigns IDs centrally.");
            }
            var bindings = allocation.BySystemId;
            var pending = PrepareConfigs(items, bindings, dictionary);
            if (pending.Count == 0 && ReferenceEquals(_catalogDictionary, dictionary))
                return true;

            foreach (var key in pending.Keys)
            {
                if (bindings[key] <= 0 || !usedIds.Add(bindings[key]))
                    throw new InvalidOperationException($"Invalid or occupied ID for {key}: {bindings[key]}.");
            }

            var inserted = new List<string>(pending.Count);
            var remove = dictionary.GetType().GetMethod("Remove", new[] { typeof(string) });
            if (dictionary is not IDictionary && remove is null)
                throw new InvalidOperationException("The catalog cannot roll back an insertion.");
            try
            {
                foreach (var (key, config) in pending)
                {
                    CatalogAdd(dictionary, key, config);
                    inserted.Add(key);
                    _log.LogInfo($"Injected item config {key}, numericId={bindings[key]}.");
                }
                if (incoming is null)
                    rebuild.Invoke(null, new[] { dictionary });
                ItemNumericIdAllocator.Commit(_host.ModsDirectory, allocation.State);
            }
            catch
            {
                foreach (var key in inserted)
                {
                    if (dictionary is IDictionary managed)
                        managed.Remove(key);
                    else
                        remove!.Invoke(dictionary, new object[] { key });
                }
                if (incoming is null && inserted.Count != 0)
                    rebuild.Invoke(null, new[] { dictionary });
                throw;
            }

            _catalogDictionary = dictionary;
            _log.LogInfo($"OFCM catalog {(incoming is null ? "recovered" : "prepared before indexing")}: " +
                         $"added={inserted.Count}, bound={bindings.Count}.");
            if (bindings.Count > 0)
                ItemBindingsReady?.Invoke(bindings);

            return true;
        }
        catch (Exception exception)
        {
            _log.LogWarning($"OFCM item catalog injection failed: {exception}");
            return false;
        }
        finally
        {
            _preparingCatalog = false;
        }
    }

    private object CreateItemConfig(ItemContentDefinition item, int numericId, object dictionary)
    {
        var template = item.TemplateSystemId is null
            ? null
            : GetCatalogItemConfig(dictionary, item.TemplateSystemId);
        return CreateFromTemplate(item, numericId, template);
    }

    private object CreateFromTemplate(ItemContentDefinition item, int numericId, object? template)
    {
        if (item.TemplateSystemId is not null && template is null)
        {
            throw new InvalidOperationException(
                $"Item template not found: {item.SystemId} -> {item.TemplateSystemId}");
        }

        var templateTypeName = template is null ? null : GetNativeClassName(template);
        if (template is not null && string.IsNullOrWhiteSpace(templateTypeName))
        {
            throw new InvalidOperationException(
                $"Unable to read native IL2CPP type for item template: {item.SystemId} <- {item.TemplateSystemId}");
        }

        var requestedTypeName = item.ConfigTypeName;
        if (string.IsNullOrWhiteSpace(requestedTypeName))
        {
            requestedTypeName = templateTypeName is null
                ? BaseItemConfigType
                : templateTypeName.Split('.', '+').Last();
        }

        var requestedType = FindType(requestedTypeName);
        if (requestedType is null)
        {
            var suggestion = ContentNameMatcher.SuggestClosest(
                requestedTypeName,
                EnumerateLoadedTypeNames());
            throw new InvalidOperationException(
                $"Item config type not found: {requestedTypeName}" +
                (suggestion is null ? "." : $". Did you mean {suggestion}?"));
        }
        if (template is null && !string.Equals(requestedTypeName, BaseItemConfigType, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Item with configType={requestedTypeName} requires templateSystemId.");
        }
        if (template is not null &&
            !string.Equals(
                templateTypeName!.Split('.', '+').Last(),
                requestedTypeName,
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Item template type mismatch: {item.SystemId} <- {item.TemplateSystemId} is {templateTypeName}, " +
                $"but configType is {requestedTypeName}.");
        }

        _log.LogInfo(
            $"OFCM item config validated: {item.SystemId}, target={requestedTypeName}, " +
            $"template={item.TemplateSystemId ?? "none"}, native={GetNativeClassName(template)}.");
        var config = Activator.CreateInstance(requestedType, nonPublic: true) ??
                     throw new InvalidOperationException($"Unable to instantiate item config type: {requestedType.FullName}");
        if (template is not null && !ReferenceEquals(template, config))
        {
            int copied;
            try
            {
                copied = ItemTemplateCopier.Copy(
                    template, config, value => ReadTemplateValue(value, requestedType.Assembly));
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException(
                    $"Cannot copy item {item.SystemId} from template {item.TemplateSystemId} " +
                    $"as {requestedTypeName}: {exception.Message}", exception);
            }

            _log.LogInfo(
                $"OFCM item template cloned: {item.SystemId} <- {item.TemplateSystemId}, " +
                $"target={GetNativeClassName(config)}, members={copied}.");
        }

        SetMember(config, "chfafilgifj", item.SystemId);
        if (item.ItemFamilyKey is not null || template is null)
            SetMember(config, "hbeoppcmhgg", item.ItemFamilyKey ?? item.SystemId);
        SetMember(config, "nhjofmmmngl", item.DisplayNameKey ?? item.DisplayName);
        // This client resolves the model from icjbboidfga (falling back to
        // the display key). A translated name must never become an asset ID.
        var assetKey = item.Properties.TryGetValue("assetKey", out var key) && !string.IsNullOrWhiteSpace(key)
            ? key.Trim()
            : template is not null && (item.AssetIds.Count == 0 || _assetService?.HasGearModel(item.SystemId) == true ||
                View?.Find(item.SystemId) != null ||
                item.Properties.ContainsKey("previewModel") || item.Properties.ContainsKey("previewEffect") ||
                item.Properties.ContainsKey("shopIcon") || item.Properties.ContainsKey("inventoryIcon"))
                ? GetMember(template, "mnaoppceedb") as string ?? item.TemplateSystemId
                : item.DescriptionKey;
        SetMember(config, "icjbboidfga", assetKey ?? string.Empty);
        if (item.BrandKey is not null || template is null)
            SetMember(config, "lleaklpfafc", item.BrandKey ?? string.Empty);
        SetMember(config, "iofbjlaadfg", numericId);
        SetMember(config, "mgkfaekpnoj", Enum.ToObject(GetMemberType(config, "mgkfaekpnoj") ?? typeof(int), item.CategoryId));

        ApplyFields(config, item);

        if (View?.Find(item.SystemId) is { } view)
        {
            SetMember(config, "nhjofmmmngl", view.Id);
            SetMember(config, "lleaklpfafc", view.Manufacturer);
        }

        return config;
    }

    public bool TryLoadScene(string sceneName)
    {
        var map = MapRoutes.Find(_host.Content.Maps, sceneName);
        return map is not null
            ? TryLoadUnityScene(map)
            : TryLoadUnityScene(sceneName);
    }

    public bool TryLoadScene(MapContentDefinition map) => TryLoadUnityScene(map);

    private bool TryLoadUnityScene(MapContentDefinition map)
    {
        if (!string.IsNullOrWhiteSpace(map.AssetBundleFile))
        {
            return _assetService.TryLoadMapScene(map);
        }
        return TryLoadUnityScene(map.SceneName);
    }

    private bool TryLoadUnityScene(string sceneName)
    {
        try
        {
            var sceneManager = FindType("UnityEngine.SceneManagement.SceneManager");
            if (sceneManager is null)
            {
                return false;
            }

            var loadScene = sceneManager.GetMethod(
                "LoadScene",
                BindingFlags.Public | BindingFlags.Static,
                binder: null,
                types: new[] { typeof(string) },
                modifiers: null);
            if (loadScene is not null)
            {
                loadScene.Invoke(null, new object[] { sceneName });
                return true;
            }

            var loadSceneAsync = sceneManager.GetMethod(
                "LoadSceneAsync",
                BindingFlags.Public | BindingFlags.Static,
                binder: null,
                types: new[] { typeof(string) },
                modifiers: null);
            if (loadSceneAsync is not null)
            {
                loadSceneAsync.Invoke(null, new object[] { sceneName });
                return true;
            }

            return false;
        }
        catch (Exception exception)
        {
            _log.LogWarning($"Scene load failed for '{sceneName}': {exception}");
            return false;
        }
    }

    private object? TryGetCatalogDictionary()
    {
        try
        {
            lock (CatalogCaptureGate)
            {
                if (_capturedCatalogDictionary is not null)
                {
                    return _capturedCatalogDictionary;
                }
            }

            var catalogType = FindType(ItemCatalogTypeName);
            if (catalogType is null)
            {
                return null;
            }

            var field = catalogType.GetField(
                ItemCatalogDictionaryField,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            var fieldRaw = field?.GetValue(null);
            if (fieldRaw is not null)
            {
                return fieldRaw;
            }

            // Il2CppInterop 通常把 IL2CPP 静态字段生成为静态属性，而不是 CLR 字段。
            var property = catalogType.GetProperty(
                ItemCatalogDictionaryField,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            var propertyRaw = property?.GetValue(null);
            if (propertyRaw is not null)
            {
                return propertyRaw;
            }

            if (!_catalogBindingLogged)
            {
                _catalogBindingLogged = true;
                _log.LogInfo(
                    $"OFCM catalog binding probe: field={(field is null ? "missing" : fieldRaw?.GetType().FullName ?? "null")}, " +
                    $"property={(property is null ? "missing" : propertyRaw?.GetType().FullName ?? "null")}, " +
                    $"fieldIsDictionary={fieldRaw is IDictionary}, propertyIsDictionary={propertyRaw is IDictionary}.");
            }

            return null;
        }
        catch
        {
            return null;
        }
    }

    private string? ResolveModFile(string contentId, string relativePath)
    {
        var modDirectory = _host.GetContentDirectory(contentId);
        if (modDirectory is null)
        {
            _log.LogWarning($"Unable to resolve owning mod directory for content '{contentId}'.");
            return null;
        }

        var root = Path.GetFullPath(modDirectory);
        var candidate = Path.GetFullPath(Path.Combine(root, relativePath));
        var prefix = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
                     Path.DirectorySeparatorChar;
        if (!candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !File.Exists(candidate))
        {
            _log.LogWarning($"OFCM content file not found or outside mod directory: {relativePath}");
            return null;
        }

        return candidate;
    }

    private string DescribeShops()
    {
        var entries = _host.Content.All.Where(d => d.Kind == "shop").Select(d =>
        {
            var text = d.Properties.TryGetValue("command", out var cmd) && !string.IsNullOrWhiteSpace(cmd)
                ? "!" + cmd.TrimStart('!') : d.Id;
            return $"{d.DisplayName} · {text}";
        }).ToArray();
        return entries.Length == 0 ? "还没有注册社区商店。" : "社区商店：" + string.Join("；", entries);
    }

    private string DescribeItems()
    {
        var items = _host.Content.Items;
        if (items.Count == 0)
        {
            return "No OFCM item definitions are registered.";
        }

        return "OFCM items: " + string.Join(", ", items.Take(20).Select(item => item.Id));
    }

    private string DescribeMaps()
    {
        var maps = _host.Content.Maps;
        if (maps.Count == 0)
        {
            return "No OFCM maps are registered.";
        }

        return "OFCM maps: " + string.Join(", ", maps.Take(20).Select(map => $"{map.MapKey}={map.DisplayName}"));
    }

    private string DescribeCommands()
    {
        var commands = _host.Chat.Commands;
        return commands.Count == 0
            ? "No OFCM chat commands are registered."
            : "OFCM commands: " + string.Join(", ", commands.Select(command => "!" + command.Name));
    }

    private static string GetNativeClassName(object? instance)
    {
        if (instance is not Il2CppObjectBase il2CppObject)
        {
            return string.Empty;
        }

        try
        {
            var pointer = IL2CPP.Il2CppObjectBaseToPtr(il2CppObject);
            if (pointer == IntPtr.Zero)
            {
                return string.Empty;
            }

            var klass = IL2CPP.il2cpp_object_get_class(pointer);
            return klass == IntPtr.Zero ? string.Empty : IL2CPP.il2cpp_class_get_name_(klass) ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static IEnumerable<string> EnumerateLoadedTypeNames()
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type[] types;
            try
            {
                types = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException exception)
            {
                types = exception.Types.Where(type => type is not null).Cast<Type>().ToArray();
            }
            catch
            {
                continue;
            }

            foreach (var type in types)
            {
                yield return type.Name;
            }
        }
    }

    private static ItemTemplateCopier.View ReadTemplateValue(object value, Assembly configAssembly)
    {
        if (value is Il2CppArrayBase array)
        {
            return new(array.Pointer, array, array.Length);
        }

        var wrapper = value.GetType();
        if (value is not Il2CppObjectBase instance || wrapper.Assembly != configAssembly)
        {
            throw new InvalidOperationException($"Unsupported template reference: {wrapper}.");
        }

        // The catalog exposes a base wrapper. Project it to the native type before
        // enumerating properties, including for nested parts such as reel spools.
        var nativeName = GetNativeClassName(instance);
        if (wrapper.Name == nativeName)
        {
            return new(instance.Pointer, instance);
        }

        var type = configAssembly.GetType(nativeName);
        if (type is null || !wrapper.IsAssignableFrom(type))
        {
            throw new InvalidCastException($"Cannot read {wrapper} as '{nativeName}'.");
        }

        var projected = typeof(Il2CppObjectBase).GetMethod(nameof(Il2CppObjectBase.Cast), Type.EmptyTypes)!
            .MakeGenericMethod(type).Invoke(instance, null)
            ?? throw new InvalidCastException($"Cannot cast template reference to {type}.");
        return new(instance.Pointer, projected);
    }

    private static object? GetCatalogItemConfig(object dictionary, string systemID)
    {
        if (dictionary is IDictionary managedDictionary)
        {
            return managedDictionary[systemID];
        }

        var tryGet = dictionary.GetType()
            .GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .FirstOrDefault(method =>
                method.Name == "TryGetValue" &&
                method.GetParameters().Length == 2 &&
                method.GetParameters()[0].ParameterType == typeof(string));
        if (tryGet is null)
        {
            return null;
        }

        var args = new object?[] { systemID, null };
        return tryGet.Invoke(dictionary, args) is true ? args[1] : null;
    }

    private static int? GetExistingItemNumericId(object dictionary, string systemID)
    {
        var value = GetCatalogItemConfig(dictionary, systemID);
        var id = GetMember(value, "iofbjlaadfg");
        return id is null ? null : Convert.ToInt32(id);
    }

    private static HashSet<int> GetUsedNumericIds(object dictionary)
    {
        var result = new HashSet<int>();
        if (dictionary is IDictionary managedDictionary)
        {
            foreach (DictionaryEntry entry in managedDictionary)
            {
                AddUsedNumericId(result, entry.Value);
            }

            return result;
        }

        var getEnumerator = dictionary.GetType().GetMethod("GetEnumerator", Type.EmptyTypes);
        var enumerator = getEnumerator?.Invoke(dictionary, null);
        if (enumerator is null)
        {
            return result;
        }

        var moveNext = enumerator.GetType().GetMethod("MoveNext", Type.EmptyTypes);
        while (moveNext?.Invoke(enumerator, null) is true)
        {
            var current = enumerator.GetType().GetProperty("Current")?.GetValue(enumerator) ??
                             enumerator.GetType().GetProperty("current")?.GetValue(enumerator);
            AddUsedNumericId(result, GetMember(current, "Value") ?? GetMember(current, "value"));
        }

        return result;
    }

    private static void AddUsedNumericId(HashSet<int> result, object? itemConfig)
    {
        var id = GetMember(itemConfig, "iofbjlaadfg");
        if (id is null)
        {
            return;
        }

        try
        {
            result.Add(Convert.ToInt32(id));
        }
        catch
        {
            // Ignore malformed third-party catalog entries.
        }
    }

    private static bool CatalogContains(object dictionary, string key)
    {
        if (dictionary is IDictionary managedDictionary)
        {
            return managedDictionary.Contains(key);
        }

        var contains = dictionary.GetType()
            .GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .FirstOrDefault(method =>
                method.Name == "ContainsKey" &&
                method.GetParameters().Length == 1 &&
                method.GetParameters()[0].ParameterType == typeof(string));
        return contains?.Invoke(dictionary, new object[] { key }) is true;
    }

    private static void CatalogAdd(object dictionary, string key, object value)
    {
        if (dictionary is IDictionary managedDictionary)
        {
            managedDictionary.Add(key, value);
            return;
        }

        var add = dictionary.GetType()
            .GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .FirstOrDefault(method =>
                method.Name == "Add" &&
                method.GetParameters().Length == 2 &&
                method.GetParameters()[0].ParameterType == typeof(string));
        if (add is null)
        {
            throw new InvalidOperationException("Item catalog dictionary Add method was not found.");
        }

        add.Invoke(dictionary, new[] { (object)key, value });
    }

    private static void SetMember(object instance, string name, object? value)
    {
        name = OfcmGameSymbols.Map(name);
        var type = instance.GetType();
        var field = FindField(type, name);
        if (field is not null)
        {
            field.SetValue(instance, ConvertValue(value, field.FieldType));
            return;
        }

        var property = FindProperty(type, name);
        if (property is not null && property.CanWrite)
        {
            property.SetValue(instance, ConvertValue(value, property.PropertyType));
        }
    }

    private static Type? GetMemberType(object instance, string name)
    {
        name = OfcmGameSymbols.Map(name);
        return FindField(instance.GetType(), name)?.FieldType ??
               FindProperty(instance.GetType(), name)?.PropertyType;
    }

    private static object? ConvertValue(object? value, Type targetType)
    {
        if (value is null)
        {
            return targetType.IsValueType ? Activator.CreateInstance(targetType) : null;
        }

        var underlying = Nullable.GetUnderlyingType(targetType) ?? targetType;
        if (underlying.IsEnum)
        {
            return value is string text
                ? Enum.Parse(underlying, text, ignoreCase: true)
                : Enum.ToObject(underlying, Convert.ToInt32(value));
        }

        if (underlying == typeof(string))
        {
            return Convert.ToString(value) ?? string.Empty;
        }

        if (underlying == typeof(bool))
        {
            return value is bool boolean
                ? boolean
                : bool.Parse(Convert.ToString(value) ?? "false");
        }

        return Convert.ChangeType(value, underlying, System.Globalization.CultureInfo.InvariantCulture);
    }

    private static FieldInfo? FindField(Type type, string name)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            var field = current.GetField(
                name,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            if (field is not null)
            {
                return field;
            }
        }

        return null;
    }

    private static PropertyInfo? FindProperty(Type type, string name)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            var property = current.GetProperty(
                name,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            if (property is not null)
            {
                return property;
            }
        }

        return null;
    }

    private static object? GetMember(object? instance, string name)
    {
        if (instance is null)
        {
            return null;
        }

        name = OfcmGameSymbols.Map(name);
        return FindField(instance.GetType(), name)?.GetValue(instance) ??
               FindProperty(instance.GetType(), name)?.GetValue(instance);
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
                // Ignore dynamic or partially loaded assemblies.
            }
        }

        return null;
    }
}

