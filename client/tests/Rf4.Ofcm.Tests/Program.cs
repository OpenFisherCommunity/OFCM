using System.Net;
using System.Text.Json;
using Rf4.Ofcm.Api;
using Rf4.Ofcm.BepInEx;
using Rf4.Ofcm.Core;

var tests = new (string Name, Action Run)[]
{
    ("native shelves require a matching local counter", NativeShelfBindings),
    ("login change replays only the latest item bindings", RebindAfterLogin),
    ("manifest parses", ManifestParses),
    ("runtime contract derives owned requirements and rejects unsupported combinations", RuntimeContract),
    ("water layout permits shared edges but detects gaps and overlaps", WaterPartitions),
    ("independent travel separates scene and location without a host", IndependentTravel),
    ("shopless providers require a matching counter, owner and item", PlacedShelf),
    ("asset loaders skip unused and shared generic targets by default", AssetLoaderTargets),
    ("original dependencies allow shared readers but exclude patch writers", OriginalModelDependencies),
    ("park blocks reboarding and deck teardown returns the rider once", RideLifecycle),
    ("parked skiff separates deck, helm and directed landing", DeckActions),
    ("trolling survives lost input while manual drives and unsafe sessions brake", TrollingFocus),
    ("motor sound loops, steering and independent tyre travel follow the ride", VehicleResponse),
    ("boat hulls, engines and skin textures are scoped and validated", BoatBindings),
    ("gear models follow scoped item identities", StandaloneGear),
    ("gear model claims and invalid bindings are isolated", GearModelConflicts),
    ("gear icons and bound materials reject GameObject requests", GearVisualLoadTypes),
    ("gear visual bindings validate part types, branded requests and sockets", GearVisualBindings),
    ("map roster keeps local aliases, precedence and weights", MapFishRosterAliases),
    ("map fish providers require explicit exports and direct dependencies", MapFishProviders),
    ("independent fish packs resolve scoped family and model requests", StandaloneFish),
    ("fish model conflicts fail before loading", FishModelConflicts),
    ("preflight checks ownership of routed fish prefabs", FishPrefabOwnership),
    ("native DLLs and modified catalog baselines are blocked", ProtectedBaselines),
    ("shared targets require independent deltas and preparation", SharedBundles),
    ("superseded and stale item bindings cannot win", StaleBindings),
    ("required client files gate dependencies", RequiredClientFiles),
    ("dependency order", DependencyOrder),
    ("loadAfter orders available mods without requiring them", OptionalLoadOrder),
    ("missing dependency is isolated", MissingDependencyIsIsolated),
    ("cycle is rejected", CycleIsRejected),
    ("data-only mod loads", DataOnlyModLoads),
    ("typed content pack loads", TypedContentPackLoads),
    ("chat command registration executes", ChatCommandsExecute),
    ("declarative providers isolate scopes and roll back failed packs", ContentProviders),
    ("content provider references require a declarative pack and a direct dependency", ProviderManifestRules),
    ("failed content registration rolls back", FailedContentRegistrationRollsBack),
    ("content index excludes failed owners and dependents after activation", IndexFollowsActivation),
    ("asset override conflicts are rejected", AssetOverrideConflictsAreRejected),
    ("map identity conflicts are rejected", MapIdentityConflictsAreRejected),
    ("independent maps resolve one streamed scene", MapSceneSelection),
    ("map travel requires a matching server destination", MapTravelConfirmation),
    ("map travel confirms only registered spots when bindings exist", MapTravelRequiresBoundSpot),
    ("map spots bind explicit POIs and confirmed numbers", MapSpotBindings),
    ("scene objects require an asset that loads as a prefab", ScenePrefabLoadType),
    ("only spawn points may omit their scene marker", WaterMarkerRules),
    ("map objects resolve unique anchors and scoped prefabs", SceneObjectBindings),
    ("scene media binds typed assets to independent map components", SceneMediaBindings),
    ("scene media restores only owned values across visits and unload", SceneMediaLifecycle),
    ("scene media preflights same-name packages, migration and rollback", SceneMediaMigration),
    ("map environment validates scoped water and render overrides", MapEnvironmentSettings),
    ("water stops gate travel by distance, focus and active visit", Lifebuoys),
    ("map places select exact spots and page server shops", MapPlacesAndShops),
    ("map thumbnails reject audio but retain sprites, textures and paper maps", MapThumbnailReferences),
    ("map views reject incompatible local and shared asset types", MapViewTextureReferences),
    ("map previews and minimaps use scoped texture assets", IndependentMapViews),
    ("pending travel checks both the map and the requested spot", MapArrivalMatchesRequest),
    ("map arrivals load once and cancel stale placement", MapArrivalSteps),
    ("stripped interop reads streamed scene indexes", StreamedMapIndex),
    ("shared map fields agree across top-level and legacy declarations", SharedMapIdentityFields),
    ("map aliases are shared across lookup and preflight", MapAliasClaims),
    ("templates precede derived items without changing allocations", TemplateOrder),
    ("template cycles isolate only involved mods and dependents", TemplateCycles),
    ("items inherit concrete template properties without sharing mutable parts", ItemTemplateInheritance),
    ("item numeric IDs are allocated and persisted by OFCM", ItemNumericIdsAreAllocatedAndPersisted),
    ("independent Mods can share local names", IndependentContentNames),
    ("framework assigns stable content IDs and dense runtime IDs across authors", FrameworkContentIds),
    ("generated IDs cannot hide invalid or duplicate declarations", InvalidGeneratedIds),
    ("preflight blocks all conflicting owners before activation", ConflictingOwners),
    ("allocation reserves catalog and inactive IDs", ReserveItemIds),
    ("game api defaults unavailable", GameApiDefaultsUnavailable),
    ("host exposes injected game api", HostExposesInjectedGameApi),
    ("reflection scene reader reads scene", ReflectionSceneReaderReadsScene),
    ("reflection player state reader reads state", ReflectionPlayerStateReaderReadsState),
    ("reflection player profile reader reads profile", ReflectionPlayerProfileReaderReadsProfile),
    ("reflection player profile reader handles projected GUIDs", ReflectionPlayerProfileReaderHandlesProjectedGuids),
    ("reflection rig state reader reads state", ReflectionRigStateReaderReadsState),
    ("fishing detector emits ordered signals", FishingDetectorEmitsOrderedSignals),
    ("Host isolates cached state and delayed replies between players", HostIsolatesPlayerState),
    ("host tracks session lifecycle", HostTracksSessionLifecycle),
    ("safety gate denies disabled startup", SafetyGateDeniesDisabledStartup),
    ("safety gate requires private server acknowledgement", SafetyGateRequiresAcknowledgement),
    ("safety gate rejects escaped mods directory", SafetyGateRejectsEscapedModsDirectory),
    ("safety gate allows in-root mods directory", SafetyGateAllowsInRootModsDirectory),
    ("mod control file toggles mods", ModControlFileTogglesMods),
    ("mod control file reads legacy disabled file", ModControlFileReadsLegacyDisabledFile),
    ("mod control file migrates legacy file on write", ModControlFileMigratesLegacyFileOnWrite),
    ("host honors disabled control file", HostHonorsDisabledControlFile),
    ("negotiation client posts manifest", NegotiationClientPostsManifest),
    ("host builtins do not change content hash", HostBuiltinsDoNotChangeContentHash),
    ("content type suggestion catches typo", ContentTypeSuggestionCatchesTypo),
    ("manifest parses third-party library paths", ManifestParsesLibraryPaths),
    ("manifest rejects escaped library path", ManifestRejectsEscapedLibraryPath),
    ("manifest parses server and shared parts", ManifestParsesServerAndSharedParts),
    ("manifest parses content-only server runtime", ManifestParsesContentOnlyServerRuntime),
    ("manifest parses native runtime and hook metadata", ManifestParsesNativeRuntimeAndHooks),
    ("manifest parses native client patch", ManifestParsesNativeClientPatch),
    ("managed scenes are planned without mod-owned build indexes", ManagedScenesArePlannedWithoutModBuildIndexes),
    ("native client patch applies and restores", NativeClientPatchAppliesAndRestores),
    ("native qdp patch applies and restores", NativeQdpLiteralPatchAppliesAndRestores),
    ("native client patch rejects conflicting targets", NativeClientPatchRejectsConflictingTargets),
    ("manifest rejects native hook without target", ManifestRejectsNativeHookWithoutTarget),
    ("manifest requires hook capability", ManifestRequiresHookCapability),
    ("manifest rejects managed hooks", ManifestRejectsManagedHooks),
    ("native hook pattern parses and matches", NativeHookPatternParsesAndMatches),
    ("native hook resolver resolves declared export", NativeHookResolverResolvesExport),
    ("native hook resolver rejects ambiguous pattern", NativeHookResolverRejectsAmbiguousPattern),
    ("manifest rejects invalid scope", ManifestRejectsInvalidScope),
    ("manifest rejects escaped server entry", ManifestRejectsEscapedServerEntry),
    ("contract hash matches server vector", ContractHashMatchesServerVector),
    ("map runtime emits scene ready with points", MapRuntimeEmitsSceneReadyWithPoints),
    ("scene callbacks ignore catalog aliases and unrelated build scenes", SceneReadyIdentity),
    ("ofcm rpc client posts authenticated request", OfcmRpcClientPostsAuthenticatedRequest),
    ("ofcm rpc client exposes rate limit metadata", OfcmRpcClientExposesRateLimitMetadata),
    ("ofcm rpc client isolates stream events and resumes only the same identity", OfcmRpcClientResetsEventStreamOnIdentityChange),
    ("ofcm rpc client dispatches filtered sse events", OfcmRpcClientDispatchesFilteredSseEvents),
    ("map menu actions retire on navigation and close", MapPageCallbacks),
    ("overlay clicks belong to the current page or confirmation", OverlayActionOwnership),
    ("shop clicks wait for the same purchase row only", PendingShopPurchases),
    ("multiple native piers share one validated ticket inventory", NativePiers),
    ("free water omits the ticket policy and has no ticket station", WaterTicketPolicyPresence),
    ("shop purchases keep complete row IDs and ignore display labels", ShopPurchaseRowIds),
    ("map prompts fall back to the matching local place title", MapPromptTitles),
    ("only location-bound prompts follow the active bundle map", MapBoundPrompts),
    ("ignore late shop pages after leaving a bundle map", MapShopReplyAfterTravel),
    ("ofcm ui presentation parses server payloads", OfcmUiPresentationParsesServerPayloads),
    ("large plain UnityFS blocks use unsigned lengths", LargeUnityBlock),
    ("malformed UnityFS directories fail before activation", InvalidUnityDirectory),
    ("bundle identities reject conflicting owners and their dependents", BundleIdentityConflicts),
    ("identical bundle declarations can share bytes", BundleIdentityReuse),
    ("item and map references fail before activation", MissingContentReferences),
    ("resource references respect provider load order", ResourceProviderOrder),
    ("asset dependencies enter content manifest", AssetDependenciesEnterContentManifest),
    ("missing asset dependency is rejected", MissingAssetDependencyIsRejected),
    ("asset dependency cycle is rejected", AssetDependencyCycleIsRejected),
    ("asset bundle file must exist", AssetBundleFileMustExist),
    ("partial asset override is rejected", PartialAssetOverrideIsRejected),
    ("asset bundle metadata parses", AssetBundleMetadataParses),
    ("asset bundle integrity verifies matching hash", AssetBundleIntegrityVerifiesMatchingHash),
    ("asset bundle integrity rejects changed bytes", AssetBundleIntegrityRejectsChangedBytes),
    ("bundle content requires integrity metadata", BundleContentRequiresIntegrityMetadata),
    ("host exposes injected asset service", HostExposesInjectedAssetService),
    ("manifest parses declared capabilities", ManifestParsesDeclaredCapabilities),
    ("native panel descriptor parses", NativePanelDescriptorParses),
    ("native panel shutdown settles requests even during enqueue", NativePanelShutdownResolvesPendingRequests),
    ("native panel opens matching object", NativePanelOpensMatchingObject),
    ("native cafe uses static action", NativeCafeUsesStaticAction),
    ("Mod state refresh and CAS update", ModStateRefreshAndCasUpdate),
    ("client game symbols profile mapping", ClientGameSymbolsProfileMapping),
    ("client token capture method matching", ClientTokenCaptureMethodMatching),
    ("client symbol profile does not cache negative before assembly load", ClientSymbolProfileNegativeNotCached)
};

var failures = 0;
foreach (var test in tests)
{
    try
    {
        test.Run();
        Console.WriteLine($"PASS {test.Name}");
    }
    catch (Exception exception)
    {
        failures++;
        Console.Error.WriteLine($"FAIL {test.Name}: {exception.Message}");
        Console.Error.WriteLine(exception);
    }
}

Console.WriteLine($"{tests.Length - failures}/{tests.Length} tests passed.");
return failures == 0 ? 0 : 1;

static void AssetLoaderTargets()
{
    AssertEqual(default(AssetLoaderPlan), AssetLoaderPlan.Create(false, false, false));
    AssertEqual(default(AssetLoaderPlan), AssetLoaderPlan.Create(false, false, false, true));
    AssertEqual(new AssetLoaderPlan(true, false, false, false), AssetLoaderPlan.Create(true, false, false));
    AssertEqual(new AssetLoaderPlan(true, true, false, false), AssetLoaderPlan.Create(false, true, false));
    AssertEqual(new AssetLoaderPlan(true, true, false, false), AssetLoaderPlan.Create(true, true, true));
    AssertEqual(new AssetLoaderPlan(true, false, true, false), AssetLoaderPlan.Create(true, false, false, true));
    AssertEqual(new AssetLoaderPlan(true, true, true, true), AssetLoaderPlan.Create(true, true, true, true));
}

static void NativeShelfBindings()
{
    const string owner = "example.bay", key = owner+".cafe", item = owner+".bread";
    void Bind(string shelf)
    {
        var shop = new ContentDefinition(owner,key,"shop","Cafe",
            new Dictionary<string,string>{{"waterMapId",owner+".map"},{"nativeStoreId",key}},
            JsonSerializer.Serialize(new {items=new[]{new {id=item,itemId=item,currency="silver",silver=5}}}));
        var data = JsonSerializer.Serialize(new {
            travel=new {mode="independent",defaultSpot=0},
            waterRuntime=new {services=new {version=1,paperItemId="",marketPercent=100}},
            pointsOfInterest=new[]{new {id="Cafe",kind="shop",displayName="Cafe",interaction="food",
                position=new[]{0,1,2},rotation=new[]{0,0,0,1},properties=new {shopId=key,nativeShelf=shelf}}}
        });
        var map = new MapContentDefinition(owner+".map","level_bay","Bay","level_bay",serverLocationKey:"level_bay",dataJson:data);
        WaterServiceBindings.Validate(owner,new[]{map},new[]{shop},new[]{new ItemContentDefinition(item,item,item,26)});
    }
    Bind("food_store_02");
    Bind("");
    foreach(var bad in new[]{"tool_store_01","food_store_01","admin_01"})
    {
        try { Bind(bad); }
        catch(InvalidDataException) { continue; }
        throw new Exception("Unexpected shelf accepted: "+bad);
    }
}

static void RuntimeContract()
{
    WithTempRoot(root =>
    {
        ModManifest Mod(string api = "0.9.0", bool enabled = true, string feature = "content.registry@1")
        {
            WriteManifest(root, JsonSerializer.Serialize(new
            {
                id = "demo.port", version = "1.0.0", apiVersion = api,
                requiresRuntime = new { client = new[] { feature } },
                server = new { enabled, runtime = "none", contentFiles = new[] { "data.json" } }
            }));
            return ManifestLoader.LoadFromDirectory(root);
        }
        File.WriteAllText(Path.Combine(root, "data.json"), """{"content":[]}""");
        ContentDefinition[] entries =
        {
            new("demo.port", "demo.port.main", "map", "Port",
                dataJson: """{"travel":{"mode":"independent"},"waterRuntime":{"services":{},"transport":{}}}"""),
            new("maker.other", "maker.other.rod", "item", "Rod",
                new Dictionary<string, string> { ["exportItem"] = "true" })
        };
        var features = RuntimeFeatures.Resolve(Mod(), entries);
        AssertEqual("content.registry@1,map.primary@1,vehicle.seat@1,water.services@1", string.Join(",", features.Client));
        AssertEqual("map.primary@1,vehicle.seat@1,water.habitat@1,water.services@1", string.Join(",", features.Server));
        foreach (var (mod, reason) in new[]
        {
            (Mod("0.8.0"), "apiVersion"), (Mod(enabled: false), "server"),
            (Mod(feature: "made.up@1"), "made.up@1")
        })
        {
            try { RuntimeFeatures.Resolve(mod, entries); }
            catch (InvalidDataException e) when (e.Message.Contains(mod.Id) && e.Message.Contains(reason)) { continue; }
            throw new Exception($"Expected rejection: {reason}");
        }
    });
}

static void IndependentTravel()
{
    MapContentDefinition Map(string travel, string scene = "level_coast") =>
        new("maps.coast", "level_coast", "Coast", scene, serverLocationKey: "port",
            dataJson: """{"waterRuntime":{},"travel":""" + travel + "}");
    var coast = Map("""{"mode":"independent","defaultSpot":0}""");
    AssertTrue(MapRoutes.IsIndependent(coast) && MapRoutes.UsesServerTravel(coast));
    AssertEqual("level_coast", MapRoutes.TravelKey(coast));
    AssertEqual("port", MapRoutes.LocationKey(coast));
    foreach (var bad in new[]
    {
        Map("""{"mode":"independent","templateLevelKey":"lake"}"""),
        Map("""{"mode":"independent","defaultSpot":"0"}"""),
        Map("""{"mode":"independent"}""", "level_other")
    })
    {
        try { MapRoutes.UsesServerTravel(bad); }
        catch (InvalidDataException e) when (e.Message.Contains("maps.coast")) { continue; }
        throw new Exception("Expected invalid independent destination");
    }
}

static void WaterPartitions()
{
    WaterChart Chart(double east = 10, double width = 20, string eastId = "east", double radius = 2, int? dataBytes = null)
    {
        object Zone(string id, double x, double sx) => new { id, x, z = 0, sx, sz = 20, depthM = 3,
            weights = new { perch = 1 } };
        var json = JsonSerializer.Serialize(new
        {
            travel = new { mode = "independent" }, spawn = new { position = new[] { 0, 1, 2 } },
            waterRects = new[] { new { x = 0, z = 0, sx = 40, sz = 20 } },
            waterRuntime = new { version = 1, zones = new[] { Zone("west", -10, 20), Zone(eastId, east, width) },
                islands = new[] { new { x = 18, z = 0, radius } } }
        });
        if (dataBytes is int bytes)
        {
            // Include a multibyte character so counting UTF-16 characters would accept too much.
            var prefix = json[..^1] + ",\"label\":\"湖";
            const string suffix = "\"}";
            json = prefix + new string('x', bytes - System.Text.Encoding.UTF8.GetByteCount(prefix + suffix)) + suffix;
        }
        return WaterRoutes.Describe(new("coast.map", "level_coast", "Coast", "level_coast", "coast.bundle",
            "Assets/level_coast.unity", serverLocationKey: "coast",
            properties: new Dictionary<string, string> { ["chartAssetId"] = "coast.chart" }, dataJson: json));
    }

    AssertTrue(Chart().Contains(20, -10));
    AssertTrue(Chart(dataBytes: 1024 * 1024).Contains(20, -10));
    foreach (var (input, reason) in new (Func<WaterChart>, string)[]
    {
        (() => Chart(dataBytes: 1024 * 1024 + 1), "1 MiB"),
        (() => Chart(9), "overlap"), (() => Chart(width: 18), "cover"),
        (() => Chart(eastId: "west"), "duplicate"), (() => Chart(radius: 2.1), "outside")
    })
    {
        try { input(); }
        catch (InvalidDataException ex) when (ex.Message.Contains("coast.map") && ex.Message.Contains(reason)) { continue; }
        throw new Exception("Expected water layout rejection: " + reason);
    }
}

static void NativePiers()
{
    const string owner = "example.docks", key = owner + ".pier", level = "level_docks";
    const string office = owner + ".office", paper = owner + ".paper", tackle = owner + ".tackle", bait = owner + ".bait";
    string[] ids = { owner + ".boat", owner + ".bike" };
    void Bind(bool dedicated = true, bool admin = true, int count = 2, int category = 39,
        string config = level, string attrs = level, object? minutes = null, bool missing = false,
        string[]? fleet = null, bool transport = true, bool empty = false, bool extra = false,
        string lastKind = "boatstation", string lastShop = key, bool duplicateAtTackle = false)
    {
        ItemContentDefinition Item(string id, int type, string location, object fields) =>
            new(id, id, id, type, configFields: new Dictionary<string, string> { ["dhaenhabecc"] = location },
                serverAttributesJson: JsonSerializer.Serialize(fields));
        var fields = new Dictionary<string, object> { ["dhaenhabecc"] = attrs };
        if (!missing) fields["gloegohmand"] = minutes ?? 1440;
        var goods = ids.Select(x => Item(x, category, config, fields))
            .Append(Item(bait, 28, level, new { }))
            .Append(Item(paper, 40, level, new { dhaenhabecc = level }));
        var stores = new List<ContentDefinition>();
        var points = new List<object>();
        void Store(string id, IEnumerable<string> offers) => stores.Add(new ContentDefinition(owner, id, "shop", "Dock",
            new Dictionary<string, string> { ["waterMapId"] = owner + ".map", ["nativeStoreId"] = id },
            JsonSerializer.Serialize(new { items = offers.Select(x => new { id = x, itemId = x, currency = "silver", silver = 350 }) })));
        void Point(string id, string interaction, string shopId) => points.Add(new {
            id, kind = "shop", displayName = "Dock", interaction, position = new[] { points.Count, 1, 2 },
            rotation = new[] { 0, 0, 0, 1 }, properties = new { shopId } });
        if (admin)
        {
            Point("Office", "administration", office);
            Store(office, ids.Take(dedicated ? (extra ? 1 : 0) : count).Prepend(paper));
        }
        Point("Tackle", "fishing", tackle);
        Store(tackle, duplicateAtTackle ? [bait, ids[0]] : [bait]);
        if (dedicated)
        {
            Store(key, ids.Take(count));
            for (int j = 0; j < 6; j++) Point("Tickets" + j, j == 5 ? lastKind : "boatstation", j == 5 ? lastShop : key);
        }
        var policy = new Dictionary<string, string>();
        if (!empty) { policy["skiff"] = ids[0]; policy["atv"] = ids[1]; }
        var runtime = new Dictionary<string, object> {
            ["services"] = new { version = 1, paperItemId = admin ? paper : "", marketPercent = 100, ticketItemIds = policy }
        };
        if (transport) runtime["transport"] = new { version = 1, vehicles = (fleet ?? new[] { "skiff", "atv", "skiff" })
            .Select((kind, i) => new { kind, node = "v" + i, name = "Vehicle", x = 8 * i, z = 0, yaw = 0 }) };
        var data = JsonSerializer.Serialize(new {
            travel = new { mode = "independent", defaultSpot = 0 }, waterRuntime = runtime, pointsOfInterest = points
        });
        var map = new MapContentDefinition(owner + ".map", level, "Dock", level, serverLocationKey: level, dataJson: data);
        WaterServiceBindings.Validate(owner, new[] { map }, stores, goods);
    }
    Bind(minutes: 1);
    Bind(dedicated: false, minutes: 10080);
    foreach (var invalid in new Action[] {
        () => Bind(lastKind: "food"), () => Bind(lastShop: owner + ".other"), () => Bind(admin: false),
        () => Bind(empty: true), () => Bind(transport: false), () => Bind(fleet: new[] { "skiff" }),
        () => Bind(fleet: new[] { "skiff", "atv", "other" }), () => Bind(extra: true), () => Bind(count: 1),
        () => Bind(dedicated: false, count: 1), () => Bind(dedicated: false, category: 26),
        () => Bind(dedicated: false, duplicateAtTackle: true), () => Bind(duplicateAtTackle: true),
        () => Bind(config: "level_other"), () => Bind(attrs: "level_other"), () => Bind(missing: true),
        () => Bind(minutes: 0), () => Bind(minutes: 10081), () => Bind(minutes: 1.5), () => Bind(minutes: "60") })
    {
        try { invalid(); }
        catch (InvalidDataException) { continue; }
        throw new Exception("Invalid water ticket contract accepted: " + invalid.Method.Name);
    }
}

static void WaterTicketPolicyPresence()
{
    const string owner = "example.free";
    void Bind(object? services, bool pier = false)
    {
        var runtime = new Dictionary<string, object> {
            ["transport"] = new { version = 1, vehicles = new[] { new { kind = "skiff", name = "Boat", node = "boat" } } }
        };
        if (services != null) runtime["services"] = services;
        var station = new { id = "Pier", kind = "shop", interaction = "boatstation", displayName = "Pier",
            position = new[] { 0, 1, 2 }, rotation = new[] { 0, 0, 0, 1 }, properties = new { shopId = owner + ".pier" } };
        string data = JsonSerializer.Serialize(new {
            travel = new { mode = "independent" }, waterRuntime = runtime, pointsOfInterest = pier ? new[] { station } : []
        });
        var map = new MapContentDefinition(owner + ".map", "level_free", "Free", "level_free",
            serverLocationKey: "level_free", dataJson: data);
        WaterServiceBindings.Validate(owner, [map], [], []);
    }
    Bind(null);
    Bind(new { version = 1, marketPercent = 100, paperItemId = "" });
    foreach (var invalid in new Action[] {
        () => Bind(new { version = 1, marketPercent = 100, paperItemId = "", ticketItemIds = (object?)null }),
        () => Bind(null, pier: true) })
    {
        try { invalid(); }
        catch (InvalidDataException) { continue; }
        throw new Exception("Invalid free water ticket policy accepted");
    }
}

static void PlacedShelf()
{
    ContentDefinition Rod(string pack, string exported = "true") =>
        new(pack, pack + ".rod", "item", pack, new Dictionary<string, string>
        {
            ["exportItem"] = exported, ["systemId"] = ContentSystemId.Resolve(pack, "@rod")
        });
    var a = Rod("maker.a");
    var b = Rod("maker.b");
    var hidden = Rod("maker.private", "false");
    var items = new[] { a, b, hidden };
    var transport = new FakeStateTransport();
    object Offer(ContentDefinition item, string? owner = null, string? key = null) =>
        new { id = item.Id, owner = owner ?? item.OwnerModId, systemId = key ?? item.Properties["systemId"], silver = 3850 };
    List<CommunityShelf.Page> Read(string store, string replyStore, params object[] grants)
    {
        transport.ShelfResult = new ModRpcResult(true,
            JsonSerializer.Serialize(new { storeId = replyStore, placements = grants, prices = new { } }));
        return CommunityShelf.FetchAsync(items, store, transport, CancellationToken.None).GetAwaiter().GetResult();
    }
    var page = Read("harbour", "harbour", Offer(a), Offer(a), Offer(b, a.OwnerModId),
        Offer(b, key: a.Properties["systemId"]), Offer(hidden)).Single();
    var listing = page.Items.Single();
    AssertEqual(a.OwnerModId, page.Owner);
    AssertEqual(a.Properties["systemId"], listing.Id);
    AssertEqual(3850L, listing.Silver);
    using var req = JsonDocument.Parse(transport.LastShelfPayload);
    AssertTrue(req.RootElement.GetProperty("includePlacements").GetBoolean());
    AssertEqual(0, req.RootElement.GetProperty("itemIds").GetArrayLength());
    AssertEqual(0, Read("village", "village").Count);
    try { Read("village", "harbour", Offer(a)); }
    catch (InvalidDataException) { return; }
    throw new Exception("Reply from another counter should not be shown");
}

static void RebindAfterLogin()
{
    var state = new LoginBindings();
    var first = new OfcmTokenCandidate("test", "session");
    var catalog = new Dictionary<string, int> { ["test.item"] = 12 };
    state.Update(catalog);
    var a = state.Begin(first);
    var version = state.Version;
    AssertTrue(state.Matches(first));
    AssertTrue(state.Complete(a, version));
    AssertTrue(state.Pending is null);

    // A new login can reuse the same value. Its old completion must not clear the retry.
    var next = new OfcmTokenCandidate("test", "session");
    AssertTrue(!state.Matches(next));
    var b = state.Begin(next);
    AssertTrue(!state.Complete(a, version));
    AssertEqual(12, state.Pending!["test.item"]);
    catalog["test.item"] = 27;
    state.Update(catalog);
    catalog.Clear();
    AssertTrue(!state.Complete(b, version));
    AssertEqual(27, state.Pending!["test.item"]);
    AssertTrue(state.Complete(b, state.Version));
    AssertTrue(state.Pending is null);
}

static void ManifestParses()
{
    WithTempRoot(root =>
    {
        WriteManifest(root, """
        {
          "id": "example.manifest",
          "name": "Manifest Test",
          "version": "1.2.3",
          "apiVersion": "0.1.0",
          "gameVersion": "4.0.25034",
          "dependencies": ["example.core"],
          "loadAfter": ["example.ui"],
          "contentFiles": ["content/items.json"],
          "libraryPaths": ["lib", "plugins/managed"],
          "nativeLibraryPaths": ["native"],
          "capabilities": ["state.read", "state.write", "ui.native-panels"],
          "settings": { "enabled": true, "limit": 3 }
        }
        """);

        var manifest = ManifestLoader.LoadFromDirectory(root);
        AssertEqual("example.manifest", manifest.Id);
        AssertEqual("1.2.3", manifest.Version);
        AssertEqual(1, manifest.Dependencies.Count);
        AssertEqual("true", manifest.Settings["enabled"]);
        AssertEqual("3", manifest.Settings["limit"]);
        AssertSequence(new[] { "lib", "plugins/managed" }, manifest.LibraryPaths);
        AssertSequence(new[] { "native" }, manifest.NativeLibraryPaths);
        AssertSequence(new[] { "state.read", "state.write", "ui.native-panels" }, manifest.Capabilities);
    });
}

static void RequiredClientFiles()
{
    WithTempRoot(root =>
    {
        ModManifest Read(string files)
        {
            WriteManifest(root, $$$"""
            {"id":"example.base","version":"1.0.0","client":{"requiredFiles":{{{files}}}}}
            """);
            return ManifestLoader.LoadFromDirectory(root);
        }
        foreach (var invalid in new[] { "null", "[1]", "[\"\"]", "[\"../x\"]", "[\"C:/x\"]",
                     "[\"/x\"]", "[\"a/./b\"]", "[\"a/b\",\"A\\\\B\"]" })
        {
            try { Read(invalid); }
            catch (ManifestException e) when (e.Message.Contains("client.requiredFiles")) { continue; }
            throw new Exception($"Accepted invalid requiredFiles: {invalid}");
        }

        var mod = Read("[\"tools\\\\data.txt\"]");
        var resolver = new DependencyResolver();
        var mods = new[] { mod, Manifest("example.child", dependencies: new[] { mod.Id }), Manifest("example.other") };
        DependencyResolution Resolve() => resolver.Resolve(mods, "4.0.25034", OfcmApi.ParsedVersion);
        var missing = Resolve();
        AssertSequence(new[] { "example.other" }, missing.Ordered.Select(m => m.Id));
        AssertEqual(2, missing.Issues.Count);
        AssertEqual(true, missing.Issues.Any(issue => issue.Message.Contains("tools/data.txt")));
        AssertEqual(0, resolver.Resolve(new[] { mod.WithEnabled(false) }, "*", OfcmApi.ParsedVersion).Issues.Count);
        var tools = Directory.CreateDirectory(Path.Combine(root, "tools"));
        File.WriteAllText(Path.Combine(tools.FullName, "data.txt"), "fixture");
        AssertEqual(3, Resolve().Ordered.Count);
    });
}

static void DependencyOrder()
{
    var manifests = new[]
    {
        Manifest("example.c", dependencies: Array.Empty<string>(), loadAfter: new[] { "example.b" }),
        Manifest("example.b", dependencies: new[] { "example.a" }),
        Manifest("example.a")
    };

    var result = new DependencyResolver().Resolve(manifests, "4.0.25034", OfcmApi.ParsedVersion);
    AssertEqual(0, result.Issues.Count);
    AssertSequence(new[] { "example.a", "example.b", "example.c" }, result.Ordered.Select(m => m.Id));
}

static void OptionalLoadOrder()
{
    var map = Manifest("example.map", loadAfter: new[] { "example.weather" });
    var weather = Manifest("example.weather");
    var addon = Manifest("example.addon", dependencies: new[] { map.Id });
    DependencyResolution Resolve(params ModManifest[] manifests) =>
        new DependencyResolver().Resolve(manifests, GameBaseline.Version, OfcmApi.ParsedVersion);

    foreach (var result in new[] { Resolve(addon, map), Resolve(addon, map, weather.WithEnabled(false)) })
    {
        AssertEqual(0, result.Issues.Count);
        AssertSequence(new[] { map.Id, addon.Id }, result.Ordered.Select(m => m.Id));
    }
    var broken = Resolve(addon, map, Manifest(weather.Id, new[] { "example.missing" }));
    AssertEqual(weather.Id, broken.Issues.Single().ModId);
    AssertSequence(new[] { map.Id, addon.Id }, broken.Ordered.Select(m => m.Id));

    AssertSequence(new[] { weather.Id, map.Id, addon.Id }, Resolve(addon, map, weather).Ordered.Select(m => m.Id));
    var cycle = Resolve(map, Manifest(weather.Id, loadAfter: new[] { map.Id }));
    AssertEqual(0, cycle.Ordered.Count);
    AssertEqual(2, cycle.Issues.Count(i => i.Message.Contains("cycle", StringComparison.OrdinalIgnoreCase)));
}

static void MissingDependencyIsIsolated()
{
    var manifests = new[]
    {
        Manifest("example.good"),
        Manifest("example.broken", dependencies: new[] { "example.missing" }),
        Manifest("example.dependent", dependencies: new[] { "example.broken" })
    };

    var result = new DependencyResolver().Resolve(manifests, "4.0.25034", OfcmApi.ParsedVersion);
    AssertSequence(new[] { "example.good" }, result.Ordered.Select(m => m.Id));
    AssertTrue(result.Issues.Any(issue => issue.ModId == "example.broken"));
    AssertTrue(result.Issues.Any(issue => issue.ModId == "example.dependent"));
}

static void CycleIsRejected()
{
    var manifests = new[]
    {
        Manifest("example.cycle.a", dependencies: new[] { "example.cycle.b" }),
        Manifest("example.cycle.b", dependencies: new[] { "example.cycle.a" }),
        Manifest("example.good")
    };

    var result = new DependencyResolver().Resolve(manifests, "4.0.25034", OfcmApi.ParsedVersion);
    AssertSequence(new[] { "example.good" }, result.Ordered.Select(m => m.Id));
    AssertTrue(result.Issues.Count(issue => issue.Message.Contains("cycle", StringComparison.OrdinalIgnoreCase)) >= 2);
}

static void DataOnlyModLoads()
{
    WithTempRoot(root =>
    {
        var mods = Path.Combine(root, "Mods");
        var mod = Path.Combine(mods, "example.data");
        Directory.CreateDirectory(Path.Combine(mod, "content"));
        File.WriteAllText(Path.Combine(mod, "content", "items.json"), """
        {
          "content": [
            {
              "id": "example.data.sample_item",
              "kind": "item",
              "displayName": "Sample Item",
              "properties": { "weightKg": "0.2" },
              "data": { "difficulty": 2, "enabled": true }
            }
          ]
        }
        """);
        File.WriteAllText(Path.Combine(mod, "mod.json"), """
        {
          "id": "example.data",
          "version": "1.0.0",
          "apiVersion": "0.1.0",
          "gameVersion": "4.0.25034",
          "contentFiles": ["content/items.json"]
        }
        """);

        using var host = new OfcmHost(new OfcmHostOptions(mods));
        var result = host.Load();
        AssertEqual(0, result.Issues.Count);
        AssertSequence(new[] { "example.data" }, result.LoadOrder);
        AssertEqual(1, host.Content.All.Count);
        AssertTrue(host.Content.TryGet("example.data.sample_item", out var definition));
        AssertEqual("Sample Item", definition!.DisplayName);
        AssertTrue(definition.DataJson.Contains("difficulty", StringComparison.Ordinal));
    });
}

static void AssetOverrideConflictsAreRejected()
{
    var registry = new ContentRegistry();
    var properties = new Dictionary<string, string>
    {
        [AssetBundleMetadata.Sha256Property] = new string('a', 64),
        [AssetBundleMetadata.UnityVersionProperty] = "2022.3.62f3"
    };
    registry.RegisterAsset("community.one", new AssetContentDefinition(
        "community.one.asset.model",
        AssetContentKind.FishModel,
        "one.bundle",
        "one.prefab",
        properties,
        sourceBundle: "fishes",
        sourceAssetId: "shared_fish"));

    var threw = false;
    try
    {
        registry.RegisterAsset("community.two", new AssetContentDefinition(
            "community.two.asset.model",
            AssetContentKind.FishModel,
            "two.bundle",
            "two.prefab",
            properties,
            sourceBundle: "fishes",
            sourceAssetId: "shared_fish"));
    }
    catch (InvalidOperationException exception)
    {
        threw = exception.Message.Contains("asset override conflict", StringComparison.Ordinal);
    }

    AssertTrue(threw);
}

static void MapIdentityConflictsAreRejected()
{
    var registry = new ContentRegistry();
    registry.RegisterMap("community.one", new MapContentDefinition(
        "community.one.map.lake", "shared_lake", "Lake One", "shared_lake"));

    var threw = false;
    try
    {
        registry.RegisterMap("community.two", new MapContentDefinition(
            "community.two.map.lake", "shared_lake", "Lake Two", "shared_lake"));
    }
    catch (InvalidOperationException exception)
    {
        threw = exception.Message.Contains("map key conflict", StringComparison.Ordinal);
    }

    AssertTrue(threw);
}

static void WaterMarkerRules()
{
    AssertTrue(WaterMarker.Matches("spawn", null));
    foreach (var kind in new[] { "shop", "market", "workshop", "unknown" })
        AssertTrue(!WaterMarker.Matches(kind, null));
    foreach (var kind in new[] { "spawn", "shop" })
    {
        AssertTrue(WaterMarker.Matches(kind, .01f));
        AssertTrue(!WaterMarker.Matches(kind, .011f));
        AssertTrue(!WaterMarker.Matches(kind, float.NaN));
    }
}

static void MapSceneSelection()
{
    var north = new MapContentDefinition("a.north", "port", "North", "north", "world.bundle",
        @"Assets\North\Lake.unity", serverLocationKey: "north_server");
    var south = new MapContentDefinition("b.south", "pier", "South", "lake", "world.bundle",
        "Assets/South/Lake.unity");
    var maps = new[] { north, south };
    var paths = new[] { "Assets/South/Lake.unity", "Assets/North/Lake.unity" };
    AssertEqual(paths[1], MapRoutes.SelectScenePath(north, paths));
    AssertEqual(paths[0], MapRoutes.SelectScenePath(south, paths.Reverse()));
    AssertTrue(MapRoutes.Find(maps, " NORTH_SERVER ") == north);
    AssertTrue(MapRoutes.Find(maps, "assets/north/lake.unity") == north);
    AssertTrue(MapRoutes.ForScene(maps, new SceneSnapshot("Lake", paths[1], -1)) == north);
    var builtInScene = new SceneSnapshot("Lake", paths[1], 0);
    AssertTrue(MapRoutes.ForScene(maps, builtInScene) == null);
    var builtInMap = new MapContentDefinition("c.lake", "inland", "Inland", "Lake", sceneAssetPath: paths[1]);
    AssertEqual(builtInMap, MapRoutes.ForScene(new[] { builtInMap }, builtInScene));
    AssertTrue(MapRoutes.ForScene(maps, new SceneSnapshot("Lake", "Assets/Other/Lake.unity", -1)) == null);
    AssertTrue(MapRoutes.ForScene(maps, new SceneSnapshot("north", "", -1)) == north);
    AssertTrue(MapRoutes.ForScene(maps, new SceneSnapshot("north", "", 4)) == null);
    AssertTrue(MapRoutes.ForScene(maps, new SceneSnapshot("Lake", "", -1)) == null);
    AssertTrue(MapRoutes.ForScene(new[] { north }, new SceneSnapshot("Lake", "", -1)) == north);

    var implicitPath = new MapContentDefinition("a.lake", "lake", "Lake", "lake", "world.bundle");
    AssertEqual(paths[0], MapRoutes.SelectScenePath(implicitPath, new[] { "Assets/Other.unity", paths[0] }));
    Reject(implicitPath, paths);
    Reject(north, new[] { paths[0] });
    Reject(north, Array.Empty<string>());
    static void Reject(MapContentDefinition map, string[] paths)
    {
        try { MapRoutes.SelectScenePath(map, paths); }
        catch (InvalidDataException e) when (e.Message.Contains(map.Id) && e.Message.Contains("sceneAssetPath")) { return; }
        throw new Exception($"Unexpected scene match for {map.Id}");
    }
}

static void MapTravelConfirmation()
{
    static MapContentDefinition Map(string data, string? location = "lake.server", string scene = "lake_scene") =>
        new("author.lake", "lake", "Lake", scene, serverLocationKey: location, dataJson: data);

    const string travel = """{"travel":{"templateLevelKey":"level_001_lake","defaultSpot":0}}""";
    var map = Map(travel);
    AssertTrue(MapRoutes.UsesServerTravel(map));
    AssertTrue(MapRoutes.UsesServerTravel(Map("""{"travel":{"templateLevelKey":"lake_2"}}""", null)));
    AssertEqual("lake", MapRoutes.LocationKey(Map(travel, null)));
    AssertTrue(!MapRoutes.UsesServerTravel(Map("{}")));
    AssertTrue(!MapRoutes.UsesServerTravel(Map("legacy")));
    foreach (var bad in new[]
    {
        Map("""{"travel":null}"""), Map("""{"travel":{}}"""),
        Map(travel.Replace("level_001_lake", "LAKE.server")),
        Map(travel.Replace("level_001_lake", "../lake")),
        Map(travel.Replace("defaultSpot", "defaultSpots")),
        Map(travel.Replace(":0", ":-1")), Map(travel.Replace(":0", ":4294967296")),
        Map(travel.Replace(":0", ":1.2")), Map(travel.Replace(":0", ":null")),
        Map(travel, "/lake"), Map(travel, scene: "x/y")
    })
    {
        try { new ContentRegistry().RegisterMap("author", bad); }
        catch (InvalidDataException ex) when (ex.Message.Contains("data.travel")) { continue; }
        throw new Exception($"Invalid travel route accepted for {bad.Id}: {bad.DataJson}");
    }

    const string result = """{"level":"lake.server","scene":"lake_scene","spot":0}""";
    const string confirmation = """{"mapId":"author.lake","teleported":true,"result":""" + result + "}";
    AssertTrue(MapRoutes.MatchesTravelResult(map, result, false));
    AssertTrue(MapRoutes.MatchesTravelResult(map, confirmation, true));
    foreach (var invalid in new[]
    {
        confirmation.Replace("author.lake", "other.lake"), confirmation.Replace("true", "false"),
        confirmation.Replace("lake.server", "lake"), confirmation.Replace("lake_scene", "wrong_scene"),
        """{"mapId":"author.lake"}""", """{"mapId":"author.lake","teleported":true}""", result, "{"
    })
        AssertTrue(!MapRoutes.MatchesTravelResult(map, invalid, true));

    var registry = new ContentRegistry();
    registry.RegisterMap("author", map);
    registry.RegisterMap("author", new MapContentDefinition("author.old", "old", "Old", "old"));
    var logger = new CollectingOfcmLogger();
    using var transport = new FakeStateTransport();
    using var service = new MapRuntimeService(registry, new GameEventBus(logger), logger, transport);
    transport.TeleportResult = new ModRpcResult(true, """{"queued":true}""", httpStatusCode: 200);
    AssertTrue(service.TeleportAsync("old").GetAwaiter().GetResult().Ok);
    var rejected = service.TeleportAsync("lake").GetAwaiter().GetResult();
    AssertTrue(!rejected.Ok && rejected.HttpStatusCode == 200);
    transport.TeleportResult = new ModRpcResult(true, result);
    AssertTrue(service.TeleportAsync("lake.server").GetAwaiter().GetResult().Ok);
    transport.TeleportResult = new ModRpcResult(false, "{}", "level_invalid");
    AssertEqual("level_invalid", service.TeleportAsync("lake").GetAwaiter().GetResult().Error);
}

static MapContentDefinition ArrivalMap(string? data = null) =>
    new("author.lake", "lake", "Lake", "lake_scene", "scene.bundle", "Assets/lake_scene.unity",
        properties: new Dictionary<string, string> { ["sha256"] = new string('a', 64), ["unityVersion"] = "2021.3.0f1" },
        dataJson: data ?? """
        {"travel":{"templateLevelKey":"start","defaultSpot":0},
         "spotSpawns":[{"spot":0,"poiId":"pier"},{"spot":7,"poiId":"camp"}],
         "pointsOfInterest":[
           {"id":"camp","kind":"spawn","position":[5,1,9]},
           {"id":"pier","kind":"spawn","position":[1,2,3],"rotation":[0,1,0,1]}]}
        """);

static void MapEnvironmentSettings()
{
    var map = ArrivalMap("""
        {"travel":{"templateLevelKey":"level_001_lake"},
         "waterRects":{"LAKE":[{"x":0,"z":-1,"sx":8,"sz":0.5}]},
         "environment":{"fog":false,"fogDensity":0.03,"ambientIntensity":1.25,"reflectionIntensity":0}}
        """);
    var env = MapEnvironment.ForMap(map);
    AssertEqual("level_001_lake", env.WeatherTemplate);
    AssertEqual(1, env.WaterRects);
    AssertTrue(env.HasOverrides && env.Fog == false && env.AmbientIntensity == 1.25f && env.ReflectionIntensity == 0);
    AssertTrue(!MapEnvironment.ForMap(ArrivalMap()).HasOverrides);
    AssertEqual(1, MapEnvironment.ForMap(ArrivalMap("""
        {"waterBounds":[{"x":1,"z":2,"sx":3,"sz":4}]}
        """)).WaterRects);
    foreach (var invalid in new[] {
        """{"waterRects":{"other":[]}}""", """{"waterBounds":[{"z":1,"sx":1,"sz":1}]}""",
        """{"waterRects":[{"x":1,"z":1,"sx":0,"sz":1}]}""", """{"environment":{"fog":"true"}}""",
        """{"environment":{"fogDensity":1e90}}""", """{"environment":{"ambientIntensity":-1}}""",
        """{"environment":{"reflectionIntensity":2}}""", """{"environment":{"fake":2}}""" })
    {
        try { MapEnvironment.ForMap(ArrivalMap(invalid)); }
        catch (InvalidDataException e) when (e.Message.Contains("author.lake")) { continue; }
        throw new Exception("Accepted invalid environment " + invalid);
    }
    try { MapEnvironment.ForMap(new MapContentDefinition("author.b", "b", "B", "b", dataJson: """{"environment":{"fog":true}}""")); }
    catch (InvalidDataException) { return; }
    throw new Exception("Allowed render overrides for a built-in scene.");
}

static void Lifebuoys()
{
    bool Enabled(int count, bool marked, bool independent)
    {
        var points = Enumerable.Range(0, count).ToArray();
        var data = JsonSerializer.Serialize(new {
            travel = independent ? (object)new { mode="independent" } : new { templateLevelKey="sample_lake" },
            waterRuntime = new {},
            pointsOfInterest = points.Select(i => new { id="dock"+i, kind="spawn", position=new[]{i,1,0} }),
            spotSpawns = points.Select(i => new { spot=i, poiId="dock"+i })
        });
        var props = new Dictionary<string,string>();
        if (marked) props["waterStopMarkers"] = "lifebuoy";
        return WaterStopLayout.Enabled(new MapContentDefinition("sample.port","level_port","Port",
            "level_port","port.bundle",serverLocationKey:"level_port",properties:props,dataJson:data));
    }
    AssertTrue(Enabled(2,true,true) && Enabled(10,true,true));
    AssertTrue(!Enabled(1,true,true) && !Enabled(11,true,true));
    AssertTrue(!Enabled(3,false,true) && !Enabled(3,true,false));
    int trips=0;
    for(uint i=0; i<10; i++)
    {
        var spawn=new MapSpawn("test", 20,1.25f,50,i<6 ? (i%2==0 ? -90 : 90) : i*38);
        var p=WaterStopLayout.Position(spawn,i<6);
        // Arrival alone never triggers a prompt. One step towards the sign suffices.
        float dx=p.X-spawn.X, dz=p.Z-spawn.Z;
        float distance=MathF.Sqrt(dx*dx+dz*dz);
        AssertTrue(!WaterStopLayout.InReach(dx,p.Y-spawn.Y,dz));
        AssertTrue(WaterStopLayout.InReach(dx*.65f,p.Y-spawn.Y,dz*.65f));
        if (i<6) AssertTrue(Math.Abs(dz)<.001f && Math.Abs(dx)<3.1f);
        AssertTrue(WaterStopLayout.Facing(dx,-1.65f,dz,dx/distance,0,dz/distance));
        AssertTrue(!WaterStopLayout.Facing(dx,-1.65f,dz,-dx/distance,0,-dz/distance));
        AssertTrue(!WaterStopLayout.Facing(dx,-1.65f,dz,-dz/distance,0,dx/distance));
        AssertTrue(!WaterStopLayout.Facing(dx,-1.65f,dz,0,-1,0));
        for(uint j=0;j<10;j++)
        {
            if(WaterStopLayout.CanSelect(i,j,true,false,true,true))trips++;
            AssertTrue(!WaterStopLayout.CanSelect(i,j,false,false,true,true));
            AssertTrue(!WaterStopLayout.CanSelect(i,j,true,false,false,true));
            AssertTrue(!WaterStopLayout.CanSelect(i,j,true,true,true,true));
            AssertTrue(!WaterStopLayout.CanSelect(i,j,true,false,true,false));
        }
    }
    AssertEqual(90,trips);
    AssertTrue(WaterStopLayout.InReach(2.25f,0,0) && !WaterStopLayout.InReach(2.26f,0,0));
    AssertTrue(WaterStopLayout.Facing(0,-1.65f,1,0,-.6f,.8f));
    AssertTrue(!WaterStopLayout.Facing(0,-1.65f,0,0,0,1));
    AssertTrue(!WaterStopLayout.InReach(0,2,0) && !WaterStopLayout.InReach(3,0,3));
}

static void MapPlacesAndShops()
{
    var map = ArrivalMap();
    var registry = new ContentRegistry();
    registry.RegisterMap("author", map);
    var places = MapPlace.List(map);
    AssertEqual("pier", places[0].Id);
    AssertEqual((uint?)7, places[1].Spot);
    AssertTrue(places[1].ShopId is null);
    var menu = MapPlace.List(ArrivalMap("""
        {"pointsOfInterest":[{"id":"dock","kind":"shop","properties":{"shopId":"gear","displayName":"Dock"}},
        {"id":"guide","kind":"npc"},{"id":"rock","kind":"decoration"},{"id":"old","kind":"shop"}]}
        """));
    AssertEqual(3, menu.Count);
    AssertEqual("Dock", menu[0].Title);
    AssertEqual("gear", menu[0].ShopId);
    AssertEqual("guide", menu[1].Id);
    AssertTrue(menu[1].ShopId is null && menu[2].ShopId is null);
    var logger = new CollectingOfcmLogger();
    using var transport = new FakeStateTransport();
    using var service = new MapRuntimeService(registry, new GameEventBus(logger), logger, transport);
    transport.TeleportResult = new ModRpcResult(true, """{"level":"lake","scene":"lake_scene","spot":0}""");
    AssertTrue(!service.TeleportToSpotAsync("lake", 1).GetAwaiter().GetResult().Ok);
    AssertEqual("", transport.LastTeleportPayload);
    AssertTrue(service.TeleportToSpotAsync("lake", 0).GetAwaiter().GetResult().Ok);
    AssertTrue(transport.LastTeleportPayload.Contains("\"spot\":0"));
    AssertTrue(!service.TeleportToSpotAsync("lake", 7).GetAwaiter().GetResult().Ok);
    AssertTrue(transport.LastTeleportPayload.Contains("\"spot\":7"));
    var shop = OfcmUiPresentationParser.ParseShop("""
        {"shopId":"gear","mapId":"lake","poiId":"dock","page":1,"pages":2,
        "data":{"items":[{"itemId":"rod","price":5,"silver":10},{"systemId":"net","gold":2,"currency":"gold"}]}}
        """)!;
    AssertEqual("dock", shop.PoiId);
    AssertEqual(1, shop.Page);
    AssertTrue(shop.ChatText.Contains("2 / 2") && shop.ChatText.Contains("10 silver") && shop.ChatText.Contains("2 gold"));
    AssertEqual("net", shop.Items[1].Id);
    AssertEqual(1, OfcmUiPresentationParser.ParseShop("""
        {"shopId":"gear","mapId":"lake","poiId":"dock","page":2,"pages":2}
        """)!.Pages);
}

static void MapThumbnailReferences()
{
    static void Check(AssetContentKind kind, string path, bool external, bool reject = false)
    {
        var registry = new ContentRegistry();
        var id = external ? "lib.thumb" : "author.thumb";
        var map = new MapContentDefinition("author.lake", "lake", "Lake", "lake_scene", thumbnailAssetId: id);
        registry.RegisterMap("author", map);
        var asset = new AssetContentDefinition(id, kind, "art.bundle", path, ArrivalMap().Properties);
        var providers = new Dictionary<string, AssetContentDefinition>();
        if (external) providers[id] = asset;
        else registry.RegisterAsset("author", asset);
        try { registry.ValidateOwnerReferences("author", providers.ContainsKey, providers); }
        catch (InvalidDataException ex) when (reject && ex.Message.Contains(map.Id) &&
            ex.Message.Contains("thumbnailAssetId") && ex.Message.Contains(id) && ex.Message.Contains("AudioClip")) { return; }
        if (reject) throw new Exception($"Accepted audio thumbnail '{id}'.");
    }

    Check(AssetContentKind.UiSprite, "assets/sprite.png", false);
    Check(AssetContentKind.UiTexture, "assets/cover.png", true);
    Check(AssetContentKind.MapThumbnail, "assets/chart.PREFAB", true);
    Check(AssetContentKind.Generic, "assets/legacy.asset", false);
    Check(AssetContentKind.AudioClip, "assets/cover.wav", false, true);
    Check(AssetContentKind.AudioClip, "assets/chart.prefab", true, true);
}

static void MapViewTextureReferences()
{
    var map = ArrivalMap("""
        {"mapViews":{"previewAssetId":"author.cover","minimapAssetId":"lib.chart","maskAssetId":"lib.mask"}}
        """);
    void Check(AssetContentKind cover, AssetContentKind chart, string maskPath, string? error = null)
    {
        var registry = new ContentRegistry();
        registry.RegisterMap("author", map);
        registry.RegisterAsset("author", new AssetContentDefinition("author.cover", cover,
            "art.bundle", "assets/cover.png", map.Properties));
        var shared = new Dictionary<string, AssetContentDefinition>
        {
            ["lib.chart"] = new("lib.chart", chart, "views.bundle", "assets/chart", map.Properties),
            ["lib.mask"] = new("lib.mask", AssetContentKind.Generic, "views.bundle", maskPath, map.Properties)
        };
        try { registry.ValidateOwnerReferences("author", shared.ContainsKey, shared); }
        catch (InvalidDataException e) when (error != null && e.Message.Contains(map.Id) &&
            e.Message.Contains("mapViews." + error) && e.Message.Contains("Texture2D")) { return; }
        if (error != null) throw new Exception($"Expected incompatible map texture: {error}");
    }
    Check(AssetContentKind.MapThumbnail, AssetContentKind.UiTexture, "assets/mask.png");
    Check(AssetContentKind.Generic, AssetContentKind.ItemTexture, "assets/mask.png");
    Check(AssetContentKind.UiSprite, AssetContentKind.UiTexture, "assets/mask.png", "previewAssetId");
    Check(AssetContentKind.UiTexture, AssetContentKind.AudioClip, "assets/mask.png", "minimapAssetId");
    Check(AssetContentKind.UiTexture, AssetContentKind.UiTexture, "assets/mask.PREFAB", "maskAssetId");
}

static void IndependentMapViews()
{
    const string data = """{"mapViews":{"previewAssetId":"lib.view","minimapAssetId":"lib.mini","maskAssetId":"lib.mask"}}""";
    var map = ArrivalMap(data);
    var views = MapViews.ForMap(map);
    AssertSequence(new[] { "lib.view", "lib.mini", "lib.mask" }, views.TextureIds());
    AssertEqual(0, MapViews.ForMap(ArrivalMap()).TextureIds().Count());
    foreach (var invalid in new[] { """{"mapViews":{"maskAssetId":"mask"}}""",
        data.Replace("lib.mini", " "), data.Replace("previewAssetId", "typo"), """{"mapViews":null}""" })
    {
        try { MapViews.ForMap(ArrivalMap(invalid)); }
        catch (InvalidDataException e) when (e.Message.Contains(map.Id)) { continue; }
        throw new Exception("Invalid map view accepted");
    }
    var registry = new ContentRegistry();
    registry.RegisterMap("author", new MapContentDefinition(map.Id, map.MapKey, map.DisplayName, map.SceneName,
        map.AssetBundleFile, properties: new Dictionary<string,string> {
            ["sha256"] = new string('a',64), ["unityVersion"] = "2022.3.62f3" }, dataJson: data));
    registry.ValidateOwnerReferences("author", views.TextureIds().Contains);
    try { registry.ValidateOwnerReferences("author", id => id != "lib.mask"); }
    catch (InvalidDataException e) when (e.Message.Contains("lib.mask")) { return; }
    throw new Exception("Unresolved mask accepted");
}

static void SceneMediaBindings()
{
    const string audio = """{"id":"theme","assetId":"lib.music","target":"audioSource","anchorPath":"Dock/Speaker","loop":true,"playOnEnter":true}""";
    const string image = """{"id":"flag","assetId":"lib.badge","target":"image","anchorPath":"Dock/Canvas"}""";
    const string raw = """{"id":"poster","assetId":"lib.poster","target":"rawImage","anchorPath":"Dock/Sign"}""";
    static string Data(params string[] rows) => """{"sceneMedia":[""" + string.Join(",", rows) + "]}";
    var map = ArrivalMap(Data(audio, image, raw));
    var bindings = MapSceneMedia.ForMap(map);
    AssertEqual(3, bindings.Count);
    AssertTrue(bindings[0].Loop == true && bindings[0].PlayOnEnter);
    AssertTrue(bindings[1].Loop == null && !bindings[1].PlayOnEnter);
    AssertEqual(AssetContentKind.UiTexture, bindings[2].AssetKind);
    AssertEqual(0, MapSceneMedia.ForMap(ArrivalMap()).Count);

    static void Reject(Action action, string expected)
    {
        try { action(); }
        catch (InvalidDataException ex) when (ex.Message.Contains(expected)) { return; }
        throw new Exception("Expected sceneMedia error: " + expected);
    }
    foreach (var bad in new[] {
        Data(audio, audio.Replace("theme", "second")), Data(audio, image.Replace("flag", "THEME")),
        Data(audio.Replace("Dock/", "../")), Data(audio.Replace("true", "1")),
        Data(image.Replace("image", "audio")), Data(image.Replace("flag", " ")),
        Data(image.Replace("{", "{\"loop\":false,")), Data(raw.Replace("anchorPath", "anchor")),
        Data(raw.Replace("{", "{\"id\":\"duplicate\",")) })
        Reject(() => MapSceneMedia.ForMap(ArrivalMap(bad)), "sceneMedia");
    Reject(() => MapSceneMedia.ForMap(new MapContentDefinition("a.m", "m", "M", "m",
        dataJson: Data(audio))), "independent scene");

    var registry = new ContentRegistry();
    registry.RegisterMap("author", map);
    Reject(() => registry.ValidateOwnerReferences("author"), "lib.music");
    var external = bindings.ToDictionary(m => m.AssetId, m =>
        new AssetContentDefinition(m.AssetId, m.AssetKind, "shared.bundle", "assets/" + m.Id, map.Properties));
    registry.ValidateOwnerReferences("author", external.ContainsKey, external);
    external["lib.music"] = external["lib.poster"];
    Reject(() => registry.ValidateOwnerReferences("author", external.ContainsKey, external), "AudioClip");
    external["lib.music"] = new AssetContentDefinition("lib.music", AssetContentKind.AudioClip,
        "shared.bundle", "music", map.Properties, sourceBundle: "old", sourceAssetId: "music");
    Reject(() => registry.ValidateOwnerReferences("author", external.ContainsKey, external), "independent");
}

static void SceneMediaMigration()
{
    WithTempRoot(root =>
    {
        ContentPreflight Inspect(string? disabled = null) => ContentPreflight.Inspect(new DependencyResolver().Resolve(
            ModDiscovery.Discover(root).Manifests.Select(m => m.Id == disabled ? m.WithEnabled(false) : m),
            GameBaseline.Version, OfcmApi.ParsedVersion));
        var owners = new[] { "author.alpha", "author.beta" };
        foreach (var owner in owners)
        {
            ResourcePackage(root, owner, owner, owner, "CAB-" + owner);
            var path = Path.Combine(root, owner, "content.json");
            var doc = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
            var asset = doc["content"]![0]!;
            asset["id"] = owner + ".media.theme";
            asset["assetKind"] = "AudioClip";
            asset["assetPath"] = "assets/theme.ogg";
            File.WriteAllText(path, doc.ToJsonString());
        }
        ResourcePackage(root, "author.map", "world", "world", "CAB-world", null, owners);
        var file = Path.Combine(root, "author.map", "content.json");
        var original = File.ReadAllText(file);
        var oldMap = Inspect().Maps.Single().Map;
        AssertEqual(0, MapSceneMedia.ForMap(oldMap).Count);
        var content = System.Text.Json.Nodes.JsonNode.Parse(original)!;
        content["content"]![0]!["data"] = JsonSerializer.SerializeToNode(new
        {
            sceneMedia = owners.Select(owner => new { id = owner + ".media.theme", assetId = owner + ".media.theme",
                target = "audioSource", anchorPath = "Dock/" + owner })
        });
        File.WriteAllText(file, content.ToJsonString());
        var migrated = Inspect();
        AssertEqual(0, migrated.Issues.Count);
        var map = migrated.Maps.Single().Map;
        AssertEqual(oldMap.Id, map.Id);
        AssertSequence(owners.Select(o => o + ".media.theme").ToArray(), MapSceneMedia.ForMap(map).Select(m => m.AssetId));
        var disabled = Inspect(owners[1]);
        AssertEqual(0, disabled.Maps.Count);
        AssertEqual(owners[0], disabled.Ordered.Single().Id);
        AssertEqual(2, MapSceneMedia.ForMap(Inspect().Maps.Single().Map).Count);
        File.WriteAllText(file, original);
        var rollback = Inspect();
        AssertEqual(0, rollback.Issues.Count);
        AssertEqual(0, MapSceneMedia.ForMap(rollback.Maps.Single().Map).Count);
    });
}

static void SceneMediaLifecycle()
{
    var map = ArrivalMap("""
        {"sceneMedia":[
          {"id":"music","assetId":"a.theme","target":"audioSource","anchorPath":"Dock","playOnEnter":true,"loop":true},
          {"id":"bad","assetId":"a.flag","target":"image","anchorPath":"Missing"},
          {"id":"flag","assetId":"a.flag","target":"image","anchorPath":"Dock"},
          {"id":"poster","assetId":"b.flag","target":"rawImage","anchorPath":"Dock"},
          {"id":"effect","assetId":"b.theme","target":"audioSource","anchorPath":"FX"}
        ]}
        """);
    var old = new UnityEngine.AudioClip();
    var music = new UnityEngine.AudioSource { clip = old, isPlaying = true };
    var fx = new UnityEngine.AudioSource();
    var flag = new UnityEngine.UI.Image();
    var poster = new UnityEngine.UI.RawImage();
    var root = new UnityEngine.GameObject("Dock", music, flag, poster);
    var effects = new UnityEngine.GameObject("FX", fx);
    var runtime = new BepInExContentRuntime();
    var assets = runtime.Assets;
    assets["a.theme"] = new UnityEngine.AudioClip();
    assets["b.theme"] = new UnityEngine.AudioClip();
    assets["a.flag"] = new UnityEngine.Sprite();
    assets["b.flag"] = new UnityEngine.Texture2D();
    var previous = UnityEngine.SceneManagement.SceneManager.Active;
    try
    {
        runtime.Enter(map, 101, root, effects);
        AssertEqual(1, runtime.Warnings.Count);
        AssertTrue(runtime.Warnings[0].Contains("Missing"));
        AssertTrue(music.clip == assets["a.theme"] && music.isPlaying && music.loop);
        AssertTrue(fx.clip == assets["b.theme"] && !fx.isPlaying);
        AssertTrue(flag.sprite == assets["a.flag"] && poster.texture == assets["b.flag"]);
        var scriptSprite = flag.sprite = new UnityEngine.Sprite();
        runtime.Leave(102);
        AssertTrue(flag.sprite == scriptSprite && poster.texture == null);
        AssertTrue(music.clip == old && !music.loop && !music.isPlaying && fx.clip == null);

        music.isPlaying = true;
        runtime.Enter(map, 103, root, effects);
        AssertTrue(flag.sprite == assets["a.flag"]);
        var scriptClip = fx.clip = new UnityEngine.AudioClip();
        runtime.Leave(103);
        runtime.Leave(103);
        AssertTrue(flag.sprite == scriptSprite && fx.clip == scriptClip);
        AssertTrue(music.clip == old && music.isPlaying && !music.loop);
        AssertEqual(3, music.Starts);

        // A failed binding must not clear an earlier success or pick a random component.
        runtime.Enter(map, 104, root, new UnityEngine.GameObject("FX", fx, new UnityEngine.AudioSource()));
        AssertTrue(runtime.Warnings.Last().Contains("found 2"));
        AssertTrue(fx.clip == scriptClip && music.clip == assets["a.theme"]);
        runtime.Leave(105);
    }
    finally { UnityEngine.SceneManagement.SceneManager.Active = previous; }
}

static void ScenePrefabLoadType()
{
    foreach (var local in new[] { true, false })
    foreach (var kind in new[] { AssetContentKind.Generic, AssetContentKind.ItemModel,
        AssetContentKind.UiTexture, AssetContentKind.ItemTexture, AssetContentKind.UiSprite, AssetContentKind.AudioClip })
    {
        var registry = new ContentRegistry();
        var id = local ? "author.lamp" : "vendor.lamp";
        var map = ArrivalMap($$"""
            {"sceneObjects":[{"id":"light","assetId":"{{id}}","anchorPath":"Root/Dock"}]}
            """);
        registry.RegisterMap("author", map);
        var asset = new AssetContentDefinition(id, kind, "light.bundle", "assets/light.PREFAB", map.Properties);
        var providers = new Dictionary<string, AssetContentDefinition>();
        if (local) registry.RegisterAsset("author", asset);
        else providers.Add(id, asset);

        var valid = kind is AssetContentKind.Generic or AssetContentKind.ItemModel;
        try { registry.ValidateOwnerReferences("author", providers.ContainsKey, providers); }
        catch (InvalidDataException e) when (!valid && e.Message.Contains(map.Id) &&
            e.Message.Contains("light") && e.Message.Contains(id) && e.Message.Contains("prefab")) { continue; }
        if (!valid) throw new Exception($"Accepted {kind} as scene prefab '{id}'");
    }
}

static void SceneObjectBindings()
{
    const string binding = """{"id":"light","assetId":"vendor.lamp","anchorPath":"Root/Post/Socket"}""";
    var map = ArrivalMap("""{"sceneObjects":[""" + binding + "]}");
    var item = MapSceneObject.ForMap(map).Single();
    AssertEqual("vendor.lamp", item.AssetId);
    AssertEqual("Socket", item.Resolve(new[] { "Root" }, t => t, t =>
        t == "Root" ? new[] { "Other", "Post" } : new[] { "Socket" }));

    static void Reject(Action action, string message)
    {
        try { action(); }
        catch (InvalidDataException e) when (e.Message.Contains(message)) { return; }
        throw new Exception($"Expected mount rejection containing '{message}'");
    }

    Reject(() => item.Resolve(new[] { "Root", "Root" }, t => t, _ => Array.Empty<string>()), "Root");
    Reject(() => item.Resolve(new[] { "Root" }, t => t, _ => new[] { "post" }), "Post");
    Reject(() => item.Resolve(new[] { "Root" }, t => t, _ => new[] { "Post", "Post" }), "Post");
    foreach (var bad in new[]
    {
        binding.Replace("Root/", "/Root/"), binding.Replace("Post", ".."),
        binding.Replace("vendor.lamp", ""), binding.Replace("assetId", "assetID"),
        binding + "," + binding.Replace("Socket", "Other"),
        binding + "," + binding.Replace("light", "second")
    })
        Reject(() => MapSceneObject.ForMap(ArrivalMap("""{"sceneObjects":[""" + bad + "]}")), "sceneObjects");
    Reject(() => MapSceneObject.ForMap(new MapContentDefinition("a.m", "m", "M", "m",
        dataJson: map.DataJson)), "independent scene");

    var registry = new ContentRegistry();
    var properties = new Dictionary<string, string>
    {
        ["sha256"] = new string('a', 64), ["unityVersion"] = "2022.3.62f3"
    };
    registry.RegisterMap("author", new MapContentDefinition("author.lake", "lake", "Lake", "lake",
        "lake.bundle", properties: properties, dataJson: map.DataJson));
    Reject(() => registry.ValidateOwnerReferences("author"), "vendor.lamp");
    var providers = new Dictionary<string, AssetContentDefinition>();
    providers["vendor.lamp"] = new AssetContentDefinition("vendor.lamp", AssetContentKind.Generic,
        "lib.bundle", "lamp.png", properties);
    Reject(() => registry.ValidateOwnerReferences("author", providers.ContainsKey, providers), "prefab");
    providers["vendor.lamp"] = new AssetContentDefinition("vendor.lamp", AssetContentKind.Generic,
        "lib.bundle", "lamp.prefab", properties);
    registry.ValidateOwnerReferences("author", providers.ContainsKey, providers);
    registry.RegisterAsset("vendor", providers["vendor.lamp"]);
    registry.ValidateOwnerReferences("author");
}

static void MapTravelRequiresBoundSpot()
{
    var map = ArrivalMap(); // Only 0 and 7 have a local spawn.
    var registry = new ContentRegistry();
    registry.RegisterMap("author", map);
    var logger = new CollectingOfcmLogger();
    using var transport = new FakeStateTransport();
    using var service = new MapRuntimeService(registry, new GameEventBus(logger), logger, transport);

    const string result = """{"level":"lake","scene":"lake_scene","spot":1}""";
    const string evt = """{"mapId":"author.lake","spot":1,"teleported":true,"result":""" + result + "}";
    AssertTrue(!MapRoutes.TryReadTravelResult(map, evt, true, out var spot) && spot is null);
    transport.TeleportResult = new ModRpcResult(true, result);
    AssertTrue(!service.TeleportAsync("lake").GetAwaiter().GetResult().Ok);

    var legacy = ArrivalMap("""{"travel":{"templateLevelKey":"start"}}""");
    AssertTrue(MapRoutes.TryReadTravelResult(legacy, evt, true, out spot) && spot == 1);
    transport.TeleportResult = new ModRpcResult(true, result.Replace(":1", ":7"));
    AssertTrue(service.TeleportAsync("lake").GetAwaiter().GetResult().Ok);
}

static void MapSpotBindings()
{
    var map = ArrivalMap();
    var rows = MapRoutes.SpotSpawns(map);
    AssertEqual(new MapSpawn("pier", 1, 2, 3, 90), rows[0]);
    AssertEqual(new MapSpawn("camp", 5, 1, 9, 0), rows[7]);
    AssertTrue(!rows.ContainsKey(1));
    const string response = """{"level":"lake","scene":"lake_scene","spot":7}""";
    const string evt = """{"mapId":"author.lake","spot":7,"teleported":true,"result":""" + response + "}";
    AssertTrue(MapRoutes.TryReadTravelResult(map, evt, true, out var spot) && spot == 7);
    AssertTrue(!MapRoutes.MatchesTravelResult(map, evt.Replace(response, response.Replace(":7", ":0")), true));
    AssertTrue(!MapRoutes.MatchesTravelResult(map, response.Replace(",\"spot\":7", ""), false));
    AssertTrue(!MapRoutes.MatchesTravelResult(map, response.Replace(":7", ":-1"), false));
    var valid = map.DataJson;
    foreach (var invalid in new[]
    {
        valid.Replace("\"defaultSpot\":0", "\"defaultSpot\":6"),
        valid.Replace("\"spot\":7", "\"spot\":0"), valid.Replace("\"spot\":7", "\"spot\":-1"),
        valid.Replace("\"poiId\":\"camp\"", "\"poiId\":\"missing\""),
        valid.Replace("\"id\":\"pier\"", "\"id\":\"CAMP\""),
        valid.Replace("\"spawn\"", "\"shop\""), valid.Replace("[5,1,9]", "[5,1]"),
        valid.Replace("[5,1,9]", "[5,1,1e100]"), valid.Replace("[0,1,0,1]", "[0,0,0,0]"),
        valid.Replace("\"travel\"", "\"other\"")
    })
    {
        try { MapRoutes.SpotSpawns(ArrivalMap(invalid)); }
        catch (InvalidDataException e) when (e.Message.Contains("spotSpawns")) { continue; }
        throw new Exception("Invalid spot binding accepted: " + invalid);
    }
}

static void MapArrivalMatchesRequest()
{
    var target = ArrivalMap();
    var other = new MapContentDefinition("example.other", "other", "Other", "OtherScene");
    AssertTrue(!MapArrival.MatchesRequest(target, 7, other, 7));
    AssertTrue(!MapArrival.MatchesRequest(target, null, other, 7));
    AssertTrue(!MapArrival.MatchesRequest(target, 0, target, null));
    AssertTrue(!MapArrival.MatchesRequest(target, 0, target, 7));
    AssertTrue(MapArrival.MatchesRequest(target, 0, target, 0));
    AssertTrue(MapArrival.MatchesRequest(target, null, target, 7));
    AssertTrue(MapArrival.MatchesRequest(null, null, other, null));
}

static void MapArrivalSteps()
{
    var map = ArrivalMap();
    MapArrival Start() => new(map, map.SceneAssetPath!, 0, 0);
    var arrival = Start();
    AssertEqual(ArrivalStep.Wait, arrival.Advance(10, false, null));
    AssertEqual(ArrivalStep.Load, arrival.Advance(1500, false, null));
    AssertEqual(ArrivalStep.Wait, arrival.Advance(5000, false, null));
    arrival.BindSpot(7);
    AssertEqual("camp", arrival.Spawn!.PoiId);
    AssertEqual(ArrivalStep.Wait, arrival.Advance(6500, true, 42));
    AssertEqual(ArrivalStep.Place, arrival.Advance(7500, true, 42));
    AssertEqual(ArrivalStep.Cancelled, arrival.Advance(7900, true, 43));
    var native = Start();
    AssertEqual(ArrivalStep.Wait, native.Advance(500, true, null));
    AssertEqual(ArrivalStep.Wait, native.Advance(3000, false, null));
    AssertEqual(ArrivalStep.Wait, native.Advance(3100, true, 12));
    AssertEqual(ArrivalStep.TimedOut, native.Advance(20000, true, 12));
    var unbound = Start();
    unbound.BindSpot(1234);
    AssertEqual(ArrivalStep.Complete, unbound.Advance(0, true, 42));
    AssertEqual(ArrivalStep.TimedOut, Start().Advance(90000, false, null));
}

static void StreamedMapIndex()
{
    // Minimal UnityFS v8 with a class-142 v22 index followed by an unrelated serialized scene.
    static byte[] Bundle(bool streamed)
    {
        using var index = new MemoryStream();
        using var w = new BinaryWriter(index);
        void Aligned(string text)
        {
            w.Write(text.Length);
            w.Write(System.Text.Encoding.ASCII.GetBytes(text));
            while (index.Position % 4 != 0) w.Write((byte)0);
        }
        Aligned("world");
        w.Write(0);
        w.Write(2);
        Aligned("Assets/World/Lake.unity");
        w.Write(new byte[20]);
        Aligned("Assets/World/Icon.png");
        w.Write(new byte[44]);
        Aligned("world");
        w.Write(1);
        Aligned("shared");
        w.Write(streamed);

        using var file = new MemoryStream();
        using var f = new BinaryWriter(file);
        file.Position = 48;
        f.Write("2022.3.62f3\0"u8);
        f.Write(19);
        f.Write(false);
        f.Write(1);
        f.Write(142);
        f.Write(new byte[19]);
        f.Write(1);
        while (file.Position % 4 != 0) f.Write((byte)0);
        f.Write(1L);
        f.Write(0L);
        f.Write((int)index.Length);
        f.Write(0);
        var offset = file.Position;
        f.Write(index.ToArray());
        file.Position = 8;
        f.Write(System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(22));
        file.Position = 20;
        f.Write(System.Buffers.Binary.BinaryPrimitives.ReverseEndianness((int)offset - 48));
        f.Write(System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(file.Length));
        f.Write(System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(offset));

        using var dir = new MemoryStream();
        using var d = new BinaryWriter(dir);
        int Big(int n) => System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(n);
        long Long(long n) => System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(n);
        d.Write(new byte[16]);
        d.Write(Big(1));
        d.Write(Big((int)file.Length + 64));
        d.Write(Big((int)file.Length + 64));
        d.Write((short)0);
        d.Write(Big(2));
        d.Write(0L);
        d.Write(Long(file.Length));
        d.Write(Big(4));
        d.Write("BuildPlayer-Lake.sharedAssets\0"u8);
        d.Write(Long(file.Length));
        d.Write(Long(64));
        d.Write(Big(4));
        d.Write("BuildPlayer-Lake\0"u8);
        using var bundle = new MemoryStream();
        using var writer = new BinaryWriter(bundle);
        writer.Write("UnityFS\0"u8);
        writer.Write(Big(8));
        writer.Write((short)0);
        writer.Write(Long(48 + dir.Length + file.Length + 64));
        writer.Write(Big((int)dir.Length));
        writer.Write(Big((int)dir.Length));
        writer.Write(Big(64));
        bundle.Position = 48;
        writer.Write(dir.ToArray());
        writer.Write(file.ToArray());
        writer.Write(new byte[64]);
        return bundle.ToArray();
    }

    WithTempRoot(root =>
    {
        var file = Path.Combine(root, "world.bundle");
        File.WriteAllBytes(file, Bundle(true));
        AssertSequence(new[] { "Assets/World/Lake.unity" }, MapRoutes.ReadStreamedScenePaths(file));
        File.WriteAllBytes(file, Bundle(false));
        AssertEqual(0, MapRoutes.ReadStreamedScenePaths(file).Count);
    });
}

static void SharedMapIdentityFields()
{
    WithTempRoot(root =>
    {
        const string owner = "example.harbor";
        var dir = Directory.CreateDirectory(Path.Combine(root, owner)).FullName;
        WriteManifest(dir, """{"id":"example.harbor","version":"1.0.0","contentFiles":["map.json"]}""");
        var mod = ModDiscovery.Discover(root).Manifests.Single();
        void Write(object properties, object data) =>
            File.WriteAllText(Path.Combine(dir, "map.json"), JsonSerializer.Serialize(new
            {
                content = new[] { new { id = "example.harbor.map", kind = "map", mapKey = "north",
                    sceneName = "Pier", properties, data } }
            }));

        Write(new { server_location_key = " dock ", sceneName = "Pier" },
            new { map_key = "north", sceneAssetPath = "Assets/Pier.unity",
                travel = new { templateLevelKey = "level_001_lake" } });
        using var host = new OfcmHost(new OfcmHostOptions(root));
        AssertEqual(0, host.Load().Issues.Count);
        var map = host.Content.Maps.Single();
        AssertEqual("dock", MapRoutes.LocationKey(map));
        AssertEqual("Assets/Pier.unity", map.SceneAssetPath);
        AssertTrue(MapRoutes.Matches(map, "dock"));

        void Reject(object properties, object data, string field)
        {
            Write(properties, data);
            try { DeclaredContentValidator.Validate(mod, null); }
            catch (InvalidDataException e) when (e.Message.Contains(map.Id) && e.Message.Contains(field)) { return; }
            throw new Exception("Expected invalid map field: " + field);
        }
        Reject(new { mapKey = "other" }, new { }, "mapKey");
        Reject(new { }, new { scene_name = "Other" }, "sceneName");
        Reject(new { serverLocationKey = "dock" }, new { server_location_key = "bay" }, "serverLocationKey");
        Reject(new { }, new { sceneAssetPath = 42 }, "sceneAssetPath");
    });
}

static void MapAliasClaims()
{
    var registry = new ContentRegistry();
    var first = new MapContentDefinition("author.a.world", "port", "Port", "port");
    var other = new MapContentDefinition("author.a.river", "free", "River", "river", serverLocationKey: "AUTHOR.A.WORLD");
    registry.RegisterMap("author.a", first);
    var rejected = false;
    try { registry.RegisterMap("author.a", other); }
    catch (InvalidOperationException e) { rejected = e.Message.Contains(first.Id) && e.Message.Contains(other.Id); }
    AssertTrue(rejected);
    registry.RegisterMap("author.b", new MapContentDefinition("author.b.free", "free", "Free", "river"));
    registry.RemoveAllByOwner("author.a");
    registry.RegisterMap("author.a", first);

    WithTempRoot(root =>
    {
        ContentPreflight Inspect() => ContentPreflight.Inspect(new DependencyResolver().Resolve(
            ModDiscovery.Discover(root).Manifests, GameBaseline.Version, OfcmApi.ParsedVersion));
        ResourcePackage(root, "author.map", "world", "map_world", "CAB-world");
        AssertEqual("author.map.world", Inspect().Maps.Single().Map.Id);
        ResourcePackage(root, "author.b", "lib", "library", "CAB-library", new object[] {
            new { id = "author.b.map", kind = "map", sceneName = "pier", mapKey = "port",
                sceneAssetPath = @"assets\LAKE.unity" } });
        ResourcePackage(root, "author.c", "extra", "extra", "CAB-extra", null, "author.b");
        var blocked = Inspect();
        AssertEqual(0, blocked.Maps.Count);
        AssertEqual(0, blocked.Ordered.Count);
        AssertTrue(blocked.Issues.Any(i => i.Message.Contains("author.b.map") && i.Message.Contains("author.map.world")));
        AssertTrue(blocked.Issues.Any(i => i.Stage == "dependency" && i.ModId == "author.c"));
    });
}

static void TemplateOrder()
{
    WithTempRoot(root =>
    {
        ItemContentDefinition Make(string key, string parent) =>
            new("example." + key, key, key, 3, templateSystemId: parent);
        var items = new[] { Make("a", "y"), Make("b", "z"), Make("z", "original"), Make("y", "z") };
        var plan = ItemTemplateOrder.Build(items.Reverse());
        AssertSequence(new[] { "z", "y", "a", "b" }, plan.Select(i => i.SystemId));
        var before = ItemNumericIdAllocator.Allocate(root, items, Array.Empty<int>(), new Dictionary<string, int>());
        var after = ItemNumericIdAllocator.Allocate(root, plan, Array.Empty<int>(), new Dictionary<string, int>());
        foreach (var item in items)
            AssertEqual(before.BySystemId[item.SystemId], after.BySystemId[item.SystemId]);
    });
}

static void TemplateCycles()
{
    WithTempRoot(root =>
    {
        void Add(string id, string key, string parent, params string[] dependencies)
        {
            var folder = Directory.CreateDirectory(Path.Combine(root, id)).FullName;
            WriteManifest(folder, JsonSerializer.Serialize(new
            {
                id, version = "1.0.0", dependencies, contentFiles = new[] { "items.json" }
            }));
            var item = new { id = id + ".item", kind = "item", systemId = key, templateSystemId = parent, categoryId = 3 };
            File.WriteAllText(Path.Combine(folder, "items.json"), JsonSerializer.Serialize(new { content = new[] { item } }));
        }

        Add("example.a", "left", "right");
        Add("example.b", "right", "left");
        Add("example.c", "child", "left", "example.a");
        Add("example.d", "@self", "@self");
        Add("example.good", "@rod", "original");
        using var host = new OfcmHost(new OfcmHostOptions(root));
        var result = host.Load();
        AssertSequence(new[] { "example.good" }, result.LoadOrder);
        AssertEqual(2, result.Issues.Count(i => i.Message.Contains("left -> right -> left")));
        AssertEqual(3, result.Issues.Count(i => i.Message.Contains("Circular item templateSystemId")));
        AssertEqual(1, result.Issues.Count(i => i.Stage == "dependency"));
    });
}

static void ItemTemplateInheritance()
{
    // The catalog wrapper only exposes base properties. A native read resolves the actual item.
    var wrapper = new TemplateItem();
    var part = new TemplatePart { Size = 20 };
    var template = new TemplateRod { Level = 3, Length = 180, Parts = new TemplateParts(2), Default = part };
    template.Parts[0] = part;
    ItemTemplateCopier.View Read(object value) => value switch
    {
        TemplateItem item when ReferenceEquals(item, wrapper) => new(1, template),
        TemplateParts parts => new(2, parts, parts.Length),
        TemplatePart p => new(3, p),
        _ => throw new InvalidOperationException("Unexpected template reference.")
    };

    var first = new TemplateRod();
    var second = new TemplateRod();
    ItemTemplateCopier.Copy(wrapper, first, Read);
    ItemTemplateCopier.Copy(wrapper, second, Read);
    AssertEqual(3, first.Level);
    AssertEqual(180, first.Length);
    AssertEqual(20, first.Default.Size);
    AssertEqual(2, first.Parts.Length);
    AssertTrue(first.Parts[1] is null);
    AssertTrue(ReferenceEquals(first.Parts[0], first.Default));

    first.Default.Size = 30;
    first.Parts[0] = null;
    AssertTrue(template.Parts[0] is { Size: 20 });
    AssertTrue(second.Parts[0] is { Size: 20 });

    try
    {
        ItemTemplateCopier.Copy(wrapper, new TemplateRod(), _ => new(1, wrapper));
    }
    catch (InvalidCastException)
    {
        return;
    }

    throw new InvalidOperationException("A base wrapper must not produce a partially initialized rod.");
}

static void ItemNumericIdsAreAllocatedAndPersisted()
{
    WithTempRoot(root =>
    {
        var mods = Path.Combine(root, "mods");
        var items = new[]
        {
            new ItemContentDefinition("example.item.third", "system_third", "Third", 1, numericId: 16434),
            new ItemContentDefinition("example.item.first", "system_first", "First", 1, numericId: 16434),
            new ItemContentDefinition("example.item.second", "system_second", "Second", 1, numericId: 16434)
        };
        var first = ItemNumericIdAllocator.Allocate(
            mods,
            items,
            new[] { 16433 },
            new Dictionary<string, int>());
        AssertEqual(16434, first.ByContentId["example.item.first"]);
        AssertEqual(16435, first.ByContentId["example.item.second"]);
        AssertEqual(16436, first.ByContentId["example.item.third"]);
        ItemNumericIdAllocator.Commit(mods, first.State);

        var second = ItemNumericIdAllocator.Allocate(
            mods,
            items.Reverse().ToArray(),
            new[] { 16433 },
            new Dictionary<string, int>());
        AssertEqual(16434, second.ByContentId["example.item.first"]);
        AssertEqual(16435, second.ByContentId["example.item.second"]);
        AssertEqual(16436, second.ByContentId["example.item.third"]);

        var collision = ItemNumericIdAllocator.Allocate(
            mods,
            items,
            new[] { 16433, 16434 },
            new Dictionary<string, int>());
        AssertTrue(collision.ByContentId.Values.Distinct().Count() == items.Length);
        AssertTrue(!collision.ByContentId.Values.Contains(16434));
    });
}

static void ResourcePackage(string root, string owner, string bytes, string name, string cab,
    object[]? extra = null, params string[] dependencies)
{
    var dir = Directory.CreateDirectory(Path.Combine(root, owner)).FullName;
    WriteManifest(dir, JsonSerializer.Serialize(new
    {
        id = owner, version = "1.0.0", dependencies, contentFiles = new[] { "content.json" }
    }));
    var bundle = Path.Combine(dir, "same.bundle");
    File.WriteAllText(bundle, bytes);
    var properties = new { sha256 = Sha256Hex(bundle), unityVersion = "2022.3.62f3", bundleName = name, cabNames = cab };
    object entry = owner == "author.map"
        ? new { id = owner + ".world", kind = "map", mapKey = "lake", sceneName = "lake",
            assetBundleFile = "same.bundle", sceneAssetPath = "Assets/Lake.unity", properties }
        : new { id = owner + ".model", kind = "asset", bundleFile = "same.bundle", assetPath = "assets/root", properties };
    var content = new[] { entry }.Concat(extra ?? Array.Empty<object>());
    File.WriteAllText(Path.Combine(dir, "content.json"), JsonSerializer.Serialize(new { content }));
}

static void LargeUnityBlock()
{
    // Model a > 3 GiB plain block while retaining just the bytes the reader needs.
    const uint size = 0xc0000000;
    const int directoryLength = 60;
    var data = new byte[48 + directoryLength + 48];
    "UnityFS\0"u8.CopyTo(data);
    System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(8), 8);
    var length = size + 48L + directoryLength;
    System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(data.AsSpan(14), length);
    void Number(int position, uint n) =>
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(position), n);
    Number(22, directoryLength);
    Number(26, directoryLength);
    Number(30, 64);
    Number(64, 1);
    Number(68, size);
    Number(72, size);
    Number(78, 1);
    Number(94, size);
    Number(98, 4);
    "CAB-x\0"u8.CopyTo(data.AsSpan(102));
    using var stream = new LargeBlockStream(data, length);
    var result = UnityBundleIdentity.Read(stream, "large.bundle");
    AssertSequence(new[] { "CAB-x" }, result!.Cabs);
    AssertEqual((long)data.Length, stream.Position);
}

static void InvalidUnityDirectory()
{
    WithTempRoot(root =>
    {
        ResourcePackage(root, "bad.mod", "UnityFS\0\0\0\0\u0008", "one", "CAB-1");
        ResourcePackage(root, "safe.mod", "legacy", "two", "CAB-2");
        using var host = new OfcmHost(new OfcmHostOptions(root));
        var result = host.Load();
        AssertSequence(new[] { "safe.mod" }, result.LoadOrder);
        AssertTrue(result.Issues.Single().Message.Contains("Invalid UnityFS index"));
    });
}

static void BundleIdentityConflicts()
{
    foreach (var byName in new[] { true, false })
    WithTempRoot(root =>
    {
        ResourcePackage(root, "author.a", "a", "same", "CAB-1,CAB-2");
        ResourcePackage(root, "author.map", "b", byName ? "SAME" : "unique", byName ? "CAB-3" : "cab-2");
        ResourcePackage(root, "author.child", "c", "child", "CAB-4", null, "author.a");
        ResourcePackage(root, "author.safe", "s", "safe", "CAB-5");
        using var host = new OfcmHost(new OfcmHostOptions(root));
        var result = host.Load();
        AssertSequence(new[] { "author.safe" }, result.LoadOrder);
        AssertEqual(2, result.Issues.Count(i => i.Stage == "content-conflict" &&
            i.Message.Contains(byName ? "Bundle name" : "CAB") && i.Message.Contains("author.map.world")));
        AssertEqual(1, result.Issues.Count(i => i.Stage == "dependency"));
    });
}

static void BundleIdentityReuse()
{
    WithTempRoot(root =>
    {
        ResourcePackage(root, "author.a", "shared", "shared", "CAB-1");
        ResourcePackage(root, "author.b", "shared", "shared", "CAB-1");
        ResourcePackage(root, "author.c", "other", "different", "CAB-2");
        using var host = new OfcmHost(new OfcmHostOptions(root));
        AssertEqual(0, host.Load().Issues.Count);
        AssertEqual(3, host.Content.Assets.Count);
    });
}

static void MissingContentReferences()
{
    WithTempRoot(root =>
    {
        ResourcePackage(root, "author.a", "a", "a", "CAB-a", new object[] {
            new { id = "author.a.rod", kind = "item", systemId = "@rod", categoryId = 2,
                assetIds = new[] { "absent.model" } } });
        ResourcePackage(root, "author.b", "b", "b", "CAB-b", new object[] {
            new { id = "author.b.map", kind = "map", mapKey = "a", sceneName = "a", thumbnailAssetId = "author.b.icon" } });
        ResourcePackage(root, "author.c", "c", "c", "CAB-c", new object[] {
            new { id = "author.c.map", kind = "map", mapKey = "b", sceneName = "b", dependencies = new[] { "author.c.d" } } });
        var mods = ModDiscovery.Discover(root).Manifests;
        AssertEqual(2, DeclaredContentValidator.Validate(mods.Single(m => m.Id == "author.a"), null));
        using var host = new OfcmHost(new OfcmHostOptions(root));
        var result = host.Load();
        AssertEqual(0, result.LoadedMods.Count);
        foreach (var field in new[] { "assetIds", "thumbnailAssetId", "dependencies" })
            AssertTrue(result.Issues.Any(i => i.Stage == "content" && i.Message.Contains(field)));
    });
}

static void ResourceProviderOrder()
{
    WithTempRoot(root =>
    {
        ResourcePackage(root, "author.a.lib", "a", "a", "CAB-a");
        ResourcePackage(root, "author.a", "b", "b", "CAB-b", new object[] {
            new { id = "author.a.rod", kind = "item", systemId = "@rod", categoryId = 2,
                assetIds = new[] { "author.a.lib.model" } },
            new { id = "author.a.map", kind = "map", mapKey = "a", sceneName = "a",
                thumbnailAssetId = "author.a.model", dependencies = new[] { "author.a.lib.model" } }
        }, "author.a.lib");
        var consumer = ModDiscovery.Discover(root).Manifests.Single(m => m.Id == "author.a");
        AssertEqual(3, DeclaredContentValidator.Validate(consumer, null));
        using var host = new OfcmHost(new OfcmHostOptions(root));
        AssertSequence(new[] { "author.a.lib", "author.a" }, host.Load().LoadOrder);
    });
}

static void FrameworkContentIds()
{
    WithTempRoot(root =>
    {
        void Pack(string owner, bool reverse)
        {
            var dir = Directory.CreateDirectory(Path.Combine(root, owner)).FullName;
            WriteManifest(dir, JsonSerializer.Serialize(new { id = owner, version = "1.0.0", contentFiles = new[] { "pack.json" } }));
            object[] rows = {
                new { kind = "gear", gearKind = "rod", item = new { localId = "rod", categoryId = 3, numericId = 99 } },
                new { kind = "item", systemId = "@float", categoryId = 28, numericId = 99 },
                new { kind = "fish", localId = "silver", mapKeys = new[] { "@lake" } },
                new { kind = "map", localId = "lake", sceneName = owner + "_scene",
                    data = new { map_key = " @lake ", fishRoster = new[] { "@silver" } } },
                new { kind = "marker", localId = "lake", runtimeId = 99 },
                new { kind = "marker", id = owner + ".legacy" }
            };
            if (reverse) Array.Reverse(rows);
            File.WriteAllText(Path.Combine(dir, "pack.json"), JsonSerializer.Serialize(new { content = rows }));
        }
        Pack("example.beta", false);
        Pack("example.alpha", true);
        var plan = ContentPreflight.Inspect(new DependencyResolver().Resolve(
            ModDiscovery.Discover(root).Manifests, "4.0.25034", OfcmApi.ParsedVersion));
        AssertEqual(0, plan.Issues.Count);
        AssertEqual(14, plan.DeclaredContent.All.Count);
        Pack("example.alpha", false);
        using var host = new OfcmHost(new OfcmHostOptions(root));
        AssertEqual(0, host.Load().Issues.Count);
        var index = host.RegisteredContent;
        AssertSequence(plan.DeclaredContent.All, index.All);
        AssertSequence(Enumerable.Range(1, 14), index.All.Select(r => r.RuntimeId));
        AssertTrue(index.FindByRuntimeId(0) == null && index.FindByRuntimeId(15) == null);
        foreach (var row in index.All)
            AssertEqual(row, index.FindByRuntimeId(row.RuntimeId));
        AssertEqual(2, index.ByKind("gear.rod").Count());
        AssertEqual(2, host.Content.Fish.Select(f => f.FishKey).Distinct().Count());
        AssertEqual(2, host.Content.Maps.Select(m => m.MapKey).Distinct().Count());
        AssertEqual("ofcm_63321a3533541def_rod", host.Content.Items.Single(i => i.Id == "example.alpha.auto.item.rod").SystemId);
        foreach (var owner in new[] { "example.alpha", "example.beta" })
        {
            AssertTrue(index.Find(owner + ".legacy") != null);
            AssertEqual(owner + ".auto.item.rod", host.Content.Gears.Single(g => g.Id == owner + ".auto.gear.rod").Item.Id);
            var fish = host.Content.Fish.Single(f => f.Id == owner + ".auto.fish.silver");
            var map = host.Content.Maps.Single(m => m.Id == owner + ".auto.map.lake");
            AssertEqual(map.MapKey, fish.MapKeys.Single());
            using var data = JsonDocument.Parse(map.DataJson);
            AssertEqual(map.MapKey, data.RootElement.GetProperty("map_key").GetString());
            AssertEqual(fish.FishKey, map.FishRoster.Single().FishKey);
        }
        var bindings = ItemNumericIdAllocator.Allocate(root, host.Content.Items, new[] { 99 }, new Dictionary<string, int>());
        AssertSequence(Enumerable.Range(100, 4), bindings.BySystemId.Values.OrderBy(id => id));
        AssertTrue(host.CreateContentManifest().Items.All(i => i.NumericId == 0));

        // A second copy cannot silently claim the same namespace, even if
        // it lives in another directory and declares different content.
        var copy = Directory.CreateDirectory(Path.Combine(root, "other-folder")).FullName;
        WriteManifest(copy, """{"id":"example.alpha","version":"1.0.0","contentFiles":["other.json"]}""");
        File.WriteAllText(Path.Combine(copy, "other.json"), """{"content":[{"kind":"marker","localId":"new"}]}""");
        var duplicate = ContentPreflight.Inspect(new DependencyResolver().Resolve(
            ModDiscovery.Discover(root).Manifests, "4.0.25034", OfcmApi.ParsedVersion));
        AssertTrue(duplicate.Issues.Any(i => i.ModId == "example.alpha" && i.Message.Contains("Duplicate mod id")));
        AssertEqual(7, duplicate.DeclaredContent.All.Count);
        AssertTrue(duplicate.DeclaredContent.All.All(r => r.OwnerModId == "example.beta"));
    });
}

static void InvalidGeneratedIds()
{
    WithTempRoot(root =>
    {
        var dir = Directory.CreateDirectory(Path.Combine(root, "example.alpha")).FullName;
        WriteManifest(dir, """{"id":"example.alpha","version":"1.0.0","contentFiles":["pack.json"]}""");
        foreach (var rows in new[]
        {
            """{"kind":"marker"}""",
            """{"kind":"marker","id":"","localId":"test"}""",
            """{"kind":"marker","localId":"../other"}""",
            """{"kind":"item","localId":"rod"}""",
            """{"kind":"fish","localId":"silver","fishKey":null,"mapKeys":["a"]}""",
            """{"kind":"marker","localId":"a"},{"kind":"marker","id":"example.alpha.auto.marker.a"}""",
            """{"kind":"item","localId":"a","categoryId":3},{"kind":"item","systemId":"@a","categoryId":3}""",
            """{"kind":"item","localId":"rod","categoryId":3},{"kind":"gear","gearKind":"rod","item":{"localId":"rod","categoryId":3}}""",
            """{"kind":"gear","gearKind":"rod","item":{"localId":"rod","categoryId":3}},{"kind":"item","localId":"rod","categoryId":3}""",
            """{"kind":"gear","localId":"rodA","gearKind":"rod","item":{"localId":"rod","categoryId":3}},{"kind":"gear","localId":"rodB","gearKind":"rod","item":{"localId":"rod","categoryId":3}}""",
            """{"kind":"item","localId":"rod","categoryId":3},{"kind":"gear","id":"example.alpha.explicit","gearKind":"rod","item":{"localId":"rod","categoryId":3}}""",
            """{"kind":"item","id":"example.alpha.item.rod","systemId":"@rod","categoryId":3},{"kind":"gear","gearKind":"rod","item":{"id":"example.alpha.item.rod","systemId":"@rod","categoryId":3}}"""
        })
        {
            File.WriteAllText(Path.Combine(dir, "pack.json"), "{\"content\":[" + rows + "]}");
            using var host = new OfcmHost(new OfcmHostOptions(root));
            AssertTrue(host.Load().HasIssues);
            AssertEqual(0, host.RegisteredContent.All.Count);
        }
    });
}

static void IndependentContentNames()
{
    WithTempRoot(root =>
    {
        foreach (var owner in new[] { "example.alpha", "example.alpha.nested" })
        {
            var dir = Directory.CreateDirectory(Path.Combine(root, owner)).FullName;
            WriteManifest(dir, $$"""
            {"id":"{{owner}}","version":"1.0.0","contentFiles":["items.json"]}
            """);
            var bundle = Path.Combine(dir, "same.bundle");
            File.WriteAllText(bundle, owner);
            File.WriteAllText(Path.Combine(dir, "items.json"), $$"""
            {"content":[
                {"id":"{{owner}}.item.float","kind":"item","categoryId":28,"systemId":"@float","templateSystemId":"@base","numericId":123},
                {"id":"{{owner}}.nested.model","kind":"asset","bundleFile":"same.bundle","assetPath":"assets/model",
                 "properties":{"sha256":"{{Sha256Hex(bundle)}}","unityVersion":"2022.3.62f3"} }
            ]}
            """);
        }
        using var host = new OfcmHost(new OfcmHostOptions(root));
        AssertEqual(0, host.Load().Issues.Count);
        var items = host.Content.Items;
        AssertEqual(2, items.Select(item => item.SystemId).Distinct().Count());
        AssertEqual("ofcm_63321a3533541def_float", items[0].SystemId);
        AssertEqual("ofcm_63321a3533541def_base", items[0].TemplateSystemId);
        AssertEqual(2, host.Content.Assets.Count);
        AssertEqual(Path.Combine(root, "example.alpha"), host.GetContentDirectory("example.alpha.nested.model"));
        AssertEqual(Path.Combine(root, "example.alpha.nested"), host.GetContentDirectory("example.alpha.nested.nested.model"));
        var manifest = host.CreateContentManifest();
        AssertEqual(2, manifest.Items.Count);
        AssertTrue(manifest.Items.All(i => i.NumericId == 0));
        AssertTrue(host.Content.All.Where(i => i.Kind == "item").All(i => i.Properties["numericId"] == ""));
    });
}

static void ConflictingOwners()
{
    WithTempRoot(root =>
    {
        foreach (var id in new[] { "author.a", "author.b", "author.c", "author.d", "author.safe" })
        {
            var dir = Directory.CreateDirectory(Path.Combine(root, id)).FullName;
            var depends = id == "author.c" ? new[] { "author.a" } :
                id == "author.d" ? new[] { "author.c" } : Array.Empty<string>();
            WriteManifest(dir, JsonSerializer.Serialize(new
            {
                id, version = "1.0.0", dependencies = depends, contentFiles = new[] { "items.json" }
            }));
            var systemId = id == "author.a" ? "ROD" : id == "author.b" ? "rod" : "@rod";
            File.WriteAllText(Path.Combine(dir, "items.json"), $$"""
                {"content":[{"id":"{{id}}.rod","kind":"item","categoryId":1,"systemId":"{{systemId}}"}]}
                """);
        }

        using (var host = new OfcmHost(new OfcmHostOptions(root)))
        {
            var result = host.Load();
            AssertSequence(new[] { "author.safe" }, result.LoadOrder);
            AssertEqual(2, result.Issues.Count(i => i.Stage == "content-conflict" &&
                i.Message.Contains("author.a.rod") && i.Message.Contains("author.b.rod")));
            AssertEqual(2, result.Issues.Count(i => i.Stage == "dependency"));
            AssertEqual(1, host.Content.Items.Count);
        }
        var game = Path.Combine(root, "game");
        var plan = NativeClientPatchService.Plan(root, game, "4.0.25034", OfcmApi.ParsedVersion);
        AssertTrue(plan.HasBlockingIssues);
        AssertTrue(!NativeClientPatchService.Apply(plan, game).Ok);
        AssertTrue(!Directory.Exists(game));
        ModControlFile.SetEnabled(root, "author.b", false);
        using var clean = new OfcmHost(new OfcmHostOptions(root));
        AssertEqual(0, clean.Load().Issues.Count);
        AssertEqual(4, clean.Content.Items.Count);
    });
}

static void WriteGearPack(string root, string owner, string kind = "rod", string modelKind = "ItemModel",
    string? binding = null, string systemId = "@starter")
{
    var folder = Directory.CreateDirectory(Path.Combine(root, owner)).FullName;
    File.WriteAllText(Path.Combine(folder, "models.bundle"), owner);
    File.WriteAllText(Path.Combine(folder, "mod.json"), JsonSerializer.Serialize(new
    {
        id = owner, version = "1.0.0", contentFiles = new[] { "gear.json" }
    }));
    object Asset(string role, string type) => new
    {
        id = $"{owner}.{role}", kind = "asset", assetKind = type, bundleFile = "models.bundle",
        assetPath = role switch { "icon" => "assets/icon.png", "material" => "assets/item.mat", _ => "assets/model.prefab" },
        properties = new { sha256 = Sha256Hex(Path.Combine(folder, "models.bundle")), unityVersion = "2022.3.62f3" }
    };
    var content = new object[]
    {
        new { id = owner + ".gear", kind = "gear", gearKind = kind,
            properties = new { modelAssetId = binding ?? owner + ".model", iconAssetId = owner + ".icon",
                materialAssetId = owner + ".material" },
            item = new { id = owner + ".item", systemId, categoryId = 3,
                assetIds = new[] { owner + ".material", owner + ".model", owner + ".icon" } } },
        Asset("model", modelKind), Asset("icon", "ItemIcon"), Asset("material", "ItemMaterial")
    };
    File.WriteAllText(Path.Combine(folder, "gear.json"), JsonSerializer.Serialize(new { content }));
}

static void StandaloneGear()
{
    WithTempRoot(root =>
    {
        foreach (var kind in new[] { "rod", "reel", "line", "float", "hook" })
            WriteGearPack(root, "example." + kind, kind);
        WriteGearPack(root, "other.rod");
        using var host = new OfcmHost(new OfcmHostOptions(root));
        var result = host.Load();
        if (result.Issues.Count > 0) throw new Exception(string.Join(" | ", result.Issues));
        var routes = GearModelRoutes.Build(host.Content);
        AssertEqual(6, routes.Count);
        AssertEqual(6, routes.Select(r => r.SystemId).Distinct().Count());
        var icons = GearModelRoutes.ShopIcons(routes, host.Content.Items);
        AssertEqual(routes[0].IconAssetId, icons[routes[0].ItemId]);
        AssertEqual(routes[0].IconAssetId, icons[routes[0].SystemId]);
        var unrelated = new ItemContentDefinition("other.item", routes[0].ItemId, "Other", 1);
        var overlap = GearModelRoutes.ShopIcons(routes, host.Content.Items.Append(unrelated));
        AssertTrue(!overlap.ContainsKey(routes[0].ItemId));
        AssertSequence(new[] { "bobbers", "hooks", "lines", "reels", "rods", "rods" },
            routes.Select(r => r.Bundle).OrderBy(b => b, StringComparer.Ordinal));
        var ids = ItemNumericIdAllocator.Allocate(root, host.Content.Items, Array.Empty<int>(), new Dictionary<string, int>());
        foreach (var route in routes)
        {
            AssertEqual(route.Bundle, GearModelRoutes.BundleForComponent(route.Component));
            AssertEqual(route.ModId + ".model", route.ModelAssetId);
            AssertEqual(route.ModId + ".icon", route.IconAssetId);
            AssertEqual(route.ModId + ".material", route.MaterialAssetId);
            AssertEqual(ids.ByContentId[route.ItemId], ids.BySystemId[route.SystemId]);
        }
    });
}

static void RideLifecycle()
{
    var ride = new WaterRideState<object>();
    var skiff = new object();
    var bike = new object();
    AssertTrue(!ride.SampleFocus(true) && ride.SampleFocus(true));
    ride.Deck = skiff;
    AssertTrue(ride.TryBegin("park", skiff));
    AssertTrue(!ride.TryBegin("drive", skiff) && !ride.TryBegin("drive", bike));
    AssertTrue(ride.Requested == skiff && ride.Action == "park");
    AssertTrue(!ride.SampleFocus(false) && !ride.SampleFocus(true));
    AssertTrue(!ride.Focused && WaterDriveInput.NeedsBrake(true, ride.Focused, false, false));
    AssertTrue(ride.SampleFocus(true));
    ride.Complete();
    AssertTrue(ride.TryBegin("drive", bike));
    int returns = 0;
    ride.RecoverDeck(() => returns++);
    ride.RecoverDeck(() => returns++);
    AssertTrue(returns == 1 && ride.Deck == null);
    ride.Deck = skiff;
    ride.Deck = null; // stepped ashore normally
    ride.RecoverDeck(() => returns++);
    AssertEqual(1, returns);
}

static void DeckActions()
{
    AssertTrue(WaterDisembark.OnDeck(true,0,.345f,1.29f));
    AssertTrue(WaterDisembark.OnDeck(true,.42f,.3f,-3.52f));
    AssertTrue(WaterDisembark.OnDeck(false,0,.52f,1.02f));
    AssertTrue(!WaterDisembark.OnDeck(true,.96f,.3f,3.2f));
    AssertTrue(!WaterDisembark.OnDeck(true,1.44f,.34f,0));
    AssertTrue(!WaterDisembark.OnDeck(true,0,1.25f,1.2f));
    AssertTrue(!WaterDisembark.OnDeck(true,0,.35f,3.84f));
    AssertTrue(!WaterDisembark.OnDeck(false,0,.35f,2.48f));
    AssertTrue(WaterDisembark.Choose(true,-1,0)==WaterDisembark.Action.Ashore);
    AssertTrue(WaterDisembark.Choose(false,-1,0)==WaterDisembark.Action.Look);
    AssertTrue(WaterDisembark.Choose(false,.98f,0)==WaterDisembark.Action.Helm);
    AssertTrue(WaterDisembark.Choose(true,.98f,0)==WaterDisembark.Action.Ashore);
    AssertTrue(WaterDisembark.Choose(true,.98f,-.8f)==WaterDisembark.Action.Helm);
}

static void TrollingFocus()
{
    var controls=new WaterDriveInput();
    bool trolling=WaterDriveInput.ToggleTrolling(false,true,false);
    foreach(int hz in new[] {30,50,60,120})
    {
        for(int frame=0;frame<hz*120;frame++)
        {
            bool focused=frame%hz==0;
            // Ignore any stale manual key state during the background interval.
            bool brake=WaterDriveInput.NeedsBrake(true,focused,trolling,!focused);
            AssertTrue(!brake);
            controls.Advance(true,1.11f,0,WaterDriveInput.TrollingDemand(1.11f,0),brake,1f/hz);
            AssertTrue(!controls.Braking && controls.Throttle>0 && controls.Steering==0);
        }
    }
    AssertTrue(WaterDriveInput.NeedsBrake(true,true,true,true));
    AssertTrue(WaterDriveInput.NeedsBrake(true,false,false,false));
    AssertTrue(!WaterDriveInput.NeedsBrake(true,true,false,false));
    AssertTrue(WaterDriveInput.NeedsBrake(false,false,true,false));
    AssertTrue(WaterDriveInput.NeedsBrake(false,true,true,false));
    AssertTrue(WaterDriveInput.TravelIntent(true,0)==1);
    AssertTrue(WaterDriveInput.TravelIntent(false,0)==0);
    AssertTrue(WaterDriveInput.TravelIntent(true,-1)==-1);
    AssertTrue(!WaterDriveInput.ToggleTrolling(trolling,true,false));
}

static void VehicleResponse()
{
    AssertTrue(WaterDriveInput.ToggleTrolling(false,true,false));
    AssertTrue(!WaterDriveInput.ToggleTrolling(true,true,false));
    AssertTrue(!WaterDriveInput.ToggleTrolling(false,true,true));
    AssertTrue(!WaterDriveInput.ToggleTrolling(false,false,false));
    AssertEqual(0,WaterDriveInput.Socket(true,true));
    AssertEqual(0,WaterDriveInput.Socket(true,false));
    AssertEqual(1,WaterDriveInput.Socket(false,true));
    AssertEqual(-1,WaterDriveInput.Socket(false,false));
    AssertEqual(8,WaterDriveInput.GuidePoint(0,9,9,-1,-1));
    AssertEqual(0,WaterDriveInput.GuidePoint(8,9,9,-1,-1));
    AssertEqual(-1,WaterDriveInput.GuidePoint(9,9,9,-1,-1));
    AssertEqual(-1,WaterDriveInput.GuidePoint(1,9,12,2,6));
    AssertEqual(-1,WaterDriveInput.GuidePoint(0,9,8,-1,-1));
    AssertTrue(Enumerable.Range(0,5).Select(i=>WaterDriveInput.GuidePoint(i,5,7,1,3))
        .SequenceEqual(new[]{6,4,3,1,0}));
    AssertTrue(WaterDriveInput.TrollingDemand(0,0)==.31f);
    AssertTrue(WaterDriveInput.TrollingDemand(4,1)==0 && WaterDriveInput.TrollingDemand(0,-1)==0);
    AssertTrue(WaterDriveInput.TrollingDemand(1.11f,1)>WaterDriveInput.TrollingDemand(1.11f,0));
    var loops=new List<float[]>();
    foreach(bool boat in new[] {false,true})
    {
        foreach(bool wash in new[] {false,true})
        {
            var pcm=WaterMotorSound.Loop(boat,wash);
            AssertEqual(2*WaterMotorSound.Rate,pcm.Length);
            AssertTrue(pcm.All(s=>float.IsFinite(s)&&Math.Abs(s)<.9f));
            AssertTrue(pcm.Average(s=>s*s)>.001 && Math.Abs(pcm.Average())<.01);
            AssertTrue(!loops.Any(other=>other.SequenceEqual(pcm)));
            AssertTrue(Math.Abs(pcm[0]-pcm[^1])<.23f);
            loops.Add(pcm);
        }
        var idle=WaterMotorSound.Levels(boat,0,0,false);
        var loaded=WaterMotorSound.Levels(boat,8,1,false);
        var braking=WaterMotorSound.Levels(boat,8,1,true);
        AssertTrue(idle.Engine>0 && idle.Wash==0 && loaded.Wash>0);
        AssertTrue(loaded.Engine>idle.Engine && loaded.Pitch>braking.Pitch && braking.Pitch>idle.Pitch);
        foreach(int hz in new[] {30,50,60,120})
        {
            var turn=new WaterDriveInput();
            var slow=new WaterDriveInput();
            for(int t=0;t<hz;t++)
            {
                turn.Advance(boat,10,1,1,false,1f/hz);
                slow.Advance(boat,1,1,1,false,1f/hz);
            }
            AssertTrue(turn.Steering<slow.Steering && slow.Steering>.95f);
            turn.Advance(boat,8,0,-1,false,1f/hz);
            AssertTrue(turn.Braking && turn.Throttle==0);
            for(int t=0;t<hz;t++)turn.Advance(boat,0,0,-1,true,1f/hz);
            AssertTrue(turn.Braking && turn.Steering==0 && turn.Throttle==0);
        }
    }
    float front=WaterMotorSound.Rotation(0,1,.3f),rear=WaterMotorSound.Rotation(0,1,.322f);
    AssertTrue(front>rear && Math.Abs(front-190.986f)<.01f);
    AssertTrue(Math.Abs(WaterMotorSound.Rotation(front,-1,.3f))<.001f);
}

static void BoatBindings()
{
    WithTempRoot(root =>
    {
        void Write(string owner, string engine = "boatEngine", string texture = "ItemTexture",
            string? property = "_BaseMap", bool reference = true)
        {
            WriteGearPack(root, owner, "boat");
            var file = Path.Combine(root, owner, "gear.json");
            var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file))!;
            var rows = json["content"]!.AsArray();
            var hull = rows[0]!;
            var props = hull["properties"]!;
            props.AsObject().Remove("materialAssetId");
            props["textureAssetId"] = owner + ".skin";
            if (property != null) props["textureProperty"] = property;
            props["materialRenderer"] = "Hull/Mesh";
            if (reference) hull["item"]!["assetIds"]!.AsArray().Add(owner + ".skin");
            props["mount." + owner + ".engine"] = "Hull/Motor";
            hull["componentItemIds"] = new System.Text.Json.Nodes.JsonArray(owner + ".engine");
            var skin = JsonSerializer.Deserialize<System.Text.Json.Nodes.JsonObject>(rows[3]!.ToJsonString())!;
            skin["id"] = owner + ".skin";
            skin["assetKind"] = texture;
            skin["assetPath"] = "assets/hull.png";
            rows.Add(skin);
            rows.Add(JsonSerializer.SerializeToNode(new {
                id = owner + ".motor", kind = "gear", gearKind = engine,
                properties = new { modelAssetId = owner + ".model" },
                item = new { id = owner + ".engine", systemId = "@motor", categoryId = 3,
                    assetIds = new[] { owner + ".model" } }
            }));
            File.WriteAllText(file, json.ToJsonString());
        }

        Write("example.alpha");
        Write("example.beta");
        Write("example.badpart", engine: "rodGrip");
        Write("example.badtexture", texture: "ItemIcon");
        Write("example.missing", property: null);
        Write("example.unlisted", reference: false);
        var plan = ContentPreflight.Inspect(new DependencyResolver().Resolve(
            ModDiscovery.Discover(root).Manifests, GameBaseline.Version, OfcmApi.ParsedVersion));
        AssertSequence(new[] { "example.alpha", "example.beta" }, plan.Ordered.Select(m => m.Id));
        AssertEqual(4, plan.Issues.Count);
        AssertEqual(4, plan.GearModels.Select(m => m.SystemId).Distinct().Count());
        foreach (var hull in plan.GearModels.Where(g => g.GearKind == "boat"))
        {
            AssertEqual("BoatAsset", hull.Component);
            AssertEqual("boats", GearModelRoutes.BundleForComponent(hull.Component));
            AssertEqual("_BaseMap", hull.TextureProperty);
            AssertEqual(hull.ModId + ".skin", hull.TextureAssetId);
            var part = plan.GearModels.Single(g => g.ItemId == hull.Mounts.Single().ItemId);
            AssertEqual("BoatEngineAsset", part.Component);
            AssertEqual("boats", part.Bundle);
            AssertEqual(hull.ModId, part.ModId);
        }
        ModControlFile.SetEnabled(root, "example.alpha", false);
        using var host = new OfcmHost(new OfcmHostOptions(root));
        host.Load();
        AssertSequence(new[] { "example.beta", "example.beta" },
            GearModelRoutes.Build(host.Content).Select(r => r.ModId));
    });
}

static void GearVisualLoadTypes()
{
    WithTempRoot(root =>
    {
        WriteGearPack(root, "example.good");
        // A material reference without a renderer is metadata only.
        var good = Path.Combine(root, "example.good", "gear.json");
        File.WriteAllText(good, File.ReadAllText(good).Replace("assets/item.mat", "assets/unused.prefab"));
        foreach (var role in new[] { "icon", "material" })
        {
            var owner = "example." + role;
            WriteGearPack(root, owner);
            var path = Path.Combine(root, owner, "gear.json");
            var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
            var rows = json["content"]!.AsArray();
            var asset = rows.Single(row => row!["id"]!.GetValue<string>() == owner + "." + role)!;
            asset["assetPath"] = "assets/wrong.PREFAB";
            if (role == "material") rows[0]!["properties"]!["materialRenderer"] = ".";
            File.WriteAllText(path, json.ToJsonString());
        }
        var plan = ContentPreflight.Inspect(new DependencyResolver().Resolve(
            ModDiscovery.Discover(root).Manifests, GameBaseline.Version, OfcmApi.ParsedVersion));
        AssertSequence(new[] { "example.good" }, plan.Ordered.Select(m => m.Id));
        foreach (var role in new[] { "icon", "material" })
            AssertTrue(plan.Issues.Any(i => i.ModId == "example." + role &&
                i.Message.Contains(role + "AssetId") && i.Message.Contains("assets/wrong.PREFAB")));
    });
}

static void GearVisualBindings()
{
    WithTempRoot(root =>
    {
        void Assemble(string owner, string partKind = "rodGrip", string path = "Body/Grip",
            string brand = "rods_example", string slot = "1")
        {
            WriteGearPack(root, owner);
            var file = Path.Combine(root, owner, "gear.json");
            var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file))!;
            var content = json["content"]!.AsArray();
            var gear = content[0]!;
            var props = gear["properties"]!;
            props["brandBundle"] = brand;
            props["materialRenderer"] = "Body";
            props["materialSlot"] = slot;
            props["mount." + owner + ".part"] = path;
            gear["componentItemIds"] = new System.Text.Json.Nodes.JsonArray(owner + ".part");
            content.Add(JsonSerializer.SerializeToNode(new
            {
                id = owner + ".partGear", kind = "gear", gearKind = partKind,
                properties = new { modelAssetId = owner + ".model" },
                item = new { id = owner + ".part", systemId = "@part", categoryId = 3,
                    assetIds = new[] { owner + ".model" } }
            }));
            File.WriteAllText(file, json.ToJsonString());
        }

        Assemble("example.valid");
        Assemble("example.wrong", partKind: "reelSpool");
        Assemble("example.invalid", path: "Body/../Grip");
        Assemble("example.brand", brand: "reels_example");
        Assemble("example.slot", slot: "-1");
        var plan = ContentPreflight.Inspect(new DependencyResolver().Resolve(
            ModDiscovery.Discover(root).Manifests, GameBaseline.Version, OfcmApi.ParsedVersion));
        AssertSequence(new[] { "example.valid" }, plan.Ordered.Select(m => m.Id));
        AssertEqual(4, plan.Issues.Count);
        var rod = plan.GearModels.Single(g => g.GearKind == "rod");
        AssertSequence(new[] { "rods", "rods_example" }, rod.RequestBundles);
        AssertEqual(new GearMount("example.valid.part", "Body/Grip"), rod.Mounts.Single());
        AssertEqual("Body", rod.MaterialRenderer);
        AssertEqual(1, rod.MaterialSlot);
        AssertEqual("RodGripAsset", plan.GearModels.Single(g => g.ItemId == rod.Mounts[0].ItemId).Component);

        var folder = Directory.CreateDirectory(Path.Combine(root, "example.override")).FullName;
        File.WriteAllText(Path.Combine(folder, "mod.json"), """
            {"id":"example.override","version":"1.0.0","contentFiles":["override.json"]}
            """);
        File.WriteAllText(Path.Combine(folder, "other.bundle"), "other");
        var asset = new { id = "example.override.model", kind = "asset", sourceBundle = "RODS_EXAMPLE",
            sourceAssetId = rod.SystemId, bundleFile = "other.bundle", assetPath = "other.prefab",
            properties = new { sha256 = new string('a', 64), unityVersion = "2022.3.62f3" } };
        File.WriteAllText(Path.Combine(folder, "override.json"), JsonSerializer.Serialize(new { content = new[] { asset } }));
        var conflict = ContentPreflight.Inspect(new DependencyResolver().Resolve(
            ModDiscovery.Discover(root).Manifests, GameBaseline.Version, OfcmApi.ParsedVersion));
        AssertEqual(2, conflict.Issues.Count(i => i.Stage == "content-conflict" && i.Message.Contains("rods_example|")));
        AssertEqual(0, conflict.GearModels.Count);
    });
}

static void OriginalModelDependencies()
{
    WithTempRoot(root =>
    {
        void Add(string owner, string kind, string original)
        {
            WriteGearPack(root, owner, kind);
            var file = Path.Combine(root, owner, "gear.json");
            var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file))!;
            foreach (var asset in json["content"]!.AsArray().Skip(1))
            {
                var props = asset!["properties"]!;
                props["gameBundle"] = original;
                props["bundleName"] = owner;
                props["cabNames"] = "CAB-" + owner;
            }
            File.WriteAllText(file, json.ToJsonString());
        }
        ContentPreflight Inspect() => ContentPreflight.Inspect(new DependencyResolver().Resolve(
            ModDiscovery.Discover(root).Manifests, GameBaseline.Version, OfcmApi.ParsedVersion));
        Add("example.a", "lure", "lures");
        Add("example.b", "spinnerLure", "lures");
        Add("example.c", "bait", "baits");
        var clean = Inspect();
        AssertEqual(0, clean.Issues.Count);
        AssertEqual(3, clean.GearModels.Count);
        AssertSequence(new[] { "SpinnerLureAsset", "LureAsset" },
            clean.GearModels.Single(g => g.GearKind == "spinnerLure").RequestComponents);
        Add("example.path", "lure", "../lures");
        Add("example.wrong", "lure", "baits");
        ResourcePackage(root, "example.reserved", "reserved", "LURES", "CAB-X");
        var folder = Directory.CreateDirectory(Path.Combine(root, "example.writer")).FullName;
        var file = new { id = "patch", mode = "qdp", path = GameBaseline.BundlePath("lures"), source = "data.qdp",
            baseSha256 = "b3e674e81a6b2b8f0eece548889657cd94251b1a9de74db4abe704ac08e1012f",
            targetSha256 = new string('b', 64), required = true, backup = true };
        File.WriteAllText(Path.Combine(folder, "data.qdp"), "fixture");
        WriteManifest(folder, JsonSerializer.Serialize(new { id = "example.writer", version = "1.0.0",
            client = new { runtime = "none", native = new { files = new[] { file } } } }));
        var conflict = Inspect();
        AssertSequence(new[] { "example.c" }, conflict.Ordered.Select(m => m.Id));
        AssertEqual(3, conflict.Issues.Count(i => i.Stage == "native-conflict" && i.Message.Contains("example.writer")));
        AssertTrue(conflict.Issues.Any(i => i.Message.Contains("Unknown gameBundle")));
        AssertTrue(conflict.Issues.Any(i => i.Message.Contains("reserved original")));
        var original = Path.Combine(root, GameBaseline.BundlePath("baits"));
        Directory.CreateDirectory(Path.GetDirectoryName(original)!);
        File.WriteAllText(original, "modified");
        try { using var stream = GameBaseline.OpenOriginalBundle(root, "baits"); }
        catch (InvalidDataException) { return; }
        throw new Exception("Modified original bundle accepted.");
    });
}

static void GearModelConflicts()
{
    WithTempRoot(root =>
    {
        WriteGearPack(root, "example.good");
        WriteGearPack(root, "example.kind", modelKind: "ItemIcon");
        WriteGearPack(root, "example.missing", binding: "example.missing.other");
        WriteGearPack(root, "example.unsupported", kind: "unknown");
        WriteGearPack(root, "example.rod", systemId: "existing_rod");
        var folder = Directory.CreateDirectory(Path.Combine(root, "example.override")).FullName;
        File.WriteAllText(Path.Combine(folder, "mod.json"), """
            {"id":"example.override","version":"1.0.0","contentFiles":["override.json"]}
            """);
        File.WriteAllText(Path.Combine(folder, "other.bundle"), "override");
        File.WriteAllText(Path.Combine(folder, "override.json"), """
            {"content":[{"id":"example.override.model","kind":"asset","assetKind":"ItemModel",
            "sourceBundle":"RODS","sourceAssetId":"EXISTING_ROD","bundleFile":"other.bundle","assetPath":"other.prefab",
            "properties":{"sha256":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","unityVersion":"2022.3.62f3"}}]}
            """);
        var plan = ContentPreflight.Inspect(new DependencyResolver().Resolve(
            ModDiscovery.Discover(root).Manifests, GameBaseline.Version, OfcmApi.ParsedVersion));
        AssertSequence(new[] { "example.good" }, plan.Ordered.Select(m => m.Id));
        AssertEqual("example.good.gear", plan.GearModels.Single().GearId);
        AssertEqual(2, plan.Issues.Count(i => i.Stage == "content-conflict" && i.Message.Contains("rods|existing_rod")));
        foreach (var field in new[] { "ItemModel", "item.assetIds", "gearKind" })
            AssertTrue(plan.Issues.Any(i => i.Message.Contains(field)));
    });
}

static void WriteFishPack(string mods, string owner, string key, string role = "family")
{
    var folder = Directory.CreateDirectory(Path.Combine(mods, owner)).FullName;
    File.WriteAllText(Path.Combine(folder, "models.bundle"), "fixture");
    File.WriteAllText(Path.Combine(folder, "mod.json"), JsonSerializer.Serialize(new
    {
        id = owner, version = "1.0.0", client = new { runtime = "declarative", contentFiles = new[] { "fish.json" } }
    }));
    object Asset(string id, string route) => new
    {
        id = $"{owner}.{id}", kind = "asset", assetKind = "FishModel", assetPath = $"assets/{id}.prefab",
        bundleFile = "models.bundle",
        properties = new { fishRole = route, sha256 = Sha256Hex(Path.Combine(folder, "models.bundle")), unityVersion = "2022.3.62f3" }
    };
    var content = new object[]
    {
        new { id = $"{owner}.fish", kind = "fish", fishKey = key, mapKeys = new[] { "lake" },
            modelAssetIds = new[] { $"{owner}.model", $"{owner}.family" } },
        Asset("family", role), Asset("model", "model"),
        new { id = $"{owner}.lake", kind = "map", sceneName = owner + "_scene", mapKey = owner + "_lake",
            data = new { fishRoster = new object[] { key, new { fishKey = "@other", weight = 3 } } } }
    };
    File.WriteAllText(Path.Combine(folder, "fish.json"), JsonSerializer.Serialize(new { content }));
}

static void MapFishRosterAliases()
{
    WithTempRoot(root =>
    {
        var path = Directory.CreateDirectory(Path.Combine(root, "example.alpha")).FullName;
        File.WriteAllText(Path.Combine(path, "mod.json"), """
            {"id":"example.alpha","version":"1.0.0","client":{"contentFiles":["lake.json"]}}
            """);
        File.WriteAllText(Path.Combine(path, "lake.json"), """
            {"content":[{"id":"example.alpha.lake","kind":"map","sceneName":"lake","mapKey":"lake",
              "data":{"fishRoster":[
                {"fishKey":7,"id":"ignored"},
                {"fish_key":" @silver ","systemId":"other","weight":0.25,"habitat":"shore"},
                {"fishKey":" ","systemId":"bream","id":"ignored"},
                {"fishKey":null,"fish_key":" ","id":"perch","weight":4},{"fishKey":"carp","fish_key":"ignored"},"eel"]}}]}
            """);
        using var host = new OfcmHost(new OfcmHostOptions(root));
        AssertTrue(!host.Load().HasIssues);
        var map = host.Content.Maps.Single();
        AssertSequence(new[] { "ofcm_63321a3533541def_silver", "bream", "perch", "carp", "eel" },
            map.FishRoster.Select(row => row.FishKey));
        AssertEqual(0.25, map.FishRoster[0].Weight);
        AssertEqual(4.0, map.FishRoster[2].Weight);
        using var data = JsonDocument.Parse(map.DataJson);
        var row = data.RootElement.GetProperty("fishRoster")[1];
        AssertEqual("shore", row.GetProperty("habitat").GetString());
        AssertEqual(map.FishRoster[0].FishKey, row.GetProperty("fishKey").GetString());
    });
}

static void MapFishProviders()
{
    WithTempRoot(root =>
    {
        void Pack(string owner, object entry, params string[] dependencies)
        {
            var path = Directory.CreateDirectory(Path.Combine(root, owner)).FullName;
            File.WriteAllText(Path.Combine(path, "mod.json"), JsonSerializer.Serialize(new {
                id = owner, version = "1.0.0", dependencies,
                client = new { runtime = "declarative", contentFiles = new[] { "entries.json" } } }));
            File.WriteAllText(Path.Combine(path, "entries.json"), JsonSerializer.Serialize(new { content = new[] { entry } }));
        }
        void Source(bool expose) => Pack("example.alpha", new { id = "example.alpha.fish", kind = "fish",
            fishKey = "@silver", properties = new { exportFish = expose ? "true" : "false" },
            mapKeys = expose ? Array.Empty<string>() : new[] { "private" } });
        void Target(string key, params string[] deps) => Pack("example.lake", new {
            id = "example.lake.map", kind = "map", sceneName = "lake", mapKey = "lake",
            data = new { fishRoster = new[] { new { fishKey = key, providerModId = "example.alpha", weight = 0.25 } } }
        }, deps);
        Source(true);
        Target("@silver", "example.alpha");
        using (var host = new OfcmHost(new OfcmHostOptions(root)))
        {
            var result = host.Load();
            if (result.Issues.Count != 0) throw new Exception(string.Join(" | ", result.Issues));
            var row = host.Content.Maps.Single().FishRoster.Single();
            AssertEqual("ofcm_63321a3533541def_silver", row.FishKey);
            AssertEqual("example.alpha", row.ProviderModId);
            AssertEqual(0.25, row.Weight);
        }
        void Reject(string reason)
        {
            using var host = new OfcmHost(new OfcmHostOptions(root));
            var result = host.Load();
            AssertTrue(result.Issues.Any(i => i.Message.Contains(reason)));
            AssertEqual(0, host.Content.Maps.Count);
            AssertEqual(1, host.Content.Fish.Count);
        }
        Pack("example.lake", new { id = "example.lake.map", kind = "map", sceneName = "lake", mapKey = "lake",
            data = new { fishRoster = new[] { new { id = "@silver", providerModId = "example.alpha" } } } }, "example.alpha");
        Reject("requires a providerModId and fishKey");
        Target("@silver");
        Reject("direct dependency");
        Target("@missing", "example.alpha");
        Reject("not exported");
        Source(false);
        Target("@silver", "example.alpha");
        Reject("not exported");
    });
}

static void StandaloneFish()
{
    WithTempRoot(root =>
    {
        WriteFishPack(root, "example.alpha", "@silver");
        WriteFishPack(root, "example.beta", "@silver");
        using var host = new OfcmHost(new OfcmHostOptions(root));
        var result = host.Load();
        if (result.Issues.Count != 0) throw new Exception(string.Join(" | ", result.Issues));
        var routes = FishModelRoutes.Build(host.Content.Fish, host.Content.Assets);
        AssertEqual(4, routes.Select(r => r.RequestId).Distinct().Count());
        const string key = "ofcm_63321a3533541def_silver";
        AssertEqual("example.alpha.family", routes.Single(r => r.RequestId == key && r.Family).AssetId);
        AssertEqual("example.alpha.model", routes.Single(r => r.RequestId == key + "_m" && !r.Family).AssetId);
        var roster = host.Content.Maps.Single(m => m.Id == "example.alpha.lake").FishRoster;
        AssertEqual(key, roster[0].FishKey);
        AssertEqual("ofcm_63321a3533541def_other", roster[1].FishKey);
        AssertEqual(3.0, roster[1].Weight);
        var plan = NativeClientPatchService.Plan(root, root, GameBaseline.Version, OfcmApi.ParsedVersion);
        AssertTrue(!plan.HasBlockingIssues && plan.Files.Count == 0);
    });
}

static void FishPrefabOwnership()
{
    WithTempRoot(root =>
    {
        WriteFishPack(root, "example.source", "@silver");
        ResourcePackage(root, "example.shared", "other", "shared", "CAB-shared");
        void Consumer(string assetId) => ResourcePackage(root, "example.lake", "lake", "lake", "CAB-lake",
            new object[] { new { id = "example.lake.fish", kind = "fish", fishKey = "@perch",
                mapKeys = new[] { "lake" }, modelAssetIds = new[] { assetId } } }, "example.source", "example.shared");
        ContentPreflight Inspect() => ContentPreflight.Inspect(new DependencyResolver().Resolve(
            ModDiscovery.Discover(root).Manifests, GameBaseline.Version, OfcmApi.ParsedVersion));

        foreach (var id in new[] { "example.source.family", "example.source.model" })
        {
            Consumer(id);
            var plan = Inspect();
            AssertTrue(plan.Issues.Any(i => i.ModId == "example.lake" && i.Message.Contains(id)));
            AssertEqual("example.source.fish", plan.Fish.Single().ContentId);
            AssertTrue(!plan.Ordered.Any(m => m.Id == "example.lake"));
        }
        Consumer("example.shared.model");
        AssertEqual(0, Inspect().Issues.Count);
        using var host = new OfcmHost(new OfcmHostOptions(root));
        AssertEqual(0, host.Load().Issues.Count);
        AssertEqual(2, host.Content.Fish.Count);
    });
}

static void FishModelConflicts()
{
    WithTempRoot(root =>
    {
        WriteFishPack(root, "example.alpha", "silver");
        WriteFishPack(root, "example.beta", "silver_m");
        var plan = NativeClientPatchService.Plan(root, root, GameBaseline.Version, OfcmApi.ParsedVersion);
        AssertEqual(2, plan.Issues.Count(i => i.Stage == "content-conflict" && i.Message.Contains("silver_m")));
        ModControlFile.SetEnabled(root, "example.beta", false);
        WriteFishPack(root, "example.alpha", "silver", "model");
        plan = NativeClientPatchService.Plan(root, root, GameBaseline.Version, OfcmApi.ParsedVersion);
        AssertTrue(plan.HasBlockingIssues && plan.Issues.Any(i => i.Message.Contains("silver_m")));
        WriteFishPack(root, "example.alpha", "@invalid/key");
        plan = NativeClientPatchService.Plan(root, root, GameBaseline.Version, OfcmApi.ParsedVersion);
        AssertTrue(plan.HasBlockingIssues);
    });
}

static void StaleBindings()
{
    WithTempRoot(root =>
    {
        var old = new ItemContentDefinition("example.a.first", "old", "Old", 1);
        var active = new ItemContentDefinition("example.b.next", "new", "New", 1);
        var catalog = new Dictionary<string, int>();
        var first = ItemNumericIdAllocator.Allocate(root, new[] { old }, Array.Empty<int>(), catalog);
        ItemNumericIdAllocator.Commit(root, first.State);
        var stale = ItemNumericIdAllocator.Allocate(root, new[] { old }, Array.Empty<int>(), catalog);
        catalog["new"] = first.BySystemId["old"];
        var fresh = ItemNumericIdAllocator.Allocate(root, new[] { active }, Array.Empty<int>(), catalog);
        AssertEqual(active.Id, fresh.State.Items.Single().ContentId);
        ItemNumericIdAllocator.Commit(root, fresh.State);
        try { ItemNumericIdAllocator.Commit(root, stale.State); }
        catch (IOException)
        {
            var back = ItemNumericIdAllocator.Allocate(root, new[] { old, active }, Array.Empty<int>(), catalog);
            AssertTrue(back.BySystemId["old"] != back.BySystemId["new"]);
            return;
        }
        throw new Exception("Stale binding writer accepted.");
    });
}

static void ClientGameSymbolsProfileMapping()
{
    var expected25696 = new Dictionary<string, string>
    {
        ["ggpihadkneh"] = "JIIIIJIJJJJIJIJJJJJIJJIIJIIIJJJIJIJIIIIJJJIJIJI",
        ["jjpjbijlcgl"] = "IJIJIIIJJJJIJJIJIIIIJJJJIIIIIIIJJJIIIJIJJIIIIJI",
        ["nnfmkefpbdi"] = "JJIJJIJIJIIIJIIIJJJJJJIIJJJIIJIIJJJJJJIJJJJIIII",
        ["chjdjiohcbo"] = "IJJJJJJIJJIJJJIJIJIJIIJIIIJJIIIIIJJJIJIJIJIJJII",
        ["kdnajnloahj"] = "IIJJIJJJJJIIIIIJJJJIIIIJIIIJJJIIIJIJJJIIJJJJIJJ",
        ["pgohfpicjjd"] = "JIIJIIIIIIIIIIIJJJIIIIJJJJJIIJIJJIIJJIIJIIIJJJJ",
        ["lcoiijaoppd"] = "IJJIJJJIJIJJJJJJJJJIIJIJIJIIJJIIJIJJJJIIJJIJJIJ",
        ["jjflnmdjdeh"] = "IJJIJJJJIJIJIJIJIJJIIIJJJJJIJJJJIJJIJIIIIIJIIJI",
        ["nnpnjehminp"] = "JIIJJJIJJJIJIJIIIJJIIIIJJJJJJIIIJJJIIJIJIIIIJIJ",
        ["ehjeienekge"] = "JJIIIJIJJJJIJIIIIJIIJIIJJIIIJJIJJJJJJIJIIJIIIJI",
        ["gegnmcbngjg"] = "JIIJIIIIIJJIJIJJIJJIJJJJIIJIJIIJJIJJIJJJJIJIIIJ",
        ["dhjnaahddhd"] = "IJJJIIJJJJIJIIJIJIJIIIJJIJIJIIJJIJIJJIIJJJJIIII",
        ["clllmakjgcg"] = "IJIJIJJJIJJIJIIIIJJJIJIIJIJJIIJIIIJIIJIJJJJJIII",
        ["khlnaplhjbe"] = "JIJIIIIIJIJJIIJJJIIIJIJJJJIJIIIJIJIIIIJIIIJJJIJ",
        ["donpgkimldc"] = "IIIJJIJIJJIIIJIIIJIIJJJIJIIIJIIIIJIIIIJIJIJJIII",
        ["abnpfjldhld"] = "JIJIJJJJIJJIIJJIJIIIIIIIJJJIIIJIIJIJIIIJIIJIIJJ",
        ["nnfagicdine"] = "IIJJJIIJIJJJJJJIIIJJJJIJJIJJJJIJJIIJIIJIJJJIJJI",
        ["npjbloigmen"] = "IJJJIJJJJIIJIJJIIJJJIIJIIIJIJJJJJJIJIJIIIJIJIIJ",
        ["chfafilgifj"] = "JIJIIJIIIIJJIJJJJJJJIIIJJIJIIJJJIIJJIJJIIJIJJIJ",
        ["iofbjlaadfg"] = "IJIJJIIJIJJIJIJJIJIJIIJJJIJIJJJJJJIJIJJIJJIIIJJ",
    };
    foreach (var (canonical, mapped25696) in expected25696)
    {
        AssertEqual(canonical, OfcmGameSymbols.MapCore(false, canonical));
        AssertEqual(mapped25696, OfcmGameSymbols.MapCore(true, canonical));
    }
    // Intentionally unmapped on 4.0.25696: legacy generic by-id method is skipped explicitly on that profile.
    AssertEqual("gccllnckgck", OfcmGameSymbols.MapCore(true, "gccllnckgck"));
    AssertEqual("systemId", OfcmGameSymbols.MapCore(true, "systemId"));
    AssertEqual("Value", OfcmGameSymbols.MapCore(true, "Value"));

    // 25696-mapped paths exercised against representative member shapes (reflection lookup by mapped name).
    var meta = new FakeAssetMeta();
    var metaName = OfcmGameSymbols.MapCore(true, "mnaoppceedb");
    var metaProp = meta.GetType().GetProperty(metaName, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
    AssertTrue(metaProp is not null);
    AssertEqual("asset-by-meta-id", metaProp!.GetValue(meta) as string);

    var fishStatic = typeof(FakeFishCollection).GetProperty(OfcmGameSymbols.MapCore(true, "ehjeienekge"), System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
    AssertTrue(fishStatic is not null);
    AssertTrue(ReferenceEquals(fishStatic!.GetValue(null), FakeFishCollection.Instance));

    var widget = new FakePreviewWidget();
    var keyProp = widget.GetType().GetProperty(OfcmGameSymbols.MapCore(true, "gegnmcbngjg"), System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
    var texProp = widget.GetType().GetProperty(OfcmGameSymbols.MapCore(true, "dhjnaahddhd"), System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
    AssertTrue(keyProp is not null && texProp is not null);
    AssertEqual("UI/textures/Maps/preview.png", keyProp!.GetValue(widget) as string);

    // Chat factory lookup mirrors BepInExChatCommandBridge: filter by mapped method name + exact (level, string, time) overload.
    var lvlType = typeof(FakeChatLevel);
    var timeType = typeof(FakeChatTime);
    AssertEqual("2", ((int)Enum.Parse(lvlType, OfcmGameSymbols.MapCore(true, "nnfagicdine"))).ToString());
    AssertEqual("0", ((int)Enum.Parse(timeType, OfcmGameSymbols.MapCore(true, "npjbloigmen"))).ToString());
    var factory = typeof(FakeChatMessage).GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
        .Where(m => m.Name == OfcmGameSymbols.MapCore(true, "abnpfjldhld"))
        .Where(m => { var p = m.GetParameters(); return p.Length == 3 && p[0].ParameterType == lvlType && p[1].ParameterType == typeof(string) && p[2].ParameterType == timeType; })
        .ToArray();
    AssertEqual(1, factory.Length);
}

static void ClientTokenCaptureMethodMatching()
{
    var rpcType = typeof(FakeTokenRpc);
    var methods = rpcType.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);

    // 25034 branch: only canonical name "dcekhfpjehi" with >=3 params and param[2] == string.
    var dce = typeof(FakeTokenRpc25034).GetMethod("dcekhfpjehi")!;
    AssertTrue(OfcmGameSymbols.IsTokenCaptureMethod(typeof(FakeTokenRpc25034), dce, profile25696Override: false));
    AssertTrue(!OfcmGameSymbols.IsTokenCaptureMethod(typeof(FakeTokenRpc25034), dce, profile25696Override: true));
    var nonTarget = methods.First(m => m.Name.StartsWith("IJIIJJJ"));
    AssertTrue(!OfcmGameSymbols.IsTokenCaptureMethod(rpcType, nonTarget, profile25696Override: false));

    // 25696 branch: exact verified names + signature match exactly the 2 real overloads.
    var matched25696 = methods.Where(m => OfcmGameSymbols.IsTokenCaptureMethod(rpcType, m, profile25696Override: true)).ToList();
    AssertEqual(OfcmGameSymbols.TokenCaptureMethodNames25696.Count(), matched25696.Count);
    AssertEqual(2, matched25696.Count);
    foreach (var m in matched25696) AssertTrue(m.GetParameters().Length == 6 && m.GetParameters()[2].ParameterType == typeof(string));

    // Non-static and wrong 3rd-parameter methods rejected under both profiles.
    var instanceMethod = typeof(FakeTokenRpc25034).GetMethod("InstanceHelper")!;
    AssertTrue(!OfcmGameSymbols.IsTokenCaptureMethod(typeof(FakeTokenRpc25034), instanceMethod, profile25696Override: false));
}

static void ClientSymbolProfileNegativeNotCached()
{
    // Pure resolver: a negative lookup now does not prevent a later positive lookup.
    var calls = 0;
    bool Probe() { calls++; return calls > 1; }
    AssertTrue(!OfcmGameSymbols.ResolveProfile25696(Probe));
    AssertTrue(OfcmGameSymbols.ResolveProfile25696(Probe));
    AssertEqual(2, calls);

    // Full property path: initial Is25696Profile==false must not be permanently cached by Lazy<bool>.
    AssertTrue(!OfcmGameSymbols.Is25696Profile);
    var asmName = new System.Reflection.AssemblyName("FakeCatalogAssemblyForProfileProbe");
    var ab = System.Reflection.Emit.AssemblyBuilder.DefineDynamicAssembly(asmName, System.Reflection.Emit.AssemblyBuilderAccess.Run);
    var mb = ab.DefineDynamicModule("Main");
    mb.DefineType("JIIIIJIJJJJIJIJJJJJIJJIIJIIIJJJIJIJIIIIJJJIJIJI", System.Reflection.TypeAttributes.Public).CreateType();
    AssertTrue(OfcmGameSymbols.Is25696Profile);
}

static void ProtectedBaselines()
{
    WithTempRoot(root =>
    {
        var dll = Path.Combine(root, GameBaseline.AssemblyName);
        File.WriteAllText(dll, "fixture");
        var rejected = false;
        try { using var stream = GameBaseline.OpenVerified(root, GameBaseline.Version); }
        catch (InvalidDataException) { rejected = true; }
        AssertTrue(rejected);
        foreach (var path in new[] { "GameAssembly.dll", "./GAMEASSEMBLY.DLL.", "other.dll",
                     "rf4_x64_Data/Data/fishes", "rf4_x64_Data/Data/lures", "rf4_x64_Data/Data/baits" })
        {
            File.WriteAllText(Path.Combine(root, "mod.json"), $$"""
                { "id":"example.owner","version":"1.0.0","client":{"runtime":"none","native":{
                  "files":[{"id":"data","path":"{{path}}","source":"data.qdp","mode":"qdp",
                  "baseSha256":"{{new string('a', 64)}}","targetSha256":"{{new string('b', 64)}}"}]
                } } }
                """);
            try { ManifestLoader.LoadFromFile(Path.Combine(root, "mod.json")); }
            catch (ManifestException error) when (error.Message.Contains("Protected") || error.Message.Contains("original")) { continue; }
            throw new Exception($"Unprotected target {path}");
        }
    });
}

static void SharedBundles()
{
    WithTempRoot(root =>
    {
        var mods = Path.Combine(root, "mods");
        var target = Path.Combine(root, "example.bin");
        File.WriteAllText(target, "unchanged");
        var sha = Sha256Hex(target);
        void Add(string id, string hash, string? merge, string mode = "qdp")
        {
            var owner = Directory.CreateDirectory(Path.Combine(mods, id)).FullName;
            File.WriteAllText(Path.Combine(owner, "data.qdp"), "invalid");
            var file = new { id = "data", path = "example.bin", source = "data.qdp", mode,
                baseSha256 = hash, targetSha256 = new string('b', 64), merge };
            File.WriteAllText(Path.Combine(owner, "mod.json"), JsonSerializer.Serialize(new
            {
                id, version = "1.0.0", client = new { runtime = "none", native = new { files = new[] { file } } }
            }));
        }
        NativeClientPatchPlan Plan() => NativeClientPatchService.Plan(mods, root, GameBaseline.Version, OfcmApi.ParsedVersion);
        Add("example.b", sha, NativeClientFile.Additive);
        Add("example.a", sha, null);
        AssertTrue(Plan().HasBlockingIssues);
        Add("example.a", new string('a', 64), NativeClientFile.Additive);
        AssertTrue(Plan().HasBlockingIssues);
        Add("example.a", sha, NativeClientFile.Additive, "copy");
        AssertTrue(Plan().HasBlockingIssues);
        Add("example.a", sha, NativeClientFile.Additive);
        var plan = Plan();
        AssertTrue(!plan.HasBlockingIssues && plan.HasSharedTargets);
        AssertTrue(!NativeClientPatchService.Apply(plan, root).Ok);
        AssertTrue(!NativeClientPatchService.Reconcile(plan, root).Ok);
        try { using var session = NativeBundleMergeService.Prepare(plan, root, "unused", "unused"); }
        catch (EndOfStreamException)
        {
            AssertEqual("unchanged", File.ReadAllText(target));
            AssertTrue(!File.Exists(Path.Combine(root, ".ofcm/native/state.json")));
            return;
        }
        throw new Exception("Unverified inputs were accepted.");
    });
}

static void ReserveItemIds()
{
    WithTempRoot(root =>
    {
        var a = new ItemContentDefinition("example.a.first", "rod", "A", 1);
        var b = new ItemContentDefinition("example.b.next", "other", "B", 1);
        var catalog = new Dictionary<string, int> { ["other"] = 1 };
        var first = ItemNumericIdAllocator.Allocate(root, new[] { a, b }, Array.Empty<int>(), catalog);
        AssertEqual(2, first.BySystemId["rod"]);
        AssertEqual(1, first.BySystemId["other"]);
        ItemNumericIdAllocator.Commit(root, first.State);
        var replacement = new ItemContentDefinition("example.c.new", "rod", "C", 1);
        var next = ItemNumericIdAllocator.Allocate(root, new[] { replacement }, new[] { int.MaxValue }, new Dictionary<string, int>());
        AssertEqual(3, next.BySystemId["rod"]);
        ItemNumericIdAllocator.Commit(root, next.State);
        var back = ItemNumericIdAllocator.Allocate(root, new[] { a }, Array.Empty<int>(), new Dictionary<string, int>());
        AssertEqual(2, back.BySystemId["rod"]);
        try { ItemNumericIdAllocator.Allocate(root, new[] { a, replacement }, Array.Empty<int>(), catalog); }
        catch (InvalidDataException) { return; }
        throw new Exception("Duplicate global systemId accepted.");
    });
}

static void TypedContentPackLoads()
{
    WithTempRoot(root =>
    {
        var mods = Path.Combine(root, "Mods");
        var mod = Path.Combine(mods, "example.typed");
        Directory.CreateDirectory(Path.Combine(mod, "content"));
        File.WriteAllText(Path.Combine(mod, "content", "pack.json"), """
        {
          "content": [
            {
              "id": "example.typed.sample_item",
              "kind": "item",
              "systemId": "ofcm_sample_item",
              "displayName": "OFCM Sample Item",
              "categoryId": 2,
              "configType": "jjpjbijlcgl",
              "configFields": { "kmgbnidogek": "7" },
              "serverAttributes": { "hgaijieklek": 21248, "obifdihmcfn": 100 },
              "templateSystemId": "bob_25001"
            },
            {
              "id": "example.typed.sample_rod",
              "kind": "gear",
              "gearKind": "rod",
              "displayName": "OFCM Sample Rod",
              "item": {
                "id": "example.typed.sample_rod_item",
                "systemId": "ofcm_sample_rod",
                "displayName": "OFCM Sample Rod",
                "categoryId": 3,
                "configType": "ladpmfbekhn",
                "configFields": { "kngaaefkpka": "12.5" }
              }
            },
            {
              "id": "example.typed.sample_map",
              "kind": "map",
              "mapKey": "ofcm_test_lake",
              "displayName": "OFCM Test Lake",
              "sceneName": "ofcm_test_lake",
              "assetBundleFile": "assets/test-lake.bundle",
              "sceneAssetPath": "Assets/OFCM/TestLake.unity",
              "properties": {
                "sha256": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
                "unityVersion": "2022.3.62f3"
              },
              "data": {
                "fishRoster": [
                  { "fishKey": "mahi_mahi", "weight": 12 }
                ],
                "pointsOfInterest": [
                  {
                    "id": "dock",
                    "kind": "spawn",
                    "position": [12.5, 1.0, -8.25]
                  }
                ]
              }
            },
            {
              "id": "example.typed.sample_bundle",
              "kind": "asset",
              "assetKind": "AssetBundle",
              "bundleFile": "assets/test-lake.bundle",
              "assetPath": "Assets/OFCM/TestLake.unity",
              "properties": {
                "sha256": "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
                "unityVersion": "2022.3.62f3"
              }
            },
            {
              "id": "example.typed.fish_model",
              "kind": "asset",
              "assetKind": "FishModel",
              "bundleFile": "assets/fishes.bundle",
              "assetPath": "mahi_mahi",
              "sourceBundle": "fishes",
              "sourceAssetId": "mahi_mahi",
              "properties": {
                "sha256": "cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc",
                "unityVersion": "2022.3.62f3"
              }
            },
            {
              "id": "example.typed.mahi_mahi",
              "kind": "fish",
              "fishKey": "mahi_mahi",
              "displayName": "Mahi Mahi",
              "mapKeys": ["level_local_example"],
              "weight": 12,
              "minWeightG": 1000,
              "maxWeightG": 200000,
              "trophyWeightG": 140000,
              "trophyLineG": 140000,
              "superTrophyLineG": 200000,
              "rarity": 2,
              "lengthK": 0.036,
              "lengthP": 0.34,
              "modelAssetIds": ["example.typed.fish_model"],
              "baits": ["pilkerlures_2658"]
            }
          ]
        }
        """);
        Directory.CreateDirectory(Path.Combine(mod, "assets"));
        File.WriteAllText(Path.Combine(mod, "assets", "test-lake.bundle"), "test-lake");
        File.WriteAllText(Path.Combine(mod, "assets", "fishes.bundle"), "fish-models");
        File.WriteAllText(Path.Combine(mod, "mod.json"), """
        {
          "id": "example.typed",
          "version": "1.0.0",
          "apiVersion": "0.8.0",
          "gameVersion": "4.0.25034",
          "contentFiles": ["content/pack.json"]
        }
        """);

        using var host = new OfcmHost(new OfcmHostOptions(mods));
        var result = host.Load();
        AssertEqual(0, result.Issues.Count);
        AssertEqual(2, host.Content.Items.Count);
        AssertEqual(1, host.Content.Gears.Count);
        AssertEqual(1, host.Content.Maps.Count);
        AssertEqual(2, host.Content.Assets.Count);
        AssertEqual(1, host.Content.Fish.Count);
        AssertEqual("ofcm_sample_item", host.Content.Items[0].SystemId);
        AssertEqual("rod", host.Content.Gears[0].GearKind);
        AssertEqual("ofcm_test_lake", host.Content.Maps[0].MapKey);
        AssertEqual(1, host.Content.Maps[0].FishRoster.Count);
        AssertEqual("mahi_mahi", host.Content.Maps[0].FishRoster[0].FishKey);
        AssertEqual("fishes", host.Content.Assets.Single(asset => asset.Kind == AssetContentKind.FishModel).SourceBundle);
        AssertEqual("level_local_example", host.Content.Fish[0].MapKeys.Single());

        var manifest = host.CreateContentManifest();
        var manifestAgain = host.CreateContentManifest();
        AssertEqual(64, manifest.Sha256.Length);
        AssertEqual(64, manifest.Mods.Single().ContentHash.Length);
        AssertSequence(new[] { "client" }, manifest.Mods.Single().Sides);
        AssertEqual(manifest.Sha256, manifestAgain.Sha256);
        AssertEqual(7, manifest.Content.Count);
        var sampleMap = manifest.Content.Single(entry => entry.Id == "example.typed.sample_map");
        AssertTrue(sampleMap.DataJson.Contains("pointsOfInterest", StringComparison.Ordinal));
        AssertTrue(sampleMap.DataJson.Contains("dock", StringComparison.Ordinal));
        AssertEqual(1, manifest.Mods.Count);
        AssertEqual("example.typed", manifest.Mods[0].Id);
        AssertEqual(2, manifest.Items.Count);
        AssertTrue(manifest.Items.All(item => item.NumericId == 0));
        AssertEqual("bob_25001", manifest.Items.Single(item => item.SystemId == "ofcm_sample_item").TemplateSystemId);
        AssertTrue(manifest.Items.Single(item => item.SystemId == "ofcm_sample_item")
            .ServerAttributesJson.Contains("hgaijieklek", StringComparison.Ordinal));
        AssertTrue(manifest.Capabilities.Contains("content.items"));
        AssertTrue(manifest.Capabilities.Contains("content.gears"));
        AssertTrue(manifest.Capabilities.Contains("content.maps"));
        AssertTrue(manifest.Capabilities.Contains("content.assets"));
        AssertTrue(manifest.Capabilities.Contains("content.fish"));
    });
}

static void ChatCommandsExecute()
{
    WithTempRoot(root =>
    {
        using var host = new OfcmHost(new OfcmHostOptions(root));
        host.Load();

        using var registration = host.Chat.Register(
            "greet",
            context => ChatCommandResult.HandledLocal($"Hello {context.Arguments[0]}"),
            description: "Test command",
            aliases: new[] { "hi" },
            usage: "!greet <name>");

        AssertTrue(host.TryExecuteChatCommand("!greet OFCM", out var context, out var result));
        AssertEqual("greet", context!.CommandName);
        AssertSequence(new[] { "OFCM" }, context.Arguments);
        AssertEqual("Hello OFCM", result!.Response);
        AssertTrue(result.SuppressMessage);

        AssertTrue(host.TryExecuteChatCommand("/hi Alias", out context, out result));
        AssertEqual("hi", context!.CommandName);
        AssertEqual("Hello Alias", result!.Response);

        AssertTrue(!host.TryExecuteChatCommand("ordinary chat", out _, out _));
        AssertTrue(!host.TryExecuteChatCommand("!missing", out _, out _));
    });
}

static void ProviderManifestRules()
{
    WithTempRoot(root =>
    {
        ModManifest Read(object provider, string field = "", object? value = null)
        {
            var client = new Dictionary<string, object?>
            {
                ["runtime"] = "declarative", ["contentProvider"] = provider, ["contentFiles"] = new[] { "items.json" }
            };
            if (field.Length > 0) client[field] = value;
            WriteManifest(root, JsonSerializer.Serialize(new
            {
                id = "example.pack", version = "1.0.0",
                dependencies = new[] { provider as string ?? "example.factory" }, client
            }));
            return ManifestLoader.LoadFromDirectory(root);
        }

        foreach (var attempt in new Func<ModManifest>[]
        {
            () => Read("example.pack"), () => Read(123), () => Read("example.factory", "contentFiles", Array.Empty<string>()),
            () => Read("example.factory", "enabled", false),
            () => Read("example.factory", "entry", "other.dll"),
            () => Read("example.factory", "nativeEntry", "other.dll")
        })
        {
            try { attempt(); }
            catch (ManifestException) { continue; }
            throw new Exception("Invalid content provider accepted.");
        }

        var pack = Read("example.factory", "runtime", "auto");
        AssertEqual(ModRuntimeKinds.Declarative, pack.Runtime);
        var result = new DependencyResolver().Resolve(
            new[] { Manifest("example.factory"), pack, Manifest("example.unrelated") },
            "4.0.25034", OfcmApi.ParsedVersion);
        AssertTrue(result.Issues.Any(i => i.ModId == pack.Id && i.Message.Contains("managed client")));
        AssertSequence(new[] { "example.factory", "example.unrelated" }, result.Ordered.Select(m => m.Id));
    });
}

static void ContentProviders()
{
    const string provider = "example.provider";
    var root = Path.Combine(AppContext.BaseDirectory, "provider-fixture");
    var dir = Path.Combine(root, provider);
    File.WriteAllText(Path.Combine(dir, "mod.json"), """
        { "id": "example.provider", "version": "1.0.0", "apiVersion":"0.8.0",
          "client": {"runtime":"managed", "entry":"provider.dll", "entryType":"PackFactory"} }
        """);
    void Pack(string key, bool dependency = true)
    {
        var id = "example." + key;
        var folder = Directory.CreateDirectory(Path.Combine(root, id)).FullName;
        File.WriteAllText(Path.Combine(folder, "mod.json"), JsonSerializer.Serialize(new
        {
            id, version = "1.0.0", apiVersion = "0.8.0",
            dependencies = dependency ? new[] { provider } : Array.Empty<string>(),
            client = new { runtime = "declarative", contentProvider = provider, contentFiles = new[] { "items.json" } }
        }));
        File.WriteAllText(Path.Combine(folder, "items.json"), JsonSerializer.Serialize(new
        {
            content = new[] { new { id = id + ".sample", kind = "sample" } }
        }));
    }
    Pack("first");
    Pack("second");
    Pack("invalid");
    Pack("undeclared", false);
    Pack("null");
    Pack("self");
    Pack("reuse");
    Pack("retry");
    using var host = new OfcmHost(new OfcmHostOptions(root));
    var result = host.Load();
    AssertEqual(3, result.LoadedMods.Count);
    AssertEqual(6, result.Issues.Count);
    foreach (var reason in new[] { "invalid pack", "direct dependency", "no controller" })
        AssertEqual(true, result.Issues.Any(issue => issue.Message.Contains(reason)));
    AssertEqual(3, result.Issues.Count(issue => issue.Message.Contains("fresh mod instance")));
    AssertEqual(2, host.Content.All.Count);
    AssertTrue(host.TryExecuteChatCommand("!replay", out _, out var replay));
    AssertEqual("blocked", replay?.Response);
    AssertTrue(host.TryExecuteChatCommand("!late", out _, out var late));
    AssertEqual("disposed", late?.Response);
    AssertTrue(!host.Content.TryGet("example.invalid.late", out _));
    foreach (var key in new[] { "first", "second" })
    {
        AssertEqual(true, host.TryExecuteChatCommand("!" + key, out _, out var answer));
        AssertEqual("example." + key, answer?.Response);
        AssertEqual("example." + key, host.Chat.Commands.Single(c => c.Name == key).OwnerModId);
        AssertTrue(host.TryExecuteChatCommand("!ready" + key, out _, out var ready));
        AssertEqual("1:example.first.sample,example.second.sample", ready?.Response);
    }
    AssertEqual(false, host.TryExecuteChatCommand("!invalid", out _, out _));
    host.Shutdown();
    AssertEqual(0, host.Content.All.Count);
    AssertEqual(false, host.TryExecuteChatCommand("!first", out _, out _));
}

static void IndexFollowsActivation()
{
    WithTempRoot(root =>
    {
        void Pack(string id, bool broken = false, params string[] dependencies)
        {
            var dir = Path.Combine(root, id);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "mod.json"), JsonSerializer.Serialize(new
            {
                id, version = "1.0.0", apiVersion = "0.8.0", dependencies,
                client = new { enabled = true, runtime = broken ? "managed" : "declarative",
                    entry = broken ? "broken.dll" : null, contentFiles = new[] { "data.json" } }
            }));
            File.WriteAllText(Path.Combine(dir, "data.json"), JsonSerializer.Serialize(new
            {
                content = new[] { new { id = id + ".pier", kind = "marker" },
                    new { id = id + ".bell", kind = "custom.sound" } }
            }));
            if (broken) File.WriteAllText(Path.Combine(dir, "broken.dll"), "not an assembly");
        }

        Pack("demo.base", true);
        Pack("demo.link", false, "demo.base");
        Pack("demo.other");
        var plan = ContentPreflight.Inspect(new DependencyResolver().Resolve(
            ModDiscovery.Discover(root).Manifests, "4.0.25034", OfcmApi.ParsedVersion));
        AssertEqual(6, plan.DeclaredContent.All.Count);
        using var host = new OfcmHost(new OfcmHostOptions(root));
        var result = host.Load();
        AssertSequence(new[] { "demo.other" }, result.LoadOrder);
        AssertTrue(result.Issues.Any(x => x.Stage == "load" && x.ModId == "demo.base"));
        var active = host.RegisteredContent;
        AssertSequence(new[] { "demo.other.bell", "demo.other.pier" }, active.All.Select(row => row.Id));
        AssertSequence(new[] { 1, 2 }, active.All.Select(row => row.RuntimeId));
        AssertEqual("demo.other", active.ByKind("MARKER").Single().OwnerModId);
        AssertEqual("custom.sound", active.Find("demo.other.bell")!.Kind);
        AssertTrue(!active.ByOwner("demo.base").Any() && active.Find("demo.link.bell") == null);
        host.Shutdown();
        AssertEqual(0, host.RegisteredContent.All.Count);
        AssertEqual(2, active.ByOwner("demo.other").Count());
    });
}

static void FailedContentRegistrationRollsBack()
{
    WithTempRoot(root =>
    {
        var mods = Path.Combine(root, "Mods");
        var mod = Path.Combine(mods, "example.badcontent");
        Directory.CreateDirectory(Path.Combine(mod, "content"));
        File.WriteAllText(Path.Combine(mod, "content", "items.json"), """
        {
          "content": [
            { "id": "example.badcontent.dup", "kind": "item" },
            { "id": "example.badcontent.dup", "kind": "item" }
          ]
        }
        """);
        File.WriteAllText(Path.Combine(mod, "mod.json"), """
        {
          "id": "example.badcontent",
          "version": "1.0.0",
          "apiVersion": "0.1.0",
          "gameVersion": "4.0.25034",
          "contentFiles": ["content/items.json"]
        }
        """);

        using var host = new OfcmHost(new OfcmHostOptions(mods));
        var result = host.Load();
        AssertEqual(0, result.LoadedMods.Count);
        AssertEqual(1, result.Issues.Count);
        AssertEqual(0, host.Content.All.Count);
    });
}

static void GameApiDefaultsUnavailable()
{
    var api = UnavailableGameReadOnlyApi.Instance;
    AssertEqual(GameApiState.Unavailable, api.State);
    AssertEqual(OfcmGameCapabilities.None, api.Capabilities);
    AssertTrue(!api.TryGetPlayerState(out _));
    AssertTrue(!api.TryGetRigState(out _));
    AssertTrue(!api.TryGetScene(out _));
}

static void HostExposesInjectedGameApi()
{
    WithTempRoot(root =>
    {
        var api = new FakeGameApi();
        using var host = new OfcmHost(new OfcmHostOptions(root) { GameApi = api });
        AssertTrue(ReferenceEquals(api, host.GameApi));
        AssertEqual(GameApiState.Available, host.GameApi.State);
        AssertTrue(host.GameApi.TryGetPlayerState(out var snapshot));
        AssertEqual(0.75f, snapshot!.Energy);
    });
}

static ModManifest Manifest(
    string id,
    IReadOnlyList<string>? dependencies = null,
    IReadOnlyList<string>? loadAfter = null) =>
    new()
    {
        Id = id,
        Name = id,
        Version = "1.0.0",
        ApiVersion = "0.1.0",
        GameVersion = "4.0.25034",
        Enabled = true,
        Dependencies = dependencies ?? Array.Empty<string>(),
        LoadAfter = loadAfter ?? Array.Empty<string>()
    };


static void ReflectionSceneReaderReadsScene()
{
    var reader = new ReflectionSceneReader();
    AssertTrue(reader.IsAvailable);
    AssertTrue(reader.TryRead(out var scene));
    AssertEqual("OfcmTestScene", scene!.Name);
    AssertEqual("Assets/OfcmTestScene.unity", scene.Path);
    AssertEqual(7, scene.BuildIndex);
}

static void ReflectionPlayerStateReaderReadsState()
{
    var reader = new ReflectionPlayerStateReader();
    AssertTrue(reader.IsAvailable);
    AssertTrue(reader.TryRead(out var state));
    AssertEqual(0.75f, state!.Energy);
    AssertEqual(0.82f, state.Satiety);
    AssertEqual(0.9f, state.Comfort);
    AssertEqual(0.95f, state.Luck);
}

static void SafetyGateDeniesDisabledStartup()
{
    WithTempRoot(root =>
    {
        var decision = OfcmSafetyPolicy.Evaluate(false, "1", root, "Mods");
        AssertTrue(!decision.Allowed);
        AssertEqual(OfcmSafetyFailure.Disabled, decision.Failure);
    });
}

static void SafetyGateRequiresAcknowledgement()
{
    WithTempRoot(root =>
    {
        var decision = OfcmSafetyPolicy.Evaluate(true, null, root, "Mods");
        AssertTrue(!decision.Allowed);
        AssertEqual(OfcmSafetyFailure.MissingPrivateServerAcknowledgement, decision.Failure);
    });
}

static void SafetyGateRejectsEscapedModsDirectory()
{
    WithTempRoot(root =>
    {
        var decision = OfcmSafetyPolicy.Evaluate(true, "1", root, Path.Combine("..", "outside"));
        AssertTrue(!decision.Allowed);
        AssertEqual(OfcmSafetyFailure.InvalidModsDirectory, decision.Failure);
    });
}

static void SafetyGateAllowsInRootModsDirectory()
{
    WithTempRoot(root =>
    {
        var decision = OfcmSafetyPolicy.Evaluate(true, "1", root, Path.Combine("Mods", "OFCM"));
        AssertTrue(decision.Allowed);
        AssertEqual(OfcmSafetyFailure.None, decision.Failure);
        AssertEqual(
            Path.GetFullPath(Path.Combine(root, "Mods", "OFCM")),
            decision.ModsDirectory!);
    });
}

static void ModControlFileTogglesMods()
{
    WithTempRoot(root =>
    {
        ModControlFile.SetEnabled(root, "example.control", false);
        AssertTrue(ModControlFile.LoadDisabledModIds(root).Contains("example.control"));
        ModControlFile.SetEnabled(root, "example.control", true);
        AssertTrue(!ModControlFile.LoadDisabledModIds(root).Contains("example.control"));
        AssertTrue(!File.Exists(Path.Combine(root, ModControlFile.FileName)));
    });
}

static void ModControlFileReadsLegacyDisabledFile()
{
    WithTempRoot(root =>
    {
        File.WriteAllText(
            Path.Combine(root, ModControlFile.LegacyFileName),
            "# legacy disabled mods\nexample.legacy\n");
        AssertTrue(ModControlFile.LoadDisabledModIds(root).Contains("example.legacy"));

        ModControlFile.SetEnabled(root, "example.legacy", true);
        AssertTrue(!ModControlFile.LoadDisabledModIds(root).Contains("example.legacy"));
        AssertTrue(!File.Exists(Path.Combine(root, ModControlFile.LegacyFileName)));
    });
}

static void ModControlFileMigratesLegacyFileOnWrite()
{
    WithTempRoot(root =>
    {
        File.WriteAllText(
            Path.Combine(root, ModControlFile.LegacyFileName),
            "# legacy disabled mods\nexample.legacy\n");

        ModControlFile.SetEnabled(root, "example.other", false);
        AssertTrue(ModControlFile.LoadDisabledModIds(root).Contains("example.legacy"));
        AssertTrue(ModControlFile.LoadDisabledModIds(root).Contains("example.other"));
        AssertTrue(!File.Exists(Path.Combine(root, ModControlFile.LegacyFileName)));
        AssertTrue(File.Exists(Path.Combine(root, ModControlFile.FileName)));
    });
}

static void HostHonorsDisabledControlFile()
{
    WithTempRoot(root =>
    {
        WriteSimpleMod(root, "example.enabled");
        WriteSimpleMod(root, "example.disabled");
        ModControlFile.SetEnabled(root, "example.disabled", false);

        using var host = new OfcmHost(new OfcmHostOptions(root));
        var result = host.Load();
        AssertEqual(0, result.Issues.Count);
        AssertSequence(new[] { "example.enabled" }, result.LoadOrder);
    });
}

static void WriteSimpleMod(string root, string id)
{
    var directory = Path.Combine(root, id);
    Directory.CreateDirectory(directory);
    File.WriteAllText(Path.Combine(directory, "mod.json"), $$"""
    {
      "id": "{{id}}",
      "version": "1.0.0",
      "apiVersion": "0.1.0",
      "gameVersion": "4.0.25034"
    }
    """);
}

static void ReflectionPlayerProfileReaderReadsProfile()
{
    var reader = new ReflectionPlayerProfileReader();
    AssertTrue(reader.IsAvailable);
    AssertTrue(reader.TryRead(out var profile));
    AssertEqual("00000000-0000-0000-0000-000000000042", profile!.PlayerGuid);
    AssertEqual("OfcmPlayer", profile.Nickname);
    AssertEqual("avatar.png", profile.Avatar);
    AssertEqual("level_test", profile.CurrentMapKey);
}

static void ReflectionPlayerProfileReaderHandlesProjectedGuids()
{
    const string id = "01234567-89ab-cdef-0123-456789abcdef";
    var original = nnfmkefpbdi.dkbkbgdpfkk;
    var reader = new ReflectionPlayerProfileReader();
    try
    {
        nnfmkefpbdi.dkbkbgdpfkk = new() { nldijppcekm = new Il2CppSystem.Guid(id.ToUpperInvariant()) };
        AssertTrue(reader.TryRead(out var profile));
        AssertEqual(id, profile!.PlayerGuid);

        object?[] invalid = [
            null, Guid.Empty, id,
            new Il2CppSystem.Guid(Guid.Empty.ToString("D")),
            new Il2CppSystem.Guid("not-a-guid"),
            new Il2CppSystem.Guid(Guid.Parse(id).ToString("N"))
        ];
        foreach (var value in invalid)
        {
            nnfmkefpbdi.dkbkbgdpfkk = new() { nldijppcekm = value };
            AssertTrue(!reader.TryRead(out profile));
            AssertTrue(profile is null);
        }
    }
    finally
    {
        nnfmkefpbdi.dkbkbgdpfkk = original;
    }
}

static void ReflectionRigStateReaderReadsState()
{
    var reader = new ReflectionRigStateReader();
    AssertTrue(reader.IsAvailable);
    AssertTrue(reader.SupportsFishingPhase);
    AssertTrue(reader.TryRead(out var rig));
    AssertEqual("RodRigFishingSet", rig!.RigType);
    AssertEqual<float?>(0.012f, rig.CurrentLoad);
    AssertEqual<float?>(0.02f, rig.Capacity);
    AssertEqual<float?>(0.6f, rig.LoadRatio);
    AssertEqual(FishingPhase.Fighting, rig.Phase);
    AssertEqual<bool?>(true, rig.IsActive);
}

static void FishingDetectorEmitsOrderedSignals()
{
    var detector = new FishingEventDetector();
    var startedAt = DateTimeOffset.UtcNow;
    var waiting = RigSnapshot(FishingPhase.Waiting, 0f, 0.02f, 0f, startedAt);
    var fighting = RigSnapshot(FishingPhase.Fighting, 0.012f, 0.02f, 0.6f, startedAt.AddSeconds(1));
    var ended = RigSnapshot(FishingPhase.Waiting, 0f, 0.02f, 0f, startedAt.AddSeconds(3));

    var first = detector.Observe(waiting);
    var second = detector.Observe(fighting);
    var third = detector.Observe(ended);

    AssertSequence(
        new[]
        {
            FishingSignalKind.PhaseChanged,
            FishingSignalKind.PhaseChanged,
            FishingSignalKind.Bite,
            FishingSignalKind.FightStarted,
            FishingSignalKind.PhaseChanged,
            FishingSignalKind.RoundEnded
        },
        first.Concat(second).Concat(third).Select(signal => signal.Kind));
    var roundEnded = third.Single(signal => signal.Kind == FishingSignalKind.RoundEnded);
    AssertEqual<float?>(0.012f, roundEnded.PeakLoad);
    AssertEqual<float?>(0.6f, roundEnded.PeakLoadRatio);
    AssertEqual(TimeSpan.FromSeconds(2), roundEnded.Duration);
}

static void HostIsolatesPlayerState()
{
    WithTempRoot(root =>
    {
        var mod = Path.Combine(root, "community.example");
        Directory.CreateDirectory(mod);
        File.WriteAllText(Path.Combine(mod, "mod.json"), """
            {"id":"community.example","version":"1.0.0","apiVersion":"0.8.0"}
            """);
        using var transport = new FakeStateTransport();
        using var host = new OfcmHost(new OfcmHostOptions(root) { RpcTransport = transport });
        AssertTrue(!host.Load().HasIssues);
        var state = host.StateServices.Single();
        var changed = new List<long>();
        state.Changed += snapshot => changed.Add(snapshot.Revision);

        var first = new TestSession("first", "A");
        host.StartSession(first);
        const string name = "ofcm.state.snapshot";
        transport.Emit(name, """{"revision":3,"state":{"player":"A"}}""");
        host.StartSession(first);
        AssertEqual(3L, state.Revision);
        var oldHandler = transport.SnapshotHandler;
        var reply = new TaskCompletionSource<ModRpcResult>();
        transport.PendingStateCall = reply.Task;
        var refresh = state.RefreshAsync();
        var write = state.UpdateAsync("{}");
        transport.PendingStateCall = null;

        host.StartSession(new TestSession("second", "B"));
        AssertTrue(state.Current is null);
        AssertEqual(0L, state.Revision);
        host.Tick();
        AssertEqual(0, changed.Count);
        AssertEqual(0L, state.RefreshAsync().GetAwaiter().GetResult()!.Revision);
        AssertTrue(state.UpdateAsync("{}").GetAwaiter().GetResult().Ok);
        AssertTrue(transport.LastStateSetPayload.Contains("\"expectedRevision\":0", StringComparison.Ordinal));

        const string late = """{"revision":4,"state":{"player":"A"}}""";
        oldHandler(new ModRpcEvent("old", "community.example", name, late, 1));
        reply.SetResult(new ModRpcResult(true, late));
        AssertTrue(refresh.GetAwaiter().GetResult() is null);
        var result = write.GetAwaiter().GetResult();
        AssertTrue(!result.Ok && result.Snapshot is null);
        AssertEqual(1L, state.Revision);
        transport.Emit(name, """{"revision":2,"state":{"player":"B"}}""");
        host.Tick();
        AssertTrue(changed.SequenceEqual(new long[] { 0, 1, 2 }));
        host.EndSession();
        AssertTrue(state.Current is null);
        AssertTrue(state.RefreshAsync().GetAwaiter().GetResult() is null);
        AssertTrue(!state.UpdateAsync("{}").GetAwaiter().GetResult().Ok);

        // The client can reuse a player ID as its session ID after a map reload.
        host.StartSession(first);
        oldHandler(new ModRpcEvent("old", "community.example", name, late, 1));
        AssertTrue(state.Current is null);
        transport.Emit(name, """{"revision":1,"state":{}}""");
        AssertEqual(1L, state.Revision);
        host.Tick();
        AssertTrue(changed.SequenceEqual(new long[] { 0, 1, 2, 1 }));
    });
}

static void HostTracksSessionLifecycle()
{
    WithTempRoot(root =>
    {
        using var host = new OfcmHost(new OfcmHostOptions(root));
        var load = host.Load();
        AssertEqual(0, load.Issues.Count);

        var first = new TestSession("session-1", "player-1");
        host.StartSession(first);
        AssertEqual("session-1", host.ActiveSession!.SessionId);
        host.StartSession(first);
        AssertEqual("session-1", host.ActiveSession!.SessionId);

        var second = new TestSession("session-2", "player-2");
        host.StartSession(second);
        AssertEqual("session-2", host.ActiveSession!.SessionId);

        host.EndSession();
        AssertTrue(host.ActiveSession is null);
        host.EndSession();
        AssertTrue(host.ActiveSession is null);
    });
}

static RigStateSnapshot RigSnapshot(
    FishingPhase phase,
    float load,
    float capacity,
    float ratio,
    DateTimeOffset capturedAt) =>
    new("RodRigFishingSet", load, capacity, null, capturedAt, ratio, phase, phase != FishingPhase.Idle);

static void WriteManifest(string directory, string json) =>
    File.WriteAllText(Path.Combine(directory, "mod.json"), json);

static void AssetDependenciesEnterContentManifest()
{
    WithTempRoot(root =>
    {
        var mods = Path.Combine(root, "Mods");
        var mod = Path.Combine(mods, "example.assets");
        Directory.CreateDirectory(Path.Combine(mod, "content"));
        File.WriteAllText(Path.Combine(mod, "content", "pack.json"), """
        {
          "content": [
            {
              "id": "example.assets.base",
              "kind": "asset",
              "assetKind": "AssetBundle",
              "bundleFile": "assets/base.bundle",
              "assetPath": "Assets/Base.prefab",
              "properties": {
                "sha256": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
                "unityVersion": "2022.3.62f3"
              }
            },
            {
              "id": "example.assets.rod",
              "kind": "asset",
              "assetKind": "AssetBundle",
              "bundleFile": "assets/rod.bundle",
              "assetPath": "Assets/Rod.prefab",
              "dependencies": ["example.assets.base"],
              "properties": {
                "sha256": "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
                "unityVersion": "2022.3.62f3"
              }
            }
          ]
        }
        """);
        Directory.CreateDirectory(Path.Combine(mod, "assets"));
        File.WriteAllText(Path.Combine(mod, "assets", "base.bundle"), "base");
        File.WriteAllText(Path.Combine(mod, "assets", "rod.bundle"), "rod");
        File.WriteAllText(Path.Combine(mod, "mod.json"), """
        {
          "id": "example.assets",
          "version": "1.0.0",
          "apiVersion": "0.8.0",
          "contentFiles": ["content/pack.json"]
        }
        """);

        using var host = new OfcmHost(new OfcmHostOptions(mods));
        var result = host.Load();
        AssertEqual(0, result.Issues.Count);
        AssertSequence(new[] { "example.assets.base" }, host.Content.Assets[1].Dependencies);
        var manifest = host.CreateContentManifest();
        var rod = manifest.Content.Single(entry => entry.Id == "example.assets.rod");
        AssertEqual("example.assets.base", rod.Properties["dependencies"]);
    });
}

static void MissingAssetDependencyIsRejected()
{
    WithTempRoot(root =>
    {
        var mods = Path.Combine(root, "Mods");
        var mod = Path.Combine(mods, "example.assets");
        Directory.CreateDirectory(Path.Combine(mod, "content"));
        Directory.CreateDirectory(Path.Combine(mod, "assets"));
        File.WriteAllText(Path.Combine(mod, "assets", "main.bundle"), "main");
        File.WriteAllText(Path.Combine(mod, "content", "assets.json"), """
        {
          "content": [
            {
              "id": "example.assets.main",
              "kind": "asset",
              "assetKind": "AssetBundle",
              "bundleFile": "assets/main.bundle",
              "assetPath": "Assets/Main.prefab",
              "dependencies": ["example.assets.missing"],
              "properties": {
                "sha256": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
                "unityVersion": "2022.3.62f3"
              }
            }
          ]
        }
        """);
        File.WriteAllText(Path.Combine(mod, "mod.json"), """
        {
          "id": "example.assets",
          "version": "1.0.0",
          "apiVersion": "0.8.0",
          "contentFiles": ["content/assets.json"]
        }
        """);

        using var host = new OfcmHost(new OfcmHostOptions(mods));
        var result = host.Load();
        AssertTrue(result.Issues.Any(issue => issue.Message.Contains("dependency missing", StringComparison.Ordinal)));
        AssertEqual(0, host.Content.Assets.Count);
    });
}

static void AssetDependencyCycleIsRejected()
{
    WithTempRoot(root =>
    {
        var mods = Path.Combine(root, "Mods");
        var mod = Path.Combine(mods, "example.assets");
        Directory.CreateDirectory(Path.Combine(mod, "content"));
        Directory.CreateDirectory(Path.Combine(mod, "assets"));
        File.WriteAllText(Path.Combine(mod, "assets", "a.bundle"), "a");
        File.WriteAllText(Path.Combine(mod, "assets", "b.bundle"), "b");
        File.WriteAllText(Path.Combine(mod, "content", "assets.json"), """
        {
          "content": [
            {
              "id": "example.assets.a",
              "kind": "asset",
              "assetKind": "AssetBundle",
              "bundleFile": "assets/a.bundle",
              "assetPath": "Assets/A.prefab",
              "dependencies": ["example.assets.b"],
              "properties": {"sha256": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "unityVersion": "2022.3.62f3"}
            },
            {
              "id": "example.assets.b",
              "kind": "asset",
              "assetKind": "AssetBundle",
              "bundleFile": "assets/b.bundle",
              "assetPath": "Assets/B.prefab",
              "dependencies": ["example.assets.a"],
              "properties": {"sha256": "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", "unityVersion": "2022.3.62f3"}
            }
          ]
        }
        """);
        File.WriteAllText(Path.Combine(mod, "mod.json"), """
        {
          "id": "example.assets",
          "version": "1.0.0",
          "apiVersion": "0.8.0",
          "contentFiles": ["content/assets.json"]
        }
        """);

        using var host = new OfcmHost(new OfcmHostOptions(mods));
        var result = host.Load();
        AssertTrue(result.Issues.Any(issue => issue.Message.Contains("dependency cycle", StringComparison.Ordinal)));
        AssertEqual(0, host.Content.Assets.Count);
    });
}

static void AssetBundleFileMustExist()
{
    WithTempRoot(root =>
    {
        var mods = Path.Combine(root, "Mods");
        var mod = Path.Combine(mods, "example.assets");
        Directory.CreateDirectory(Path.Combine(mod, "content"));
        File.WriteAllText(Path.Combine(mod, "content", "assets.json"), """
        {
          "content": [
            {
              "id": "example.assets.missing",
              "kind": "asset",
              "assetKind": "AssetBundle",
              "bundleFile": "assets/missing.bundle",
              "assetPath": "Assets/Missing.prefab",
              "properties": {"sha256": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "unityVersion": "2022.3.62f3"}
            }
          ]
        }
        """);
        File.WriteAllText(Path.Combine(mod, "mod.json"), """
        {
          "id": "example.assets",
          "version": "1.0.0",
          "apiVersion": "0.8.0",
          "contentFiles": ["content/assets.json"]
        }
        """);

        using var host = new OfcmHost(new OfcmHostOptions(mods));
        var result = host.Load();
        AssertTrue(result.Issues.Any(issue => issue.Message.Contains("bundleFile not found", StringComparison.Ordinal)));
        AssertEqual(0, host.Content.Assets.Count);
    });
}

static void PartialAssetOverrideIsRejected()
{
    var registry = new ContentRegistry();
    var properties = new Dictionary<string, string>
    {
        [AssetBundleMetadata.Sha256Property] = new string('a', 64),
        [AssetBundleMetadata.UnityVersionProperty] = "2022.3.62f3"
    };
    var threw = false;
    try
    {
        registry.RegisterAsset("example.assets", new AssetContentDefinition(
            "example.assets.model",
            AssetContentKind.FishModel,
            "assets/model.bundle",
            "model",
            properties,
            sourceBundle: "fishes"));
    }
    catch (InvalidDataException exception)
    {
        threw = exception.Message.Contains("both sourceBundle and sourceAssetId", StringComparison.Ordinal);
    }
    AssertTrue(threw);
}

static void HostExposesInjectedAssetService()
{
    var service = new FakeAssetService();
    WithTempRoot(root =>
    {
        using var host = new OfcmHost(new OfcmHostOptions(root) { Assets = service });
        AssertTrue(ReferenceEquals(service, host.Assets));
    });
}

static void ManifestParsesLibraryPaths()
{
    WithTempRoot(root =>
    {
        WriteManifest(root, """
        {
          "id": "example.libraries",
          "version": "1.0.0",
          "apiVersion": "0.8.0",
          "libraryPaths": ["lib", "plugins/managed"],
          "nativeLibraryPaths": ["native"]
        }
        """);
        var manifest = ManifestLoader.LoadFromDirectory(root);
        AssertSequence(new[] { "lib", "plugins/managed" }, manifest.LibraryPaths);
        AssertSequence(new[] { "native" }, manifest.NativeLibraryPaths);
    });
}

static void ManifestRejectsEscapedLibraryPath()
{
    WithTempRoot(root =>
    {
        WriteManifest(root, """
        {
          "id": "example.escape",
          "version": "1.0.0",
          "apiVersion": "0.8.0",
          "libraryPaths": ["../outside"]
        }
        """);
        try
        {
            ManifestLoader.LoadFromDirectory(root);
            throw new InvalidOperationException("Expected escaped library path to be rejected.");
        }
        catch (ManifestException)
        {
        }
    });
}
static void ManifestParsesServerAndSharedParts()
{
    WithTempRoot(root =>
    {
        WriteManifest(root, """
        {
          "id": "example.dual",
          "version": "1.0.0",
          "apiVersion": "0.8.0",
          "server": {
            "enabled": true,
            "required": true,
            "protocol": "ofcm.mod.v1",
            "entry": "server/Example.Server.exe",
            "contentFiles": ["shared/items.json", "server/shops.json"],
            "capabilities": ["content.items", "items.grant"],
            "stateSchemaVersion": 2,
            "configWireDirectory": "server/config_wire"
          },
          "shared": {
            "contractFile": "shared/contract.json",
            "contractVersion": 3
          }
        }
        """);
        var manifest = ManifestLoader.LoadFromDirectory(root);
        AssertTrue(manifest.Server is not null);
        AssertEqual("ofcm.mod.v1", manifest.Server!.Protocol);
        AssertEqual("server/Example.Server.exe", manifest.Server.Entry);
        AssertSequence(new[] { "content.items", "items.grant" }, manifest.Server.Capabilities);
        AssertEqual(2, manifest.Server.StateSchemaVersion);
        AssertEqual("server/config_wire", manifest.Server.ConfigWireDirectory);
        AssertTrue(manifest.Shared is not null);
        AssertEqual("shared/contract.json", manifest.Shared!.ContractFile);
        AssertEqual(3, manifest.Shared.ContractVersion);
    });
}

// 内容型服务端段（runtime:"none"，无 entry）：服务端内容安装靠 contentFiles，
// 不需要 sidecar 可执行文件。
static void ManifestParsesContentOnlyServerRuntime()
{
    WithTempRoot(root =>
    {
        WriteManifest(root, """
        {
          "id": "example.content.server",
          "version": "1.0.0",
          "apiVersion": "0.8.0",
          "server": {
            "enabled": true,
            "required": false,
            "runtime": "none",
            "protocol": "ofcm.mod.v1",
            "entry": "",
            "contentFiles": ["server/content/shop.json"],
            "capabilities": ["content.items"]
          }
        }
        """);
        var manifest = ManifestLoader.LoadFromDirectory(root);
        AssertTrue(manifest.Server is not null);
        AssertEqual("none", manifest.Server!.Runtime);
        AssertEqual("", manifest.Server.Entry);
        AssertSequence(new[] { "server/content/shop.json" }, manifest.Server.ContentFiles);
    });
}

static void ManifestParsesNativeRuntimeAndHooks()
{
    WithTempRoot(root =>
    {
        WriteManifest(root, """
        {
          "id": "example.native",
          "version": "1.0.0",
          "apiVersion": "0.8.0",
          "scope": "player",
          "client": {
            "runtime": "native",
            "nativeEntry": "client/example.dll",
            "capabilities": ["hook.install", "rpc.call"],
            "hooks": [
              {
                "id": "fish-bite",
                "module": "GameAssembly.dll",
                "pattern": "48 8B ?? ?? ??",
                "prologue": "48 8B 05 ?? ?? ?? ??",
                "mode": "inline"
              }
            ]
          }
        }
        """);
        var manifest = ManifestLoader.LoadFromDirectory(root);
        AssertEqual(ModScopes.Player, manifest.Scope);
        AssertEqual(ModRuntimeKinds.Native, manifest.Runtime);
        AssertEqual("client/example.dll", manifest.NativeEntry);
        AssertTrue(manifest.Client is not null);
        AssertEqual(1, manifest.Client!.Hooks.Count);
        AssertEqual("fish-bite", manifest.Client.Hooks[0].Id);
        AssertEqual("inline", manifest.Client.Hooks[0].Mode);
    });
}

static void ManifestRequiresHookCapability()
{
    WithTempRoot(root =>
    {
        WriteManifest(root, """
        {
          "id": "example.hook-capability",
          "version": "1.0.0",
          "apiVersion": "0.8.0",
          "client": {
            "runtime": "native",
            "nativeEntry": "client/example.dll",
            "hooks": [{ "id": "hook-a", "module": "GameAssembly.dll", "export": "il2cpp_init" }]
          }
        }
        """);
        try
        {
            ManifestLoader.LoadFromDirectory(root);
            throw new InvalidOperationException("Expected hook.install capability requirement.");
        }
        catch (ManifestException)
        {
        }
    });
}

static void ManifestRejectsManagedHooks()
{
    WithTempRoot(root =>
    {
        WriteManifest(root, """
        {
          "id": "example.managed-hook",
          "version": "1.0.0",
          "apiVersion": "0.8.0",
          "client": {
            "runtime": "managed",
            "entry": "client/example.dll",
            "capabilities": ["hook.install"],
            "hooks": [{ "id": "hook-a", "module": "GameAssembly.dll", "export": "il2cpp_init" }]
          }
        }
        """);
        try
        {
            ManifestLoader.LoadFromDirectory(root);
            throw new InvalidOperationException("Expected managed runtime hooks to be rejected.");
        }
        catch (ManifestException)
        {
        }
    });
}

static void ManifestRejectsNativeHookWithoutTarget()
{
    WithTempRoot(root =>
    {
        WriteManifest(root, """
        {
          "id": "example.bad-hook",
          "version": "1.0.0",
          "apiVersion": "0.8.0",
          "client": {
            "runtime": "native",
            "nativeEntry": "client/example.dll",
            "hooks": [{ "id": "missing-target", "module": "GameAssembly.dll" }]
          }
        }
        """);
        try
        {
            ManifestLoader.LoadFromDirectory(root);
            throw new InvalidOperationException("Expected hook without target to be rejected.");
        }
        catch (ManifestException)
        {
        }
    });
}

static void NativeHookPatternParsesAndMatches()
{
    AssertTrue(HookPattern.TryParse("48 8B ?? 05 ?", out var pattern, out var error));
    AssertEqual(string.Empty, error);
    AssertEqual(5, pattern.Length);
    AssertTrue(pattern.Matches(new byte[] { 0x48, 0x8B, 0x12, 0x05, 0x9A }, 0));
    AssertTrue(!pattern.Matches(new byte[] { 0x48, 0x8B, 0x12, 0x06, 0x9A }, 0));
    AssertTrue(!HookPattern.TryParse("?? ??", out _, out var wildcardError));
    AssertEqual("pattern_has_no_fixed_bytes", wildcardError);
}

static void NativeHookResolverResolvesExport()
{
    var logger = new CollectingOfcmLogger();
    var reports = new List<NativeHookReport>();
    var resolver = new NativeHookResolver(new[]
    {
        new HookDescriptor
        {
            Id = "get-current-process",
            Module = "kernel32.dll",
            Export = "GetCurrentProcess",
            Mode = "execute"
        }
    }, logger, reports.Add);
    AssertTrue(resolver.TryResolve("get-current-process", out var address, out var error));
    AssertEqual(string.Empty, error);
    AssertTrue(address != IntPtr.Zero);
    AssertTrue(resolver.Report("get-current-process", 1, "test-installed"));
    AssertTrue(!resolver.Report("undeclared", 1, null));
    AssertEqual(2, reports.Count);
    AssertEqual("resolved", reports[0].State);
    AssertEqual("installed", reports[1].State);
    AssertTrue(reports[0].Address.StartsWith("0x", StringComparison.Ordinal));
}

static void NativeHookResolverRejectsAmbiguousPattern()
{
    var resolver = new NativeHookResolver(new[]
    {
        new HookDescriptor
        {
            Id = "ambiguous",
            Module = "kernel32.dll",
            Pattern = "CC",
            Mode = "inline"
        }
    }, new CollectingOfcmLogger());
    AssertTrue(!resolver.TryResolve("ambiguous", out _, out var error));
    AssertEqual("pattern_not_unique", error);
}

static void ManifestRejectsInvalidScope()
{
    WithTempRoot(root =>
    {
        WriteManifest(root, """
        {
          "id": "example.bad-scope",
          "version": "1.0.0",
          "apiVersion": "0.8.0",
          "scope": "everyone"
        }
        """);
        try
        {
            ManifestLoader.LoadFromDirectory(root);
            throw new InvalidOperationException("Expected invalid scope to be rejected.");
        }
        catch (ManifestException)
        {
        }
    });
}

static void ManifestRejectsEscapedServerEntry()
{
    WithTempRoot(root =>
    {
        WriteManifest(root, """
        {
          "id": "example.escape.server",
          "version": "1.0.0",
          "apiVersion": "0.8.0",
          "server": {
            "entry": "../outside.exe"
          }
        }
        """);
        try
        {
            ManifestLoader.LoadFromDirectory(root);
            throw new InvalidOperationException("Expected escaped server entry to be rejected.");
        }
        catch (ManifestException)
        {
        }
    });
}

static void ContractHashMatchesServerVector()
{
    WithTempRoot(root =>
    {
        var shared = Path.Combine(root, "shared");
        Directory.CreateDirectory(shared);
        File.WriteAllText(Path.Combine(shared, "contract.json"), """{"schema":1}""");
        File.WriteAllText(Path.Combine(shared, "items.json"), """{"content":[]}""");
        WriteManifest(root, """
        {
          "id": "community.example.contract",
          "version": "1.0.0",
          "apiVersion": "0.8.0",
          "shared": {
            "contractFile": "shared/contract.json",
            "contractVersion": 1,
            "files": ["shared/items.json"]
          }
        }
        """);
        var manifest = ManifestLoader.LoadFromDirectory(root);
        var hash = ContractHasher.ComputeContractHash(manifest);
        AssertEqual(
            "f1665239b5942f4407db5938416eb3ecd10a6b4716d19fc5db042799fcf85885",
            hash);
    });
}

static void SceneReadyIdentity()
{
    WithTempRoot(root =>
    {
        var dir = Directory.CreateDirectory(Path.Combine(root, "example.harbor")).FullName;
        var bundle = Path.Combine(dir, "world.bundle");
        File.WriteAllText(bundle, "fixture");
        WriteManifest(dir, """{"id":"example.harbor","version":"1.0.0","contentFiles":["map.json"]}""");
        File.WriteAllText(Path.Combine(dir, "map.json"), JsonSerializer.Serialize(new
        {
            content = new[] { new { id = "example.harbor.map", kind = "map", sceneName = "Harbor",
                mapKey = "port", serverLocationKey = "dock", assetBundleFile = "world.bundle",
                properties = new { sha256 = Sha256Hex(bundle), unityVersion = "2022.3.62f3" } } }
        }));
        using var host = new OfcmHost(new OfcmHostOptions(root));
        AssertEqual(0, host.Load().Issues.Count);
        var scenes = new List<string>();
        using var subscription = host.Maps.RegisterSceneReadyHandler("dock", ctx => scenes.Add(ctx.Map.Id));
        void Enter(string name, string path, int index) =>
            host.Publish(new SceneChangedEvent(new SceneSnapshot(name, path, index)));

        Enter("Harbor", "Assets/BuiltIn/Harbor.unity", 4);
        Enter("Harbor", "", 4);
        foreach (var alias in new[] { "port", "dock", "example.harbor.map" })
            Enter(alias, $"Assets/Other/{alias}.unity", -1);
        AssertEqual(0, scenes.Count);
        Enter("HARBOR", "Assets/World/Harbor.unity", -1);
        Enter("Harbor", "", -1);
        AssertSequence(new[] { "example.harbor.map", "example.harbor.map" }, scenes);
    });

    var builtIn = new MapContentDefinition("a.harbor", "port", "Port", "Harbor");
    AssertEqual(builtIn, MapRoutes.ForScene(new[] { builtIn }, new SceneSnapshot("Harbor", "Assets/Harbor.unity", 4)));
}

static void MapRuntimeEmitsSceneReadyWithPoints()
{
    WithTempRoot(root =>
    {
        var mod = Path.Combine(root, "community.map");
        Directory.CreateDirectory(Path.Combine(mod, "content"));
        File.WriteAllText(Path.Combine(mod, "content", "map.json"), """
        {
          "content": [
            {
              "id": "community.map.lake",
              "kind": "map",
              "displayName": "Community Lake",
              "mapKey": "community_lake",
              "sceneName": "community_lake_scene",
              "data": {
                "pointsOfInterest": [
                  {
                    "id": "dock",
                    "kind": "spawn",
                    "position": [1.5, 2, 3.5],
                    "interaction": "community.map.dock",
                    "properties": { "safe": true }
                  }
                ]
              }
            }
          ]
        }
        """);
        File.WriteAllText(Path.Combine(mod, "mod.json"), """
        {
          "id": "community.map",
          "version": "1.0.0",
          "apiVersion": "0.8.0",
          "contentFiles": ["content/map.json"]
        }
        """);

        using var host = new OfcmHost(new OfcmHostOptions(root));
        var result = host.Load();
        AssertEqual(0, result.Issues.Count);
        var points = host.Maps.GetPointsOfInterest("community_lake");
        AssertEqual(1, points.Count);
        AssertEqual("dock", points[0].Id);
        AssertEqual(1.5, points[0].PositionX);

        MapSceneReadyContext? received = null;
        using var subscription = host.Maps.RegisterSceneReadyHandler(
            "community_lake",
            context => received = context);
        host.Publish(new SceneChangedEvent(new SceneSnapshot("community_lake_scene", "", -1)));
        AssertTrue(received is not null);
        AssertEqual("community.map.lake", received!.Map.Id);
        AssertEqual(1, received.PointsOfInterest.Count);
    });
}

static void OfcmRpcClientPostsAuthenticatedRequest()
{
    var handler = new RpcTestHandler(request =>
    {
        AssertEqual("Bearer test-token", request.Headers.Authorization?.ToString());
        return RpcTestHandler.JsonResponse("""{"ok":true,"result":{"pong":true}}""");
    });
    using var http = new HttpClient(handler);
    using var client = new OfcmRpcClient(
        new Uri("https://ofcm.test/ofcm/v1/handshake"),
        () => "test-token",
        http);

    var result = client.CallAsync(
        "community.test",
        "ofcm.ping",
        """{"value":42}""",
        CancellationToken.None).GetAwaiter().GetResult();

    AssertTrue(result.Ok);
    AssertTrue(result.ResultJson.Contains("\"pong\":true", StringComparison.Ordinal));
    AssertEqual("/ofcm/v1/rpc", handler.LastPath);
    using var document = JsonDocument.Parse(handler.LastBody);
    AssertEqual("ofcm.v1", document.RootElement.GetProperty("apiVersion").GetString());
    AssertEqual("community.test", document.RootElement.GetProperty("modId").GetString());
    AssertEqual("ofcm.ping", document.RootElement.GetProperty("method").GetString());
    AssertEqual(42, document.RootElement.GetProperty("payload").GetProperty("value").GetInt32());
    AssertTrue(!string.IsNullOrWhiteSpace(document.RootElement.GetProperty("requestId").GetString()));
}

static void OfcmRpcClientExposesRateLimitMetadata()
{
    var handler = new RpcTestHandler(_ =>
    {
        var response = new HttpResponseMessage((HttpStatusCode)429)
        {
            Content = new StringContent(
                """{"ok":false,"error":"rate_limited"}""",
                System.Text.Encoding.UTF8,
                "application/json")
        };
        response.Headers.TryAddWithoutValidation("Retry-After", "7");
        return response;
    });
    using var http = new HttpClient(handler);
    using var client = new OfcmRpcClient(
        new Uri("https://ofcm.test/ofcm/v1/handshake"),
        () => "test-token",
        http);

    var result = client.CallAsync(
        "community.test",
        "ofcm.poll",
        "{}",
        CancellationToken.None).GetAwaiter().GetResult();

    AssertTrue(!result.Ok);
    AssertTrue(result.IsRateLimited);
    AssertEqual<int?>(429, result.HttpStatusCode);
    AssertEqual("rate_limited", result.Error);
    AssertEqual<TimeSpan?>(TimeSpan.FromSeconds(7), result.RetryAfter);
}

static void OfcmRpcClientResetsEventStreamOnIdentityChange()
{
    var identity = "first";
    var delivered = new List<string>();
    var connections = new List<string?>();
    var retiredCalls = 0;
    IDisposable? retired = null;
    using var registered = new ManualResetEventSlim();
    var cursors = new List<string?>();
    using var done = new ManualResetEventSlim();
    var handler = new RpcTestHandler(request =>
    {
        AssertTrue(registered.Wait(TimeSpan.FromSeconds(5)));
        connections.Add(request.Headers.Authorization?.Parameter);
        cursors.Add(request.Headers.TryGetValues("Last-Event-ID", out var ids) ? ids.Single() : null);
        var events = cursors.Count switch
        {
            1 => Frame("one") + Frame("stale"),
            2 => Frame("two"),
            _ => Frame("resumed")
        };
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(events, System.Text.Encoding.UTF8, "text/event-stream")
        };
    });
    using var http = new HttpClient(handler);
    using var client = new OfcmRpcClient(new Uri("https://ofcm.test/"), () => identity, http);
    using var subscription = client.Subscribe("community.test", "update", value =>
    {
        delivered.Add(value.EventId);
        if (value.EventId == "one")
        {
            retired!.Dispose();
            identity = "second";
        }
        if (value.EventId == "resumed") done.Set();
    });
    using var listener = client.Subscribe("community.test", "update", _ => retiredCalls++);
    retired = listener;
    registered.Set();

    AssertTrue(done.Wait(TimeSpan.FromSeconds(8)));
    subscription.Dispose();
    AssertEqual("first,second,second", string.Join(",", connections));
    AssertEqual("one,two,resumed", string.Join(",", delivered));
    AssertEqual(null, cursors[1]);
    AssertEqual("two", cursors[2]);
    AssertEqual(0, retiredCalls);

    static string Frame(string id) =>
        "id: " + id + "\nevent: ofcm\ndata: {\"modId\":\"community.test\",\"event\":\"update\",\"payload\":{}}\n\n";
}

static void OfcmRpcClientDispatchesFilteredSseEvents()
{
    var handler = new RpcTestHandler(request =>
    {
        if (!string.Equals(request.RequestUri?.AbsolutePath, "/ofcm/v1/events", StringComparison.Ordinal))
        {
            return RpcTestHandler.JsonResponse("""{"ok":true,"result":{}}""");
        }

        const string stream = """
event: ready
data: {}

event: ofcm
data: {"eventId":"evt-other-mod","modId":"community.other","event":"ofcm.shop.open","payload":{"shopId":"ignored"},"serverTime":1}

event: ofcm
data: {"eventId":"evt-other-event","modId":"community.test","event":"ofcm.map.teleport","payload":{"mapId":"ignored"},"serverTime":2}

event: ofcm
data: {"eventId":"evt-match","modId":"community.test","event":"ofcm.shop.open","payload":{"shopId":"bait_shop"},"serverTime":3}

""";
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(stream + "\n", System.Text.Encoding.UTF8, "text/event-stream")
        };
    });
    var errors = new List<string>();
    using var http = new HttpClient(handler);
    using var client = new OfcmRpcClient(
        new Uri("https://ofcm.test/ofcm/v1/handshake"),
        () => "test-token",
        http,
        message =>
        {
            lock (errors)
            {
                errors.Add(message);
            }
        });
    using var signal = new ManualResetEventSlim();
    var received = new List<ModRpcEvent>();
    using var subscription = client.Subscribe(
        "community.test",
        "ofcm.shop.open",
        value =>
        {
            lock (received)
            {
                received.Add(value);
            }
            signal.Set();
        });

    if (!signal.Wait(TimeSpan.FromSeconds(5)))
    {
        string errorText;
        lock (errors)
        {
            errorText = string.Join(" | ", errors);
        }
        throw new InvalidOperationException(
            $"Timed out waiting for SSE event. path={handler.LastPath}, errors={errorText}");
    }
    lock (received)
    {
        AssertEqual(1, received.Count);
        AssertEqual("evt-match", received[0].EventId);
        AssertEqual("community.test", received[0].ModId);
        AssertEqual("ofcm.shop.open", received[0].EventName);
        AssertEqual(3L, received[0].ServerTime);
        AssertTrue(received[0].PayloadJson.Contains("\"bait_shop\"", StringComparison.Ordinal));
    }
}

static void MapPageCallbacks()
{
    var page = new OverlayPageActions();
    var visits = new List<string>();
    var choose = page.Bind(() => visits.Add("old location"));
    var next = page.Bind(page.Clear);
    next();
    var travel = page.Bind(() => { page.Clear(); visits.Add("travel"); });
    next();
    choose();
    travel();
    travel();
    var reopened = page.Bind(() => visits.Add("new location"));
    choose();
    reopened();
    AssertSequence(new[] { "travel", "new location" }, visits);
}

static void OverlayActionOwnership()
{
    const string payload = """{"shopId":"dock","data":{"items":[{"id":"line"}]}}""";
    var page = OfcmUiPresentationParser.ParseShop(payload)!;
    OfcmShopPresentation? current = page;
    var purchases = 0;
    var buy = OverlayAction.Bind(page, () => current, () => purchases++);
    buy();
    current = OfcmUiPresentationParser.ParseShop(payload)!;
    buy();
    var reopened = OverlayAction.Bind(current, () => current, () => purchases++);
    current = null;
    reopened();
    AssertEqual(1, purchases);

    object? pending = new object();
    var yes = OverlayAction.Bind(pending, () => pending, () => pending = null);
    var replacement = new object();
    pending = replacement;
    yes();
    AssertTrue(ReferenceEquals(pending, replacement));
    var calls = 0;
    var confirm = OverlayAction.Bind(replacement, () => pending, () => { pending = null; calls++; });
    confirm();
    confirm();
    AssertEqual(1, calls);
}

static void PendingShopPurchases()
{
    var ui = new OfcmOverlayUi();
    var calls = new List<TaskCompletionSource<ModRpcResult>>();
    using var adapter = new BepInExOfcmUiAdapter(ui, purchase: (_, _, _) =>
    {
        var call = new TaskCompletionSource<ModRpcResult>();
        calls.Add(call);
        return call.Task;
    });
    void Open(string mod, string shop) => adapter.ShowShop(new ModRpcEvent(
        "open", mod, "ofcm.shop.open",
        JsonSerializer.Serialize(new { shopId = shop, data = new { items = new[] { new { id = "a" }, new { id = "b" } } } }), 0));

    Open("one", "gear");
    ui.PurchaseRequested!("a");
    ui.PurchaseRequested!("a");
    AssertEqual(1, calls.Count);
    ui.PurchaseRequested!("b");
    Open("one", "dock");
    ui.PurchaseRequested!("a");
    Open("two", "gear");
    ui.PurchaseRequested!("a");
    AssertEqual(4, calls.Count);

    Open("one", "gear");
    ui.PurchaseRequested!("a");
    AssertEqual(4, calls.Count);
    Open("two", "dock");
    calls[0].SetResult(new ModRpcResult(true, "{}"));
    Open("one", "gear");
    ui.PurchaseRequested!("a");
    calls[1].SetException(new IOException("offline"));
    ui.PurchaseRequested!("b");
    AssertEqual(6, calls.Count);
    calls[4].SetResult(new ModRpcResult(false, "{}", "declined"));
    ui.PurchaseRequested!("a");
    AssertEqual(7, calls.Count);
    calls[6].SetCanceled();
    ui.PurchaseRequested!("a");
    AssertEqual(8, calls.Count);
    foreach (var call in calls) call.TrySetResult(new ModRpcResult(true, "{}"));
}

static void ShopPurchaseRowIds()
{
    var prefix = new string('a', 128);
    var shop = OfcmUiPresentationParser.ParseShop($$$"""
        {"shopId":"gear","data":{"items":[
          {"id":"{{{prefix}}}north","itemId":"rod","displayName":"Same name"},
          {"id":"{{{prefix}}}south","systemId":"reel","displayName":"Same name"},
          {"displayName":"rod"},
          {"id":" ","itemId":" rod "},
          {"systemId":"spool"}
        ]}}
        """)!;
    AssertEqual(prefix + "north", shop.Items[0].Id);
    AssertEqual(prefix + "south", shop.Items[1].Id);
    AssertEqual("rod", shop.Items[0].IconItemId);
    AssertEqual("reel", shop.Items[1].IconItemId);
    AssertEqual("rod", shop.Items[2].Title);
    AssertEqual("", shop.Items[2].Id);
    AssertEqual("rod", shop.Items[3].Id);
    AssertEqual("spool", shop.Items[4].Id);
    AssertTrue(shop.ChatText.Contains($"[{prefix}north]") && !shop.ChatText.Contains("[]"));
}

static void MapPromptTitles()
{
    var map = new MapContentDefinition("example.map", "port", "Port", "harbor", dataJson: """
        {"pointsOfInterest":[{"id":"pier","kind":"custom","displayName":"East Pier","interaction":"trade"}]}
        """);
    const string payload = """{"mapId":"example.map","poiId":"pier","kind":"custom","interaction":"trade"}""";
    string Title(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var prompt = OfcmUiPresentationParser.ParseInteraction(doc.RootElement, map)!;
        AssertTrue(prompt.Detail.Contains("trade", StringComparison.Ordinal));
        return prompt.Title;
    }
    AssertEqual("East Pier", Title(payload));
    AssertEqual("Special", Title("""
        {"mapId":"example.map","poiId":"pier","kind":"custom","interaction":"trade","properties":{"displayName":"Special"}}
        """));
    AssertEqual("custom", Title(payload.Replace("example.map", "example.other")));
    AssertEqual("custom", Title(payload.Replace("pier", "gate")));
    AssertEqual("custom", OfcmUiPresentationParser.ParseInteraction(payload)!.Title);
}

static void MapBoundPrompts()
{
    var lake = new MapContentDefinition("example.lake", "lake", "Lake", "Harbor", "world.bundle");
    var town = new MapContentDefinition("example.town", "town", "Town", "TownScene");
    MapContentDefinition? Find(string id) => MapRoutes.Find(new[] { lake, town }, id);
    bool Show(string kind, string properties, Func<string?> active, string id = "example.lake")
    {
        using var document = JsonDocument.Parse($$$"""
            {"mapId":"{{{id}}}","poiId":"guide","kind":"{{{kind}}}","properties":{{{properties}}}}
            """);
        return MapPlaceReply.MayShowPrompt(document.RootElement, Find, active);
    }

    string? NoLookup() => throw new Exception("Remote prompts do not need the active scene.");
    const string bound = """{"onMap":true}""";
    AssertTrue(Show("npc", bound, () => lake.Id));
    AssertTrue(!Show("npc", bound, () => "elsewhere"));
    AssertTrue(!Show("shop", bound, () => null));
    AssertTrue(!Show("shop", """{"shopId":"example.shop"}""", () => null));
    AssertTrue(!Show("npc", """{"OnMap":true}""", () => null));
    AssertTrue(Show("npc", """{"OnMap":true,"onMap":false}""", NoLookup));
    AssertTrue(Show("npc", "{}", NoLookup));
    AssertTrue(Show("sign", bound, NoLookup));
    AssertTrue(Show("shop", """{"onMap":false}""", NoLookup));
    AssertTrue(Show("npc", bound, NoLookup, town.Id));
    AssertTrue(Show("npc", bound, NoLookup, "unknown"));
}

static void MapShopReplyAfterTravel()
{
    var lake = new MapContentDefinition("example.lake", "lake", "Lake", "Harbor", "world.bundle");
    var town = new MapContentDefinition("example.town", "town", "Town", "TownScene");
    MapContentDefinition? Find(string id) => MapRoutes.Find(new[] { lake, town }, id);
    const string page = """{"shopId":"shop","mapId":"example.lake","poiId":"pier","page":1,"pages":2}""";
    bool Open(string json, Func<string?> active)
    {
        using var document = JsonDocument.Parse(json);
        return MapPlaceReply.MayOpen(document.RootElement, Find, active);
    }

    AssertTrue(Open(page, () => lake.Id));
    AssertTrue(!Open(page, () => "example.other"));
    AssertTrue(!Open(page, () => null));
    string? NoSceneLookup() => throw new Exception("This shop has no client bundle scene.");
    AssertTrue(Open("""{"shopId":"shop"}""", NoSceneLookup));
    AssertTrue(Open("""{"shopId":"shop","mapId":"example.lake"}""", NoSceneLookup));
    AssertTrue(Open(page.Replace(lake.Id, town.Id), NoSceneLookup));
    AssertTrue(Open(page.Replace(lake.Id, "example.remote"), NoSceneLookup));

    var shelf = OfcmUiPresentationParser.ParseShop(page)!;
    string? current = lake.Id;
    bool CanUse() => MapPlaceReply.MayUseShop(shelf, Find, () => current);
    AssertTrue(CanUse());
    current = town.Id;
    AssertTrue(!CanUse());
    current = null;
    AssertTrue(!CanUse());
    AssertTrue(MapPlaceReply.MayUseShop(OfcmUiPresentationParser.ParseShop("""{"shopId":"shop"}""")!,
        Find, NoSceneLookup));
    AssertTrue(MapPlaceReply.MayUseShop(OfcmUiPresentationParser.ParseShop(page.Replace(lake.Id, town.Id))!,
        Find, NoSceneLookup));
}

static void OfcmUiPresentationParsesServerPayloads()
{
    var shop = OfcmUiPresentationParser.ParseShop(
        """{"shopId":"bait_shop","displayName":"Bait Shop","data":{"items":[{"id":"worm","displayName":"Worm","price":12,"currency":"coin"}]}}""");
    AssertTrue(shop is not null);
    AssertEqual("Bait Shop", shop!.Title);
    AssertEqual(1, shop.Items.Count);
    AssertTrue(shop.Items[0].Detail.Contains("12", StringComparison.Ordinal));
    AssertEqual("worm", shop.Items[0].IconItemId);
    var shelf = OfcmUiPresentationParser.ParseShop("""
        {"shopId":"gear","data":{"items":[{"id":"row1","itemId":"alpha.rod","systemId":"rod"},
            {"id":"row2","itemId":" ","systemId":"other_rod"}]}}
        """)!;
    AssertEqual("row1", shelf.Items[0].Id);
    AssertEqual("alpha.rod", shelf.Items[0].IconItemId);
    AssertEqual("other_rod", shelf.Items[1].IconItemId);

    var prompt = OfcmUiPresentationParser.ParseInteraction(
        """{"mapId":"community.map.lake","poiId":"dock","kind":"shop","interaction":"community.shop.dock","properties":{"displayName":"Dock Shop","prompt":"Press E to trade"}}""");
    AssertTrue(prompt is not null);
    AssertEqual("Dock Shop", prompt!.Title);
    AssertTrue(prompt.Detail.Contains("Press E to trade", StringComparison.Ordinal));
    AssertTrue(prompt.Detail.Contains("community.shop.dock", StringComparison.Ordinal));

    var notification = OfcmUiPresentationParser.ParseNotification(
        """{"message":"Quest updated","durationSeconds":7}""");
    AssertTrue(notification is not null);
    AssertEqual(7d, notification!.DurationSeconds);
    AssertEqual("Quest updated", notification.Message);
}

static void ContentTypeSuggestionCatchesTypo()
{
    var suggestion = ContentNameMatcher.SuggestClosest(
        "njfhkpgdkn",
        new[] { "jjpfbijlcgl", "njfihkpgdkn", "ladpmfbekhn" });
    AssertEqual("njfihkpgdkn", suggestion);
}

static void HostBuiltinsDoNotChangeContentHash()
{
    WithTempRoot(root =>
    {
        using var host = new OfcmHost(new OfcmHostOptions(root));
        host.Load();
        var before = host.CreateContentManifest();
        using var registration = host.Chat.Register(
            "ofcm",
            _ => ChatCommandResult.HandledLocal("builtin"),
            description: "loader builtin");
        var after = host.CreateContentManifest();
        AssertEqual(before.Sha256, after.Sha256);
        AssertEqual(0, after.ChatCommands.Count);
    });
}

static void NegotiationClientPostsManifest()
{
    WithTempRoot(root =>
    {
        var mod = Path.Combine(root, "community.test");
        Directory.CreateDirectory(mod);
        File.WriteAllText(Path.Combine(mod, "mod.json"), """
        {
          "id": "community.test",
          "version": "1.0.0",
          "apiVersion": "0.8.0"
        }
        """);
        using var host = new OfcmHost(new OfcmHostOptions(root));
        host.Load();
        var manifest = host.CreateContentManifest();
        var handler = new RecordingHandler();
        using var client = new OfcmContentNegotiationClient(new HttpClient(handler));
        var token = new OfcmTokenCandidate(
            "test.token",
            "local|aabbccddeeff|1000001|0011223344556677");
        var attempt = client.NegotiateAsync(
            new Uri("https://ofcm.test/ofcm/v1/handshake"),
            token,
            manifest,
            "Rf4.Ofcm.Tests",
            CancellationToken.None).GetAwaiter().GetResult();

        AssertEqual(HttpStatusCode.OK, attempt.StatusCode);
        AssertTrue(attempt.Response!.Accepted);
        AssertEqual("Bearer " + token.Value, handler.Authorization);
        AssertEqual("74cc76a61700eceef6edcd4ae59ffab19470702f8b1bae45dfd60cb48429d70b", manifest.Sha256);
        AssertTrue(!handler.Body.Contains("requiresRuntime", StringComparison.Ordinal));
        AssertTrue(handler.Body.Contains(manifest.Sha256, StringComparison.Ordinal));
        AssertTrue(handler.Body.Contains("\"contentHash\":\"", StringComparison.Ordinal));
        AssertTrue(handler.Body.Contains("\"contractHash\":\"", StringComparison.Ordinal));
        AssertTrue(handler.Body.Contains("\"sides\":[\"client\"]", StringComparison.Ordinal));
        AssertTrue(handler.Body.Contains("\"capabilities\":[]", StringComparison.Ordinal));
        AssertTrue(handler.Body.Contains("Rf4.Ofcm.Tests", StringComparison.Ordinal));
        var binding = client.SubmitItemBindingsAsync(
            new Uri("https://ofcm.test/ofcm/v1/handshake"),
            token,
            manifest.Sha256,
            new Dictionary<string, int> { ["ofcm_sample_item"] = 16434 },
            CancellationToken.None).GetAwaiter().GetResult();
        AssertEqual(HttpStatusCode.OK, binding.StatusCode);
        AssertEqual("/ofcm/v1/item-bindings", handler.LastPath);
        AssertTrue(handler.Body.Contains("\"numericId\":16434", StringComparison.Ordinal));
    });
}

static void AssetBundleMetadataParses()
{
    var metadata = AssetBundleMetadata.FromProperties(new Dictionary<string, string>
    {
        ["sha256"] = new string('A', 64),
        ["unityVersion"] = "2022.3.62f3",
        ["allowMonoBehaviour"] = "true",
        ["bundleDependencies"] = "base.bundle, dlc.bundle"
    });

    AssertEqual(new string('a', 64), metadata.Sha256);
    AssertEqual("2022.3.62f3", metadata.UnityVersion);
    AssertTrue(metadata.AllowMonoBehaviour);
    AssertSequence(new[] { "base.bundle", "dlc.bundle" }, metadata.BundleDependencies);
}

static void AssetBundleIntegrityVerifiesMatchingHash()
{
    WithTempRoot(root =>
    {
        var path = Path.Combine(root, "test.bundle");
        File.WriteAllBytes(path, new byte[] { 1, 2, 3, 4 });
        var sha256 = AssetBundleIntegrityVerifier.ComputeSha256(path);
        var metadata = AssetBundleMetadata.FromProperties(new Dictionary<string, string>
        {
            ["sha256"] = sha256,
            ["unityVersion"] = "2022.3.62f3"
        });

        var result = AssetBundleIntegrityVerifier.Verify(path, metadata, "2022.3.62f3");
        AssertTrue(result.IsValid);
        AssertEqual(sha256, result.ActualSha256);
    });
}

static void AssetBundleIntegrityRejectsChangedBytes()
{
    WithTempRoot(root =>
    {
        var path = Path.Combine(root, "test.bundle");
        File.WriteAllBytes(path, new byte[] { 1, 2, 3, 4 });
        var metadata = AssetBundleMetadata.FromProperties(new Dictionary<string, string>
        {
            ["sha256"] = new string('0', 64),
            ["unityVersion"] = "2022.3.62f3"
        });

        var result = AssetBundleIntegrityVerifier.Verify(path, metadata, "2022.3.62f3");
        AssertTrue(!result.IsValid);
        AssertTrue(result.Error!.Contains("mismatch", StringComparison.OrdinalIgnoreCase));
    });
}

static void BundleContentRequiresIntegrityMetadata()
{
    WithTempRoot(root =>
    {
        var mods = Path.Combine(root, "Mods");
        var mod = Path.Combine(mods, "example.assets");
        Directory.CreateDirectory(Path.Combine(mod, "content"));
        File.WriteAllText(Path.Combine(mod, "content", "assets.json"), """
        {
          "content": [
            {
              "id": "example.assets.bundle",
              "kind": "asset",
              "assetKind": "AssetBundle",
              "bundleFile": "assets/example.bundle",
              "assetPath": "Assets/Example.prefab"
            }
          ]
        }
        """);
        Directory.CreateDirectory(Path.Combine(mod, "assets"));
        File.WriteAllText(Path.Combine(mod, "assets", "example.bundle"), "bundle");
        File.WriteAllText(Path.Combine(mod, "mod.json"), """
        {
          "id": "example.assets",
          "version": "1.0.0",
          "apiVersion": "0.8.0",
          "contentFiles": ["content/assets.json"]
        }
        """);

        using var host = new OfcmHost(new OfcmHostOptions(mods));
        var result = host.Load();
        AssertTrue(result.Issues.Count > 0);
        AssertEqual(0, host.Content.Assets.Count);
    });
}

static void ManifestParsesDeclaredCapabilities()
{
    WithTempRoot(root =>
    {
        WriteManifest(root, """
        {
          "id": "community.capabilities",
          "version": "1.0.0",
          "apiVersion": "0.8.0",
          "capabilities": ["state.read", "state.write", "ui.native-panels"]
        }
        """);
        using var host = new OfcmHost(new OfcmHostOptions(root));
        var result = host.Load();
        AssertEqual(0, result.Issues.Count);
        var manifest = host.CreateContentManifest();
        AssertSequence(
            new[] { "state.read", "state.write", "ui.native-panels" },
            manifest.Capabilities);
    });
}

static void NativePanelDescriptorParses()
{
    using var valid = JsonDocument.Parse(
        """{"nativePanel":{"kind":"shop","gameObjectId":"fishing_store_01"}}""");
    AssertTrue(NativePanelRequest.TryParse(
        valid.RootElement,
        "nativePanel",
        out var request,
        out var error));
    AssertEqual<string?>(null, error);
    AssertTrue(request is not null);
    AssertEqual(NativePanelKind.Shop, request!.Kind);
    AssertEqual("fishing_store_01", request.GameObjectId);

    using var invalid = JsonDocument.Parse(
        """{"nativePanel":{"kind":"unknown","gameObjectId":"x"}}""");
    AssertTrue(!NativePanelRequest.TryParse(
        invalid.RootElement,
        "nativePanel",
        out _,
        out var parseError));
    AssertTrue(parseError?.Contains("unsupported", StringComparison.Ordinal) == true);
}

static void NativePanelShutdownResolvesPendingRequests()
{
    var interop = new FakeNativePanelInterop();
    using var service = new BepInExNativePanelService(
        interop, UnavailableGameReadOnlyApi.Instance, NullOfcmLogger.Instance);
    var shop = new NativePanelRequest(NativePanelKind.Shop, "fishing_store_01");
    var opened = service.OpenAsync(new NativePanelRequest(NativePanelKind.Cafe, "fmarket_01"));
    AssertTrue(!opened.IsCompleted);
    service.DrainMainThread();
    AssertTrue(opened.IsCompletedSuccessfully && opened.Result.Opened);

    using var cancellation = new CancellationTokenSource();
    var cancelled = service.OpenAsync(shop, cancellation.Token);
    cancellation.Cancel();
    service.DrainMainThread();
    AssertTrue(cancelled.IsCanceled);

    var queued = service.OpenAsync(shop);
    AssertTrue(!queued.IsCompleted);

    // Pause at the last interop call before enqueue, exactly where shutdown can win.
    interop.OnAvailabilityCheck = service.Dispose;
    var racing = service.OpenAsync(shop);
    var after = service.OpenAsync(shop);
    foreach (var task in new[] { queued, racing, after })
    {
        AssertTrue(task.IsCompletedSuccessfully);
        AssertTrue(!task.Result.Opened);
        AssertEqual(shop.GameObjectId, task.Result.GameObjectId);
        AssertTrue(task.Result.Error?.Contains("disposed", StringComparison.Ordinal) == true);
    }
    service.DrainMainThread();
    AssertTrue(!interop.Shop.Opened);
}

static void NativePanelOpensMatchingObject()
{
    var interop = new FakeNativePanelInterop();
    var service = new NativePanelService(
        interop,
        UnavailableGameReadOnlyApi.Instance,
        NullOfcmLogger.Instance);
    var result = service.OpenAsync(
        new NativePanelRequest(NativePanelKind.Shop, "fishing_store_01"))
        .GetAwaiter()
        .GetResult();
    AssertTrue(result.Opened);
    AssertEqual("RF4.Client.FishingScene.Shop", result.OpenedTypeName);
    AssertTrue(interop.Shop.Opened);
}

static void NativeCafeUsesStaticAction()
{
    var interop = new FakeNativePanelInterop();
    var service = new NativePanelService(
        interop,
        UnavailableGameReadOnlyApi.Instance,
        NullOfcmLogger.Instance);
    var result = service.OpenAsync(
        new NativePanelRequest(NativePanelKind.Cafe, "fmarket_01"))
        .GetAwaiter()
        .GetResult();
    AssertTrue(result.Opened);
    AssertTrue(interop.CafeAction.Opened);
}
static void ModStateRefreshAndCasUpdate()
{
    var transport = new FakeStateTransport();
    using var service = new ScopedModStateService(
        transport,
        "community.example",
        NullOfcmLogger.Instance);
    ModStateSnapshot? changed = null;
    service.Changed += snapshot => changed = snapshot;

    var initial = service.RefreshAsync().GetAwaiter().GetResult();
    AssertTrue(initial is not null);
    AssertEqual(0L, initial!.Revision);

    var update = service.UpdateAsync("""{"enabled":true,"level":3}""")
        .GetAwaiter()
        .GetResult();
    AssertTrue(update.Ok);
    AssertEqual(1L, update.Snapshot!.Revision);
    AssertTrue(transport.LastStateSetPayload.Contains("\"expectedRevision\":0", StringComparison.Ordinal));

    transport.Emit(
        "ofcm.state.snapshot",
        """{"modId":"community.example","revision":2,"state":{"enabled":false},"updatedAt":1}""");
    AssertEqual(2L, service.Revision);
    AssertEqual(null, changed);
    service.DrainMainThread();
    AssertEqual(2L, changed!.Revision);

    transport.Emit(
        "ofcm.state.snapshot",
        """{"modId":"community.example","revision":1,"state":{"enabled":true},"updatedAt":1}""");
    service.DrainMainThread();
    AssertEqual(2L, service.Revision);
}

static void ManifestParsesNativeClientPatch()
{
    WithTempRoot(root =>
    {
        var mod = Path.Combine(root, "example.native");
        var sourceDir = Path.Combine(mod, "client", "native");
        Directory.CreateDirectory(sourceDir);
        File.WriteAllText(Path.Combine(sourceDir, "globalgamemanagers"), "target-global");
        File.WriteAllText(Path.Combine(sourceDir, "level29"), "target-level");
        var globalHash = Sha256Hex(Path.Combine(sourceDir, "globalgamemanagers"));
        var levelHash = Sha256Hex(Path.Combine(sourceDir, "level29"));
        File.WriteAllText(Path.Combine(mod, "mod.json"), $$"""
        {
          "id": "example.native",
          "version": "1.0.0",
          "apiVersion": "0.8.0",
          "gameVersion": "4.0.25034",
          "client": {
            "runtime": "none",
            "native": {
              "region": "CN",
              "files": [
                {
                  "id": "global",
                  "path": "rf4_x64_Data/globalgamemanagers",
                  "source": "client/native/globalgamemanagers",
                  "baseSha256": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
                  "targetSha256": "{{globalHash}}"
                },
                {
                  "id": "level29",
                  "path": "rf4_x64_Data/level29",
                  "source": "client/native/level29",
                  "targetSha256": "{{levelHash}}"
                }
              ],
              "buildScenes": [
                {
                  "sceneName": "level_local_test",
                  "sceneAssetPath": "Assets/Levels/level_local_test/level_local_test.unity",
                  "sceneBuildIndex": 29,
                  "sceneFile": "rf4_x64_Data/level29"
                }
              ]
            }
          }
        }
        """);

        var manifest = ManifestLoader.LoadFromDirectory(mod);
        AssertTrue(manifest.Native is not null);
        AssertEqual(2, manifest.Native!.Files.Count);
        AssertEqual(1, manifest.Native.BuildScenes.Count);
        AssertEqual("CN", manifest.Native.Region);
        AssertEqual(globalHash, manifest.Native.Files[0].TargetSha256);
    });
}

static void ManagedScenesArePlannedWithoutModBuildIndexes()
{
    WithTempRoot(root =>
    {
        var mods = Path.Combine(root, "mods");
        var game = Path.Combine(root, "game");
        Directory.CreateDirectory(Path.Combine(game, "rf4_x64_Data"));
        const string baselineHash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        for (var index = 1; index <= 2; index++)
        {
            var mod = Path.Combine(mods, $"example.managed{index}");
            var source = Path.Combine(mod, "client", "native", "level29");
            Directory.CreateDirectory(Path.GetDirectoryName(source)!);
            File.WriteAllText(source, $"scene-source-{index}");
            File.WriteAllText(Path.Combine(mod, "mod.json"), $$"""
            {
              "id": "example.managed{{index}}",
              "version": "1.0.0",
              "apiVersion": "0.8.0",
              "gameVersion": "4.0.25034",
              "client": {
                "runtime": "none",
                "native": {
                  "region": "CN",
                  "baseline": { "globalgamemanagersSha256": "{{baselineHash}}" },
                  "managedScenes": [
                    {
                      "sceneName": "level_local_example{{index}}",
                      "sceneAssetPath": "Assets/Levels/level_local_example{{index}}/level_local_example{{index}}.unity",
                      "source": "client/native/level29"
                    }
                  ]
                }
              }
            }
            """);
        }

        var plan = NativeClientPatchService.Plan(mods, game, "4.0.25034", OfcmApi.ParsedVersion);
        if (plan.Issues.Count != 0)
        {
            throw new InvalidOperationException(string.Join(" | ", plan.Issues.Select(issue => issue.ToString())));
        }
        AssertEqual(2, plan.ManagedScenes.Count);
        AssertTrue(plan.ManagedScenes.All(scene => scene.BuildIndex == -1));
        AssertEqual(baselineHash, plan.BaselineGlobalGameManagersSha256);
        AssertTrue(plan.ManagedScenes.All(scene => scene.SourceSha256.Length == 64));
    });
}

static void NativeClientPatchAppliesAndRestores()
{
    WithTempRoot(root =>
    {
        var mods = Path.Combine(root, "mods");
        var mod = Path.Combine(mods, "example.native");
        var sources = Path.Combine(mod, "client", "native");
        var game = Path.Combine(root, "game");
        var data = Path.Combine(game, "rf4_x64_Data");
        Directory.CreateDirectory(sources);
        Directory.CreateDirectory(data);
        File.WriteAllText(Path.Combine(sources, "globalgamemanagers"), "global-target");
        File.WriteAllText(Path.Combine(sources, "level29"), "level-target");
        File.WriteAllText(Path.Combine(data, "globalgamemanagers"), "global-base");
        File.WriteAllText(Path.Combine(data, "level29"), "level-base");
        var globalBase = Sha256Hex(Path.Combine(data, "globalgamemanagers"));
        var levelBase = Sha256Hex(Path.Combine(data, "level29"));
        var globalTarget = Sha256Hex(Path.Combine(sources, "globalgamemanagers"));
        var levelTarget = Sha256Hex(Path.Combine(sources, "level29"));
        File.WriteAllText(Path.Combine(mod, "mod.json"), $$"""
        {
          "id": "example.native",
          "version": "1.0.0",
          "apiVersion": "0.8.0",
          "gameVersion": "4.0.25034",
          "client": {
            "runtime": "none",
            "native": {
              "region": "CN",
              "files": [
                {
                  "id": "global",
                  "path": "rf4_x64_Data/globalgamemanagers",
                  "source": "client/native/globalgamemanagers",
                  "baseSha256": "{{globalBase}}",
                  "targetSha256": "{{globalTarget}}"
                },
                {
                  "id": "level29",
                  "path": "rf4_x64_Data/level29",
                  "source": "client/native/level29",
                  "baseSha256": "{{levelBase}}",
                  "targetSha256": "{{levelTarget}}"
                }
              ],
              "buildScenes": [
                {
                  "sceneName": "level_local_test",
                  "sceneAssetPath": "Assets/Levels/level_local_test/level_local_test.unity",
                  "sceneBuildIndex": 29,
                  "sceneFile": "rf4_x64_Data/level29"
                }
              ]
            }
          }
        }
        """);

        var plan = NativeClientPatchService.Plan(mods, game, "4.0.25034", OfcmApi.ParsedVersion);
        AssertEqual(0, plan.Issues.Count);
        AssertEqual(2, plan.Files.Count(file => file.Status == NativePatchStatuses.Pending));
        AssertEqual("CN", plan.Region);

        var applied = NativeClientPatchService.Apply(plan, game);
        AssertTrue(applied.Ok);
        AssertTrue(applied.Changed);
        AssertEqual("global-target", File.ReadAllText(Path.Combine(data, "globalgamemanagers")));
        AssertEqual("level-target", File.ReadAllText(Path.Combine(data, "level29")));
        AssertTrue(NativeClientPatchService.Verify(game).All(message => message.StartsWith("ok ", StringComparison.Ordinal)));

        var initialState = File.ReadAllText(applied.StatePath!);
        var repeat = NativeClientPatchService.Apply(plan, game);
        AssertTrue(repeat.Ok && !repeat.Changed);
        AssertEqual(initialState, File.ReadAllText(applied.StatePath!));

        NativeClientPatchPlan Desired() => NativeClientPatchService.Plan(
            mods, game, "4.0.25034", OfcmApi.ParsedVersion, againstOriginal: true);
        var current = NativeClientPatchService.Reconcile(Desired(), game);
        AssertTrue(current.Ok && !current.Changed);
        AssertEqual(initialState, File.ReadAllText(applied.StatePath!));

        ModControlFile.SetEnabled(mods, "example.native", false);
        File.WriteAllText(Path.Combine(data, "level29"), "external-change");
        AssertTrue(!NativeClientPatchService.Reconcile(Desired(), game).Ok);
        AssertTrue(!NativeClientPatchService.Restore(game).Ok);
        AssertEqual("external-change", File.ReadAllText(Path.Combine(data, "level29")));
        AssertEqual("global-target", File.ReadAllText(Path.Combine(data, "globalgamemanagers")));
        AssertEqual(initialState, File.ReadAllText(applied.StatePath!));
        File.WriteAllText(Path.Combine(data, "level29"), "level-target");

        var backup = Path.Combine(applied.BackupDirectory!, "rf4_x64_Data", "level29");
        File.WriteAllText(backup, "corrupt");
        AssertTrue(!NativeClientPatchService.Restore(game).Ok);
        AssertEqual(initialState, File.ReadAllText(applied.StatePath!));
        File.WriteAllText(backup, "level-base");
        var restored = NativeClientPatchService.Reconcile(Desired(), game);
        AssertTrue(restored.Changed && !File.Exists(applied.StatePath!));
        AssertTrue(restored.Ok);
        AssertEqual("global-base", File.ReadAllText(Path.Combine(data, "globalgamemanagers")));
        AssertEqual("level-base", File.ReadAllText(Path.Combine(data, "level29")));
    });
}

static void NativeClientPatchRejectsConflictingTargets()
{
    WithTempRoot(root =>
    {
        var mods = Path.Combine(root, "mods");
        var game = Path.Combine(root, "game");
        Directory.CreateDirectory(Path.Combine(game, "rf4_x64_Data"));
        File.WriteAllText(Path.Combine(game, "rf4_x64_Data", "level29"), "base");
        var baseHash = Sha256Hex(Path.Combine(game, "rf4_x64_Data", "level29"));
        for (var index = 1; index <= 2; index++)
        {
            var mod = Path.Combine(mods, $"example.native{index}");
            var source = Path.Combine(mod, "client", "native");
            Directory.CreateDirectory(source);
            File.WriteAllText(Path.Combine(source, "level29"), $"target-{index}");
            var targetHash = Sha256Hex(Path.Combine(source, "level29"));
            var relative = index == 1 ? "rf4_x64_Data/level29" : "RF4_X64_DATA/./level29";
            File.WriteAllText(Path.Combine(mod, "mod.json"), $$"""
            {
              "id": "example.native{{index}}",
              "version": "1.0.0",
              "apiVersion": "0.8.0",
              "gameVersion": "4.0.25034",
              "client": {
                "runtime": "none",
                "native": {
                  "files": [
                    {
                      "id": "level29",
                      "path": "{{relative}}",
                      "source": "client/native/level29",
                      "baseSha256": "{{baseHash}}",
                      "targetSha256": "{{targetHash}}"
                    }
                  ],
                  "buildScenes": []
                }
              }
            }
            """);
        }

        var plan = NativeClientPatchService.Plan(mods, game, "4.0.25034", OfcmApi.ParsedVersion);
        AssertTrue(plan.HasBlockingIssues);
        AssertEqual(2, plan.Issues.Count(issue => issue.Stage == "native-conflict" &&
            issue.Message.Contains("example.native1") && issue.Message.Contains("example.native2")));
        AssertEqual(0, plan.Files.Count);
    });
}

static void NativeQdpLiteralPatchAppliesAndRestores()
{
    WithTempRoot(root =>
    {
        var mods = Path.Combine(root, "mods");
        var mod = Path.Combine(mods, "example.qdp");
        var sourceDir = Path.Combine(mod, "client", "native");
        var game = Path.Combine(root, "game");
        var data = Path.Combine(game, "rf4_x64_Data", "Data");
        Directory.CreateDirectory(sourceDir);
        Directory.CreateDirectory(data);
        var basePath = Path.Combine(data, "example.bin");
        var targetBytes = System.Text.Encoding.UTF8.GetBytes("base-target");
        File.WriteAllText(basePath, "base-payload");
        var patchPath = Path.Combine(sourceDir, "example.qdp");
        File.WriteAllBytes(patchPath, BuildQdp1CopyAndLiteral(4, 7));
        var baseHash = Sha256Hex(basePath);
        var targetHash = Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(targetBytes)).ToLowerInvariant();
        File.WriteAllText(Path.Combine(mod, "mod.json"), $$"""
        {
          "id": "example.qdp",
          "version": "1.0.0",
          "apiVersion": "0.8.0",
          "gameVersion": "4.0.25034",
          "client": {
            "runtime": "none",
            "native": {
              "files": [
                {
                  "id": "qdp",
                  "path": "rf4_x64_Data/Data/example.bin",
                  "source": "client/native/example.qdp",
                  "mode": "qdp",
                  "baseSha256": "{{baseHash}}",
                  "targetSha256": "{{targetHash}}"
                }
              ]
            }
          }
        }
        """);

        var plan = NativeClientPatchService.Plan(mods, game, "4.0.25034", OfcmApi.ParsedVersion);
        if (plan.Issues.Count != 0)
        {
            throw new InvalidOperationException(string.Join(" | ", plan.Issues.Select(issue => issue.ToString())));
        }
        AssertEqual("qdp", plan.Files[0].Mode);
        var applied = NativeClientPatchService.Apply(plan, game);
        AssertTrue(applied.Ok);
        AssertEqual("base-target", File.ReadAllText(basePath));
        var restored = NativeClientPatchService.Restore(game);
        AssertTrue(restored.Ok);
        AssertEqual("base-payload", File.ReadAllText(basePath));
        File.WriteAllText(basePath, "next-data");
        var alternate = Path.Combine(sourceDir, "next.qdp");
        File.WriteAllBytes(alternate, BuildQdp1CopyAndLiteral(4, 7));
        var otherHash = Sha256Hex(basePath);
        var otherTarget = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes("next-target"))).ToLowerInvariant();
        var manifestPath = Path.Combine(mod, "mod.json");
        var variant = File.ReadAllText(manifestPath).Replace("\"mode\": \"qdp\",", $$"""
            "mode": "qdp", "variants": [
              {"source":"client/native/next.qdp","baseSha256":"{{otherHash}}","targetSha256":"{{otherTarget}}"}
            ],
            """);
        File.WriteAllText(manifestPath, variant);
        NativeClientPatchPlan Plan(bool original = false) =>
            NativeClientPatchService.Plan(mods, game, "4.0.25034", OfcmApi.ParsedVersion, original);
        var selected = Plan();
        AssertEqual(alternate, selected.Files.Single().SourcePath);
        AssertTrue(NativeClientPatchService.Apply(selected, game).Ok);
        AssertEqual("next-target", File.ReadAllText(basePath));
        AssertEqual(NativePatchStatuses.UpToDate, Plan().Files.Single().Status);
        AssertEqual(alternate, Plan(true).Files.Single().SourcePath);
        AssertTrue(NativeClientPatchService.Restore(game).Ok);
        AssertEqual("next-data", File.ReadAllText(basePath));
        File.WriteAllText(basePath, "unknown");
        AssertTrue(Plan().HasBlockingIssues);
        File.WriteAllText(manifestPath, variant.Replace(otherHash, baseHash));
        AssertTrue(Plan().Issues.Any(issue => issue.Message.Contains("ambiguous")));
    });
}

static byte[] BuildQdp1CopyAndLiteral(ulong copyLength, ulong literalLength)
{
    var operation = new MemoryStream();
    operation.WriteByte(0x01);
    WriteUvarint(operation, 0);
    WriteUvarint(operation, copyLength);
    operation.WriteByte(0x02);
    WriteUvarint(operation, literalLength);
    operation.Write(System.Text.Encoding.UTF8.GetBytes("-target"));
    operation.WriteByte(0);

    using var compressed = new MemoryStream();
    using (var zlib = new System.IO.Compression.ZLibStream(
               compressed,
               System.IO.Compression.CompressionLevel.SmallestSize,
               leaveOpen: true))
    {
        operation.Position = 0;
        operation.CopyTo(zlib);
    }

    var header = new byte[104];
    System.Text.Encoding.ASCII.GetBytes("QDP1").CopyTo(header, 0);
    System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(header.AsSpan(16, 8), copyLength + literalLength);
    var result = new byte[header.Length + compressed.Length];
    header.CopyTo(result, 0);
    compressed.ToArray().CopyTo(result, header.Length);
    return result;
}

static void WriteUvarint(Stream stream, ulong value)
{
    var length = value;
    while (length >= 0x80)
    {
        stream.WriteByte((byte)((length & 0x7F) | 0x80));
        length >>= 7;
    }
    stream.WriteByte((byte)length);
}

static string Sha256Hex(string path) =>
    Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();

static void WithTempRoot(Action<string> action)
{
    var root = Path.Combine(Path.GetTempPath(), "rf4-ofcm-tests", Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    try
    {
        action(root);
    }
    finally
    {
        var full = Path.GetFullPath(root);
        var temp = Path.GetFullPath(Path.GetTempPath());
        if (full.StartsWith(temp, StringComparison.OrdinalIgnoreCase))
        {
            Directory.Delete(full, recursive: true);
        }
    }
}

static void AssertTrue(bool condition)
{
    if (!condition)
    {
        throw new InvalidOperationException("Assertion failed.");
    }
}

static void AssertEqual<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
    {
        throw new InvalidOperationException($"Expected '{expected}', got '{actual}'.");
    }
}

static void AssertSequence<T>(IEnumerable<T> expected, IEnumerable<T> actual)
{
    var expectedArray = expected.ToArray();
    var actualArray = actual.ToArray();
    if (!expectedArray.SequenceEqual(actualArray))
    {
        throw new InvalidOperationException(
            $"Expected [{string.Join(", ", expectedArray)}], got [{string.Join(", ", actualArray)}].");
    }
}

internal class TemplateItem
{
    public int Level { get; set; }
}

internal sealed class TemplateRod : TemplateItem
{
    public int Length { get; set; }
    public TemplatePart Default { get; set; } = null!;
    public TemplateParts Parts { get; set; } = null!;
}

internal sealed class TemplatePart
{
    public int Size { get; set; }
}

internal sealed class TemplateParts(long length)
{
    private readonly TemplatePart?[] _items = new TemplatePart?[length];
    public int Length => _items.Length;
    public TemplatePart? this[int index] { get => _items[index]; set => _items[index] = value; }
}

internal sealed class LargeBlockStream(byte[] prefix, long length) : MemoryStream(prefix)
{
    public override long Length => length;
}

internal sealed class FakeGameApi : IGameReadOnlyApi
{
    public GameApiState State => GameApiState.Available;
    public OfcmGameCapabilities Capabilities => OfcmGameCapabilities.PlayerState | OfcmGameCapabilities.Scene;
    public string StatusMessage => "fake";

    public bool TryGetPlayerState(out PlayerStateSnapshot? snapshot)
    {
        snapshot = new PlayerStateSnapshot(0.75f, 0.8f, 1f, 1f, DateTimeOffset.UtcNow);
        return true;
    }

    public bool TryGetPlayerProfile(out PlayerProfileSnapshot? snapshot)
    {
        snapshot = new PlayerProfileSnapshot(
            "00000000-0000-0000-0000-000000000001",
            "TestPlayer",
            "avatar",
            "level_test",
            DateTimeOffset.UtcNow);
        return true;
    }

    public bool TryGetRigState(out RigStateSnapshot? snapshot)
    {
        snapshot = null;
        return false;
    }

    public bool TryGetScene(out SceneSnapshot? snapshot)
    {
        snapshot = new SceneSnapshot("TestScene", "Assets/TestScene.unity", 1);
        return true;
    }
}

namespace Il2CppSystem
{
    internal readonly record struct Guid(string Text)
    {
        public override string ToString() => Text;
    }
}

namespace UnityEngine.SceneManagement
{
    public readonly struct Scene
    {
        private readonly GameObject[]? _roots;
        public int handle { get; }
        public Scene(int id, GameObject[] roots) : this("Map", "Map.unity", -1) => (handle, _roots) = (id, roots);
        public GameObject[] GetRootGameObjects() => _roots ?? Array.Empty<GameObject>();

        public Scene(string name, string path, int buildIndex)
        {
            this.name = name;
            this.path = path;
            this.buildIndex = buildIndex;
        }

        public string name { get; }
        public string path { get; }
        public int buildIndex { get; }
    }

    public static class SceneManager
    {
        public static Scene Active { get; set; } = new("OfcmTestScene", "Assets/OfcmTestScene.unity", 7);
        public static Scene GetActiveScene() => Active;
    }
}
internal static class nnfmkefpbdi
{
    public static hncnmlgnhjm dkbkbgdpfkk { get; set; } = new();
}

internal sealed class hncnmlgnhjm
{
    public gnjdcldedba dpccpdkjhjm { get; } = new();
    public object? nldijppcekm { get; init; } = Guid.Parse("00000000-0000-0000-0000-000000000042");
    public string bfgognhplgk { get; } = "OfcmPlayer";
    public string dojionhocjg { get; } = "avatar.png";
    public string bjcafkfpjkp { get; } = "level_test";
}

internal sealed class gnjdcldedba
{
    public float odbiihjlfop => 0.75f;
    public float odmpgbjjlnc => 0.82f;
    public float pfmkddjjegc => 0.9f;
    public float clccbkjffpd => 0.05f;
}
internal sealed class RUILoadIndicator : UnityEngine.Object
{
    public object state = new RodRigFishingSet();
}

internal sealed class RodRigFishingSet
{
    public int opmmalbglpl = 3;
    public float fackmclpcoh => 0.012f;
    public float ongpajdanel => 0.02f;
    public float mfejlichkdj => 0.6f;
    public bool kcfbnmeplil => true;
}

public sealed class PackFactory : Rf4ModBase, IRf4ContentProvider
{
    public override void OnLoad(IModContext context)
    {
        context.Chat.Register("replay", _ =>
        {
            try { context.Events.Publish(new ContentReadyEvent(ContentIndex.Empty)); }
            catch (InvalidOperationException) { return ChatCommandResult.HandledLocal("blocked"); }
            return ChatCommandResult.HandledLocal("duplicated");
        });
        context.Chat.Register("late", _ =>
        {
            try { _failed.Content!.Register("example.invalid.late", "sample", "Late"); }
            catch (ObjectDisposedException) { return ChatCommandResult.HandledLocal("disposed"); }
            return ChatCommandResult.HandledLocal("leaked");
        });
    }
    private readonly Controller _first = new();
    private readonly Controller _failed = new();
    public IRf4Mod CreatePack(string packId) => packId switch
    {
        "example.null" => null!,
        "example.self" => this,
        "example.first" or "example.reuse" => _first,
        "example.invalid" or "example.retry" => _failed,
        _ => new Controller()
    };

    private sealed class Controller : Rf4ModBase
    {
        public IContentRegistry? Content { get; private set; }

        public override void OnLoad(IModContext context)
        {
            Content = context.Content;
            var calls = 0;
            var ids = "";
            context.Events.Subscribe<ContentReadyEvent>(evt =>
            {
                calls++;
                ids = string.Join(",", evt.Index.All.Select(row => row.Id));
            });
            var name = context.ModId.Split('.').Last();
            context.Chat.Register(name, _ => ChatCommandResult.HandledLocal(context.ModId));
            context.Chat.Register("ready" + name, _ => ChatCommandResult.HandledLocal($"{calls}:{ids}"));
            if (name == "invalid") throw new InvalidDataException("invalid pack");
        }
    }
}

internal sealed class TestSession : ISessionContext
{
    public TestSession(string sessionId, string playerId)
    {
        SessionId = sessionId;
        PlayerId = playerId;
    }

    public string SessionId { get; }
    public string PlayerId { get; }
    public string ServerEndpoint => "test";
    public bool IsPrivateServer => true;
}

namespace UnityEngine
{
    public class Object : Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase
    {
        public static implicit operator bool(Object? obj) => obj != null;
        public static Object FindObjectOfType(Type type) =>
            type == typeof(RUILoadIndicator) ? new RUILoadIndicator() : null!;
    }
}

sealed class FakeAssetService : IAssetService
{
    public bool TryLoadAsset(string contentId, out object? asset)
    {
        asset = LoadAsset(contentId);
        return asset is not null;
    }

    public object? LoadAsset(string contentId) => contentId;

    public IReadOnlyList<object> LoadAllAssets(string contentId) => new[] { (object)contentId };
}

sealed class RpcTestHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

    public RpcTestHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
    {
        _responder = responder;
    }

    public string LastPath { get; private set; } = string.Empty;
    public string LastBody { get; private set; } = string.Empty;

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        LastPath = request.RequestUri?.AbsolutePath ?? string.Empty;
        LastBody = request.Content is null
            ? string.Empty
            : await request.Content.ReadAsStringAsync(cancellationToken);
        return _responder(request);
    }

    public static HttpResponseMessage JsonResponse(string json) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
        };
}

sealed class RecordingHandler : HttpMessageHandler
{
    public string? Authorization { get; private set; }
    public string Body { get; private set; } = string.Empty;
    public string LastPath { get; private set; } = string.Empty;

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        Authorization = request.Headers.Authorization?.ToString();
        LastPath = request.RequestUri?.AbsolutePath ?? string.Empty;
        Body = request.Content is null
            ? string.Empty
            : await request.Content.ReadAsStringAsync(cancellationToken);
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                """{"accepted":true,"apiVersion":"ofcm.v1","contentHash":"x","requiredCapabilities":[],"serverTime":1}""",
                System.Text.Encoding.UTF8,
                "application/json")
        };
    }
}


internal sealed class FakeCafePanel
{
    public string marketID { get; init; } = "fmarket_01";
}

internal sealed class FakeCafeAction
{
    public static FakeCafeAction __9 { get; } = new();
    public bool Opened { get; private set; }
    public void eogglkmaamn() => Opened = true;
}

internal sealed class FakeShopPanel
{
    public string storeID { get; init; } = "fishing_store_01";
    public bool Opened { get; private set; }

    public void mhpbpfjpnkh()
    {
        Opened = true;
    }
}

internal sealed class CollectingOfcmLogger : IOfcmLogger
{
    public List<string> Messages { get; } = new();

    public void Log(OfcmLogLevel level, string message, Exception? exception = null)
    {
        Messages.Add($"{level}: {message}");
    }
}

internal sealed class FakeNativePanelInterop : IGameInteropApi
{
    public FakeShopPanel Shop { get; } = new();
    public FakeCafePanel Cafe { get; } = new();
    public FakeCafeAction CafeAction => FakeCafeAction.__9;
    public Action? OnAvailabilityCheck { get; set; }
    public bool IsAvailable
    {
        get
        {
            OnAvailabilityCheck?.Invoke();
            return true;
        }
    }
    public string StatusMessage => "fake native interop";

    public IReadOnlyList<GameTypeDescriptor> FindTypes(
        string query,
        int limit = 100,
        bool includeUnity = false) => Array.Empty<GameTypeDescriptor>();

    public GameTypeDescriptor? GetType(string fullName) =>
        string.Equals(fullName, "RF4.Client.FishingScene.Shop", StringComparison.Ordinal)
            ? new GameTypeDescriptor(
                fullName,
                "Shop",
                "Assembly-CSharp",
                "FishingBaseObject",
                isValueType: false,
                isEnum: false,
                isObfuscated: false)
            : null;

    public IReadOnlyList<GameMemberDescriptor> GetMembers(string fullName) =>
        Array.Empty<GameMemberDescriptor>();

    public RawGameObjectRef? FindObject(string fullName, bool includeInactive = false) =>
        FindObjects(fullName, includeInactive).FirstOrDefault();

    public IReadOnlyList<RawGameObjectRef> FindObjects(string fullName, bool includeInactive = false) =>
        fullName switch
        {
            "RF4.Client.FishingScene.Shop" => new[]
            {
                new RawGameObjectRef(
                    "RF4.Client.FishingScene.Shop",
                    "Shop",
                    pointer: 1,
                    Shop)
            },
            "RF4.Client.FishingScene.Cafe" => new[]
            {
                new RawGameObjectRef(
                    "RF4.Client.FishingScene.Cafe",
                    "Cafe",
                    pointer: 2,
                    Cafe)
            },
            _ => Array.Empty<RawGameObjectRef>()
        };

    public object? GetStaticMember(string typeName, string memberName) =>
        TryGetStaticMember(typeName, memberName, out var value) ? value : null;

    public bool TryGetStaticMember(string typeName, string memberName, out object? value)
    {
        if (string.Equals(typeName, "RF4.Client.FishingScene.Cafe+__c", StringComparison.Ordinal) &&
            memberName is "__9" or "<>9")
        {
            value = FakeCafeAction.__9;
            return true;
        }
        value = null;
        return false;
    }

    public bool TrySetStaticMember(string typeName, string memberName, object? value) => false;
    public object? InvokeStatic(string typeName, string methodName, params object?[] arguments) => null;
    public bool TryInvokeStatic(string typeName, string methodName, out object? result, params object?[] arguments)
    {
        result = null;
        return false;
    }

    public object? GetMember(RawGameObjectRef target, string memberName) =>
        TryGetMember(target, memberName, out var value) ? value : null;

    public bool TryGetMember(RawGameObjectRef target, string memberName, out object? value)
    {
        var type = target.UnderlyingObject.GetType();
        var property = type.GetProperty(memberName);
        if (property is not null)
        {
            value = property.GetValue(target.UnderlyingObject);
            return true;
        }
        var field = type.GetField(memberName);
        if (field is not null)
        {
            value = field.GetValue(target.UnderlyingObject);
            return true;
        }
        value = null;
        return false;
    }

    public bool TrySetMember(RawGameObjectRef target, string memberName, object? value) => false;
    public object? Invoke(RawGameObjectRef target, string methodName, params object?[] arguments) =>
        TryInvoke(target, methodName, out var result, arguments) ? result : null;

    public bool TryInvoke(
        RawGameObjectRef target,
        string methodName,
        out object? result,
        params object?[] arguments)
    {
        var method = target.UnderlyingObject.GetType().GetMethod(methodName);
        if (method is null)
        {
            result = null;
            return false;
        }
        result = method.Invoke(target.UnderlyingObject, arguments);
        return true;
    }
}

internal sealed class FakeStateTransport : IModRpcTransport, IDisposable
{
    private readonly List<(string EventName, Action<ModRpcEvent> Handler)> _subscriptions = new();
    public Task<ModRpcResult>? PendingStateCall { get; set; }
    public Action<ModRpcEvent> SnapshotHandler =>
        _subscriptions.Single(item => item.EventName == "ofcm.state.snapshot").Handler;
    public string LastShelfPayload { get; private set; } = "";
    public ModRpcResult? ShelfResult { get; set; }
    public ModRpcResult? TeleportResult { get; set; }
    public string LastTeleportPayload { get; private set; } = string.Empty;
    public string LastStateSetPayload { get; private set; } = string.Empty;

    public Task<ModRpcResult> CallAsync(
        string modId,
        string method,
        string payloadJson,
        CancellationToken cancellationToken)
    {
        if (PendingStateCall is not null && method is "ofcm.state.get" or "ofcm.state.set")
        {
            return PendingStateCall;
        }
        if (method == "ofcm.shop.shelf" && ShelfResult != null)
        {
            LastShelfPayload = payloadJson;
            return Task.FromResult(ShelfResult);
        }
        if (method == "ofcm.map.teleport" && TeleportResult != null)
        {
            LastTeleportPayload = payloadJson;
            return Task.FromResult(TeleportResult);
        }
        if (string.Equals(method, "ofcm.state.get", StringComparison.Ordinal))
        {
            return Task.FromResult(new ModRpcResult(
                true,
                """{"modId":"community.example","revision":0,"state":{},"updatedAt":0}"""));
        }
        if (string.Equals(method, "ofcm.state.set", StringComparison.Ordinal))
        {
            LastStateSetPayload = payloadJson;
            return Task.FromResult(new ModRpcResult(
                true,
                """{"modId":"community.example","revision":1,"state":{"enabled":true,"level":3},"updatedAt":1}"""));
        }
        return Task.FromResult(new ModRpcResult(false, "{}", "unexpected method"));
    }

    public IDisposable Subscribe(
        string modId,
        string eventName,
        Action<ModRpcEvent> handler)
    {
        var item = (eventName, handler);
        _subscriptions.Add(item);
        return new Subscription(() => _subscriptions.Remove(item));
    }

    public void Emit(string eventName, string payloadJson)
    {
        var value = new ModRpcEvent("evt-state", "community.example", eventName, payloadJson, 1);
        foreach (var subscription in _subscriptions.ToArray())
        {
            if (string.Equals(subscription.EventName, eventName, StringComparison.Ordinal))
            {
                subscription.Handler(value);
            }
        }
    }

    public void Dispose() => _subscriptions.Clear();

    private sealed class Subscription : IDisposable
    {
        private readonly Action _dispose;
        public Subscription(Action dispose) => _dispose = dispose;
        public void Dispose() => _dispose();
    }
}

sealed class FakeAssetMeta
{
    public string? IIIIJJIIJJJIIIJJIJJIJIJIIJIIJIJIIIIJIIIIIIIJJIJ { get; } = "asset-by-meta-id";
    public string mnaoppceedb { get; } = "25034-id";
}

sealed class FakeFishCollection
{
    public static FakeFishCollection Instance { get; } = new();
    public static FakeFishCollection JJIIIJIJJJJIJIIIIJIIJIIJJIIIJJIJJJJJJIJIIJIIIJI { get; } = Instance;
}

sealed class FakePreviewWidget
{
    public string? JIIJIIIIIJJIJIJJIJJIJJJJIIJIJIIJJIJJIJJJJIJIIIJ { get; set; } = "UI/textures/Maps/preview.png";
    public string? IJJJIIJJJJIJIIJIJIJIIIJJIJIJIIJJIJIJJIIJJJJIIII { get; set; }
}

enum FakeChatLevel
{
    JIJJIJJJJIIIJJIIJJJJ = 0,
    IIJJJIIJIJJJJJJIIIJJJJIJJIJJJJIJJIIJIIJIJJJIJJI = 2
}

enum FakeChatTime
{
    IJJJIJJJJIIJIJJIIJJJIIJIIIJIJJJJJJIJIJIIIJIJIIJ = 0,
    Other = 1
}

sealed class FakeChatMessage
{
    public static FakeChatMessage JIJIJJJJIJJIIJJIJIIIIIIIJJJIIIJIIJIJIIIJIIJIIJJ(FakeChatLevel level, string text, FakeChatTime time) => new();
    public static FakeChatMessage JIJIJJJJIJJIIJJIJIIIIIIIJJJIIIJIIJIJIIIJIIJIIJJ(string text, FakeChatTime time) => new();
    public static FakeChatMessage OtherOverload(FakeChatLevel level, string text, FakeChatTime time) => new();
}


sealed class Il2CppStringArray { }


sealed class FakeTokenRpc
{
    public static FakeTokenRpc IJIJJIIIJJIJIJIJIJJIIIIJIJIJIIIJIJIJJJIIJIIIIII(Il2CppStringArray a, int b, string c, string d, bool e, FakeTokenRpc f) => new();
    public static FakeTokenRpc IJIIJJJIIJIJJJIIIJIIJIIJIJJJIJJIJIJJJJIIJJIIJII(Il2CppStringArray a, int b, string c, string d, bool e, FakeTokenRpc f) => new();
    // Look-alike decoys that must NOT match tightened 25696 criteria:
    public static FakeTokenRpc IJIJJIIIJJIJIJIJIJJIIIIJIJIJIIIJIJIJJJIIJIIIIII_Decoy(Il2CppStringArray a, int b, string c, string d, bool e) => new();
    public static FakeTokenRpc IJIIJJJIIJIJJJIIIJIIJIIJIJJJIJJIJIJJJJIIJJIIJII(int a, int b, string c, string d, bool e, FakeTokenRpc f) => new();
}


sealed class FakeTokenRpc25034
{
    public static FakeTokenRpc25034 dcekhfpjehi(string[] args, int mode, string token, string extra = "") => new();
    public FakeTokenRpc25034 InstanceHelper(string[] args, int mode, string token) => new();
}


