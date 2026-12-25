using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Rf4.Ofcm.Api;
using Rf4.Ofcm.Core;

namespace Rf4.Ofcm.BepInEx;

[BepInPlugin(PluginGuid, PluginName, OfcmApi.CurrentVersion)]
public sealed class OfcmBepInExPlugin : BasePlugin
{
    public const string PluginGuid = "community.ofcm.loader";
    public const string PluginName = "OFCM";
    public const string PrivateServerAcknowledgementVariable = "RF4_OFCM_PRIVATE_SERVER_ONLY";

    private readonly FishingEventDetector _fishingDetector = new();

    private OfcmHost? _host;
    private BepInExNativePanelService? _nativePanelService;
    private BepInExOfcmUiService? _ofcmUiService;
    private BepInExChatCommandBridge? _chatBridge;
    private BepInExContentRuntime? _contentRuntime;
    private BepInExAssetService? _assetService;
    private OfcmAssetDownloader? _assetDownloader;
    private BepInExOfcmNegotiationRunner? _negotiationRunner;
    private OfcmRpcClient? _rpcClient;
#if OFCM_RF4_25034
    private NativeWaterTravel? _waterTravel;
#endif
    private HttpClient? _rpcHttpClient;
    private BepInExRpcEventBridge? _rpcEventBridge;
    private OfcmOverlayUi? _ofcmOverlayUi;
    private BepInExOfcmUiAdapter? _ofcmUiAdapter;
    private Harmony? _tokenCaptureHarmony;
    private Harmony? _catalogCaptureHarmony;
    private Harmony? _assetOverrideHarmony;
    private Harmony? _mapCompatibilityHarmony;
    private Harmony? _mapPreviewHarmony;
    private Harmony? _fishCatalogHarmony;
    private Harmony? _startupRegionHarmony;
    private bool _probeGameApi;
    private DateTime _nextGeneralProbeUtc = DateTime.MinValue;
    private DateTime _nextFishingProbeUtc = DateTime.MinValue;
    private bool _gameReadySent;
    private bool _gameplayScene;
    private string? _lastRigType;
    private string? _lastSceneKey;
    private DateTime? _rigMissingSinceUtc;
    private PlayerStateSnapshot? _lastPlayerState;
    private PlayerProfileSnapshot? _lastPlayerProfile;
    private bool _profileAvailable;
    private DateTime? _profileMissingSinceUtc;
    private DateTime _sceneStableSinceUtc = DateTime.MinValue;
    private DateTime _nextPlayerStateLogUtc = DateTime.MinValue;
    private ISessionContext? _activeSession;
    private string _sessionEndpointLabel = "private-or-mock";
    private int _probeFailureLogged;
    private FileStream? _assemblyGuard;

    public static OfcmBepInExPlugin? Instance { get; private set; }

    public OfcmHost? Host => _host;

    public override void Load()
    {
        Instance = this;

        var enabled = Config.Bind(
            "General",
            "Enabled",
            false,
            "Loads community mods. Keep disabled unless this client only connects to rf4mock or a private server.");

        var modsDirectory = Config.Bind(
            "General",
            "ModsDirectory",
            Path.Combine("Mods", "OFCM"),
            "Mods directory relative to the game root. Paths outside the game root are rejected.");


        var enableDefaultUi = Config.Bind(
            "Ui",
            "EnableDefaultOverlay",
            true,
            "Show OFCM fallback panels for server-driven shops, interaction prompts, and notifications.");
        var enableGameProbe = Config.Bind(
            "Diagnostics",
            "EnableGameProbe",
            true,
            "Reads read-only game state after GameReady. Disable to run only the mod loader.");
        var legacyAssetLoaders = Config.Bind(
            "Diagnostics",
            "EnableLegacyGenericAssetLoaders",
            false,
            "Diagnostic only. Patching shared generic IL2CPP asset loaders can crash the game during startup or rod selection.");

        var gameVersion = Config.Bind(
            "General",
            "GameVersion",
            "4.0.25034",
            "Target RF4 client version used for manifest compatibility checks.");

        var compatibilityDirectory = Config.Bind(
            "General",
            "CompatibilityDirectory",
            ".",
            "Backend service directory relative to the game root. OFCM reads only this directory and never scans the disk.");
        var compatibilityManifest = Config.Bind(
            "General",
            "CompatibilityManifest",
            "ofcm-package.json",
            "Unified compatibility manifest relative to CompatibilityDirectory.");
        var backendBuildInfo = Config.Bind(
            "General",
            "BackendBuildInfo",
            "rf4ss-compatibility.json",
            "Backend build-info relative to CompatibilityDirectory.");

        var sessionEndpointLabel = Config.Bind(
            "Diagnostics",
            "SessionEndpointLabel",
            "private-or-mock",
            "Label exposed as ISessionContext.ServerEndpoint when the game does not expose a reliable endpoint.");

        _sessionEndpointLabel = sessionEndpointLabel.Value;

        var startupRegion = Config.Bind(
            "General",
            "StartupRegion",
            "CN",
            "Region appended as '-region <value>' when the client command line has no -region, so that double-clicking rf4_x64.exe works. Leave empty to disable.");

        var negotiateContent = Config.Bind(
            "Negotiation",
            "Enabled",
            false,
            "Submit the loaded OFCM content manifest to the configured private server after login.");
        var negotiationUrl = Config.Bind(
            "Negotiation",
            "HandshakeUrl",
            "",
            "Private-server OFCM handshake URL. Set this explicitly when Negotiation.Enabled=true.");
        var authToken = Config.Bind(
            "Negotiation",
            "AuthToken",
            "",
            "Optional manual login token for development. Leave empty to discover the game token automatically.");
        var negotiationTimeoutSeconds = Config.Bind(
            "Negotiation",
            "TimeoutSeconds",
            180,
            "Fast-retry window for login and the private server. After this window OFCM keeps retrying in the background instead of stopping.");
        var negotiationPollMilliseconds = Config.Bind(
            "Negotiation",
            "PollMilliseconds",
            500,
            "How often to look for the login token and retry the handshake.");
        var logTokenCandidates = Config.Bind(
            "Negotiation",
            "LogTokenCandidates",
            false,
            "Log token source names, lengths and SHA-256 prefixes (never the full token).");
        var serverCertificateSha256 = Config.Bind(
            "Negotiation",
            "ServerCertificateSha256",
            "",
            "Optional pinned SHA-256 fingerprint of the private server TLS certificate.");
        var allowUntrustedServerCertificate = Config.Bind(
            "Negotiation",
            "AllowUntrustedServerCertificate",
            false,
            "Allow an untrusted certificate for remote private servers. Loopback endpoints are always allowed.");

        var root = Path.GetFullPath(Paths.GameRootPath);
        var safety = OfcmSafetyPolicy.Evaluate(
            enabled.Value,
            Environment.GetEnvironmentVariable(OfcmSafetyPolicy.PrivateServerAcknowledgementVariable),
            root,
            modsDirectory.Value);

        if (!safety.Allowed)
        {
            if (safety.Failure == OfcmSafetyFailure.Disabled)
            {
                Log.LogWarning(safety.Message);
            }
            else
            {
                Log.LogError(safety.Message);
            }

            return;
        }

        if (Path.IsPathRooted(compatibilityDirectory.Value))
        {
            Log.LogError("OFCM compatibility validation blocked: CompatibilityDirectory must be relative to the game root.");
            return;
        }
        var compatibilityRoot = Path.GetFullPath(Path.Combine(root, compatibilityDirectory.Value));
        var compatibility = UnifiedCompatibilityValidator.Validate(
            compatibilityRoot,
            compatibilityManifest.Value,
            backendBuildInfo.Value,
            gameVersion.Value,
            OfcmApi.CurrentVersion);
        if (!compatibility.IsValid)
        {
            Log.LogError($"OFCM startup blocked by compatibility validation. Manifest={compatibility.ManifestPath}");
            foreach (var issue in compatibility.Issues)
                Log.LogError($"[{issue.Code}] {issue.Message} ({issue.Path})");
            return;
        }
        Log.LogInfo($"OFCM compatibility verified. Manifest={compatibility.ManifestPath}, backend={compatibility.BackendInfoPath}");

        try { _assemblyGuard = GameBaseline.OpenVerified(root, gameVersion.Value); }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Log.LogError($"OFCM cannot verify GameAssembly.dll: {error.Message}");
            return;
        }

        var resolvedModsDirectory = safety.ModsDirectory!;
        Directory.CreateDirectory(resolvedModsDirectory);
        InstallStartupRegionArgument(startupRegion.Value);
        try
        {
            var gameApi = new BepInExGameReadOnlyApi(Log);
            var gameInterop = new BepInExGameInteropApi(Log);
            _nativePanelService = new BepInExNativePanelService(gameInterop, gameApi, new BepInExOfcmLogger(Log));
            _ofcmUiService = new BepInExOfcmUiService(Log);
            _assetService = new BepInExAssetService(Log);
            if (Uri.TryCreate(negotiationUrl.Value, UriKind.Absolute, out var rpcEndpoint))
            {
                _rpcHttpClient = BepInExPrivateServerHttp.CreateClient(
                    rpcEndpoint,
                    serverCertificateSha256.Value,
                    allowUntrustedServerCertificate.Value,
                    TimeSpan.FromSeconds(15));
                _rpcClient = new OfcmRpcClient(
                    rpcEndpoint,
                    () => _negotiationRunner?.AcceptedToken?.Value,
                    _rpcHttpClient,
                    onError: message => Log.LogWarning(message),
                    onInfo: message => Log.LogInfo(message));
                _assetDownloader = new OfcmAssetDownloader(
                    rpcEndpoint,
                    serverCertificateSha256.Value,
                    allowUntrustedServerCertificate.Value,
                    () => _negotiationRunner?.AcceptedToken?.Value,
                    Log);
                _assetService.AttachDownloader(_assetDownloader);
            }
            _host = new OfcmHost(
                new OfcmHostOptions(resolvedModsDirectory)
                {
                    GameVersion = gameVersion.Value,
                    GameApi = gameApi,
                    GameInterop = gameInterop,
                    Assets = _assetService,
                    NativePanels = _nativePanelService,
                    Ui = _ofcmUiService,
                    RpcTransport = (IModRpcTransport?)_rpcClient ?? UnavailableModRpcTransport.Instance
                },
                new BepInExOfcmLogger(Log));

            var result = _host.Load();
            var final = _host.RegisteredContent;
            Log.LogInfo($"QA registry: mods={result.LoadedMods.Count} entries={final.All.Count} maps={final.ByKind("map").Count()} items={final.ByKind("item").Count()} fish={final.ByKind("fish").Count()} shops={final.ByKind("shop").Count()} unresolved={final.All.Count(v => !_host.Content.TryGet(v.Id, out var item) || item?.OwnerModId != v.OwnerModId || item.Kind != v.Kind)}");
            _assetService.Attach(_host);
            _contentRuntime = new BepInExContentRuntime(_host, Log, _assetService);
            _contentRuntime.PurchaseRequested = (shopId, itemId, quantity) =>
                _rpcClient?.CallAsync(
                    string.Empty,
                    "ofcm.shop.buy",
                    System.Text.Json.JsonSerializer.Serialize(new { shopId, itemId, quantity }),
                    CancellationToken.None) ?? Task.FromResult(
                    new ModRpcResult(false, "{}", "OFCM RPC client is unavailable."));
            _contentRuntime.ChatSendRequested = message =>
                _rpcClient?.CallAsync(
                    string.Empty,
                    "ofcm.chat.send",
                    System.Text.Json.JsonSerializer.Serialize(new { channel = "global", message }),
                    CancellationToken.None) ?? Task.FromResult(
                    new ModRpcResult(false, "{}", "OFCM RPC client is unavailable."));
            if (enableDefaultUi.Value)
            {
                _ofcmOverlayUi = AddComponent<OfcmOverlayUi>();
                _ofcmOverlayUi.GearIcon = _assetService.LoadGearIcon;
                _contentRuntime.MapMenu = _ofcmOverlayUi;
                _ofcmOverlayUi.ShopIsCurrent = shop => MapPlaceReply.MayUseShop(shop,
                    id => MapRoutes.Find(_host.Content.Maps, id), _contentRuntime.ActiveMapId);
                _ofcmOverlayUi.ShopPageRequested = (map, poi, page) =>
                    _contentRuntime.ShowTravelMessage(_contentRuntime.RequestPlace(map, poi, page));
                _ofcmUiService.AttachOverlay(_ofcmOverlayUi);
                _ofcmUiAdapter = new BepInExOfcmUiAdapter(
                    _ofcmOverlayUi,
                    message => BepInExChatCommandBridge.TryShowLocalMessage(Log, message),
                    (modId, shopId, itemId) => _rpcClient?.CallAsync(
                        modId,
                        "ofcm.shop.buy",
                        System.Text.Json.JsonSerializer.Serialize(new { shopId, itemId, quantity = 1 }),
                        CancellationToken.None) ?? Task.FromResult(
                        new ModRpcResult(false, "{}", "OFCM RPC client is unavailable.")));
                _contentRuntime.ShowUiDemo = () => _ofcmUiAdapter?.ShowDemo();
            }
            if (_rpcClient is not null)
            {
                _rpcEventBridge = new BepInExRpcEventBridge(
                    _host,
                    _rpcClient,
                    _contentRuntime,
                    _assetService,
                    _nativePanelService,
                    _ofcmUiAdapter,
                    Log);
            }
            RegisterBuiltInChatCommands(_contentRuntime);
            _chatBridge = new BepInExChatCommandBridge(_host, Log);
            _chatBridge.Install();
            InstallTokenCapture();
            InstallCatalogCapture();
            InstallAssetOverride(_assetService.LoaderPlan(legacyAssetLoaders.Value));
            InstallMapCompatibility();
            InstallMapPreview();
            InstallFishCatalog();
            Log.LogInfo($"OFCM API {OfcmApi.CurrentVersion}, game {gameVersion.Value}.");
            Log.LogInfo($"Load order ({result.LoadedMods.Count}): {string.Join(", ", result.LoadOrder)}");
            var contentManifest = _host.CreateContentManifest();
            Log.LogInfo(
                $"Registered content: {_host.Content.All.Count}, mods={contentManifest.Mods.Count}, " +
                $"capabilities={string.Join(",", contentManifest.Capabilities)}, sha256={contentManifest.Sha256}");
            if (negotiateContent.Value)
            {
                try
                {
                    var manualToken = !string.IsNullOrWhiteSpace(authToken.Value)
                        ? authToken.Value
                        : Environment.GetEnvironmentVariable("RF4_OFCM_AUTH_TOKEN");
                    _negotiationRunner = new BepInExOfcmNegotiationRunner(
                        negotiationUrl.Value,
                        manualToken,
                        contentManifest,
                        Log,
                        negotiationTimeoutSeconds.Value,
                        negotiationPollMilliseconds.Value,
                        logTokenCandidates.Value,
                        serverCertificateSha256.Value,
                        allowUntrustedServerCertificate.Value);
                    _negotiationRunner.Start();
                    if (_rpcClient is not null)
                    {
                        _contentRuntime.View?.AttachShop(_rpcClient);
#if OFCM_RF4_25034
                        _waterTravel = new NativeWaterTravel(_host.Content, _assetService, _rpcClient, _ofcmOverlayUi,
                            message => _ofcmUiService?.Notify(message), message => Log.LogInfo(message));
#endif
                    }
                    _contentRuntime.ItemBindingsReady = bindings =>
                        _negotiationRunner?.SubmitItemBindings(bindings);
                    Log.LogInfo($"OFCM negotiation started: {negotiationUrl.Value}");
                }
                catch (Exception exception)
                {
                    Log.LogError($"OFCM negotiation setup failed: {exception.Message}");
                }
            }
            Log.LogInfo(
                $"Read-only game API: state={gameApi.State}, capabilities={gameApi.Capabilities}. " +
                gameApi.StatusMessage);
            Log.LogInfo($"Raw game interop: {gameInterop.StatusMessage}");

            foreach (var issue in result.Issues)
            {
                Log.LogWarning(issue.ToString());
            }

            if (result.LoadedMods.Count == 0)
            {
                Log.LogWarning("OFCM started, but no community mods were loaded.");
            }

            _probeGameApi = enableGameProbe.Value;
            InstallGameProbe();
            Log.LogInfo(_probeGameApi
                ? "Main-thread OFCM tick enabled with game API probing."
                : "Main-thread OFCM tick enabled; game API probing is disabled by configuration.");

            AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
        }
        catch (Exception exception)
        {
            Log.LogError($"OFCM failed to initialize: {exception}");
            OfcmCatalogCapturePatch.Runtime = null;
            _host?.Dispose();
            _host = null;
        }
    }

    public override bool Unload()
    {
        _assemblyGuard?.Dispose();
        _assemblyGuard = null;
        AppDomain.CurrentDomain.ProcessExit -= OnProcessExit;
        OfcmUpdateComponent.Tick = null;
        EndCurrentSession();
        _tokenCaptureHarmony?.UnpatchSelf();
        _tokenCaptureHarmony = null;
        OfcmCatalogCapturePatch.Runtime = null;
        _catalogCaptureHarmony?.UnpatchSelf();
        _catalogCaptureHarmony = null;
        _assetOverrideHarmony?.UnpatchSelf();
        _assetOverrideHarmony = null;
        OfcmAssetOverridePatch.Service = null;
        _mapCompatibilityHarmony?.UnpatchSelf();
        _mapCompatibilityHarmony = null;
        OfcmMapCompatibilityPatch.Service = null;
        _mapPreviewHarmony?.UnpatchSelf();
        _mapPreviewHarmony = null;
        OfcmMapPreviewPatch.Service = null;
        _fishCatalogHarmony?.UnpatchSelf();
        _fishCatalogHarmony = null;
        OfcmFishCatalogPatch.Service = null;
        _startupRegionHarmony?.UnpatchSelf();
        _startupRegionHarmony = null;
        if (_contentRuntime is not null)
        {
            _contentRuntime.ItemBindingsReady = null;
            _contentRuntime.PurchaseRequested = null;
            _contentRuntime.ChatSendRequested = null;
            _contentRuntime.ShowUiDemo = null;
            if (_ofcmOverlayUi != null) _ofcmOverlayUi.ShopPageRequested = null;
            _contentRuntime.MapMenu = null;
        }
        _rpcEventBridge?.Dispose();
        _rpcEventBridge = null;
        _nativePanelService?.Dispose();
        _nativePanelService = null;
        _ofcmUiService?.Dispose();
        _ofcmUiService = null;
        _ofcmUiAdapter?.Dispose();
        _ofcmUiAdapter = null;
        if (_ofcmOverlayUi is not null)
        {
            _ofcmOverlayUi.ShopIsCurrent = null;
            _ofcmOverlayUi.GearIcon = null;
            UnityEngine.Object.Destroy(_ofcmOverlayUi);
            _ofcmOverlayUi = null;
        }
        _negotiationRunner?.Dispose();
        _negotiationRunner = null;
#if OFCM_RF4_25034
        _waterTravel?.Dispose();
        _waterTravel = null;
#endif
        _rpcClient?.Dispose();
        _rpcClient = null;
        _assetDownloader?.Dispose();
        _assetDownloader = null;
        _rpcHttpClient?.Dispose();
        _rpcHttpClient = null;
        _chatBridge?.Dispose();
        _chatBridge = null;
        _contentRuntime?.Dispose();
        _contentRuntime = null;
        _assetService?.ClearGearVisuals();
#if OFCM_RF4_25034
        _assetService?.ClearSwimmers();
#endif
        _assetService?.ClearMapViews();
        _assetService = null;
        _host?.Dispose();
        _host = null;

        if (ReferenceEquals(Instance, this))
        {
            Instance = null;
        }

        return true;
    }

    /// <summary>
    /// Called by a game adapter once the relevant Unity scene and game services are ready.
    /// </summary>
    public void NotifyGameReady() => _host?.NotifyGameReady();

    /// <summary>
    /// Called by a game adapter after a private-server or mock session is established.
    /// </summary>
    public void NotifySessionStarted(ISessionContext session)
    {
        _activeSession = session;
        _host?.StartSession(session);
    }

    /// <summary>
    /// Called by a game adapter when the current session is left or invalidated.
    /// </summary>
    public void NotifySessionEnded()
    {
        _host?.EndSession();
        _activeSession = null;
    }

    private void InstallTokenCapture()
    {
        try
        {
            var rpcType = FindLoadedType("kdnajnloahj");
            if (rpcType is null)
            {
                Log.LogWarning("OFCM token capture: kdnajnloahj type not found.");
                return;
            }

            _tokenCaptureHarmony = new Harmony("community.ofcm.negotiation");
            var prefix = new HarmonyMethod(
                typeof(OfcmTokenCapturePatch).GetMethod(
                    nameof(OfcmTokenCapturePatch.Prefix),
                    System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!);
            var patched = 0;
            foreach (var method in rpcType.GetMethods(
                         System.Reflection.BindingFlags.Public |
                         System.Reflection.BindingFlags.NonPublic |
                         System.Reflection.BindingFlags.Static))
            {
                if (!string.Equals(method.Name, "dcekhfpjehi", StringComparison.Ordinal))
                {
                    continue;
                }

                var parameters = method.GetParameters();
                if (parameters.Length >= 3 &&
                    parameters[2].ParameterType == typeof(string))
                {
                    _tokenCaptureHarmony.Patch(method, prefix: prefix);
                    patched++;
                }
            }

            Log.LogInfo($"OFCM token capture installed: target={rpcType.FullName}, patches={patched}.");
        }
        catch (Exception exception)
        {
            _tokenCaptureHarmony?.UnpatchSelf();
            _tokenCaptureHarmony = null;
            Log.LogWarning($"OFCM token capture installation failed: {exception.Message}");
        }
    }

    private void InstallCatalogCapture()
    {
        try
        {
            var catalogType = FindLoadedType("ggpihadkneh");
            if (catalogType is null)
            {
                Log.LogWarning("OFCM catalog capture: ggpihadkneh type not found.");
                return;
            }

            var method = catalogType.GetMethods(
                    System.Reflection.BindingFlags.Public |
                    System.Reflection.BindingFlags.NonPublic |
                    System.Reflection.BindingFlags.Static)
                .FirstOrDefault(candidate =>
                    candidate.Name == "nkjkfcopapo" &&
                    candidate.GetParameters().Length == 1);
            if (method is null)
            {
                Log.LogWarning("OFCM catalog capture: rebuild method not found.");
                return;
            }

            _catalogCaptureHarmony = new Harmony("community.ofcm.catalog");
            OfcmCatalogCapturePatch.Runtime = _contentRuntime;
            var prefix = new HarmonyMethod(
                typeof(OfcmCatalogCapturePatch).GetMethod(
                    nameof(OfcmCatalogCapturePatch.Prefix),
                    System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!);
            _catalogCaptureHarmony.Patch(method, prefix: prefix);
            Log.LogInfo("OFCM item catalog pre-index registration installed.");
        }
        catch (Exception exception)
        {
            OfcmCatalogCapturePatch.Runtime = null;
            _catalogCaptureHarmony?.UnpatchSelf();
            _catalogCaptureHarmony = null;
            Log.LogWarning($"OFCM item catalog capture failed: {exception.Message}");
        }
    }

    private void InstallAssetOverride(AssetLoaderPlan plan)
    {
        if (plan == default)
        {
            Log.LogInfo("OFCM asset override skipped: no loader routes.");
            return;
        }

        if (plan.Generic || plan.Resources)
            Log.LogWarning("OFCM legacy generic asset loaders enabled. Shared IL2CPP methods can cause native crashes.");
        try
        {
            var assetLoaderType = FindLoadedType("pgohfpicjjd");
            OfcmAssetOverridePatch.Service = _assetService;
            _assetOverrideHarmony = new Harmony("community.ofcm.assets");
            var patched = 0;
            if (assetLoaderType == null)
                Log.LogWarning("OFCM asset override: pgohfpicjjd type not found.");
            else
            {
                if (plan.Generic)
                {
                    patched += PatchAssetMethod(assetLoaderType, "lcoiijaoppd", true, 2,
                        nameof(OfcmAssetOverridePatch.SyncPostfix), prefix: false);
                    patched += PatchAssetMethod(assetLoaderType, "gccllnckgck", true, 2,
                        nameof(OfcmAssetOverridePatch.AsyncByIdPrefix), prefix: true);
                    patched += PatchAssetMethod(assetLoaderType, "jjflnmdjdeh", true, 3,
                        nameof(OfcmAssetOverridePatch.AsyncByBundlePrefix), prefix: true);
                    patched += PatchAssetMethod(assetLoaderType, "nnpnjehminp", true, 2,
                        nameof(OfcmAssetOverridePatch.AsyncByMetaPrefix), prefix: true);
                }
                if (plan.Metadata)
                    patched += PatchAssetMethod(assetLoaderType, "nnpnjehminp", false, 2,
                        nameof(OfcmAssetOverridePatch.AsyncByMetaNonGenericPrefix), prefix: true);
            }
            if (plan.Minimap)
            {
                try
                {
                    var mapType = FindLoadedType("MapAsset", "Assembly-CSharp");
                    var loader = mapType?.GetMethod("Load", new[] { typeof(string) });
                    if (loader == null || !loader.IsStatic || loader.IsGenericMethod || loader.ReturnType != mapType)
                        throw new MissingMethodException("MapAsset.Load(string)");
                    var prefix = AccessTools.Method(typeof(OfcmAssetOverridePatch),
                        nameof(OfcmAssetOverridePatch.MapLoadPrefix)).MakeGenericMethod(mapType!);
                    _assetOverrideHarmony.Patch(loader, prefix: new HarmonyMethod(prefix));
                    patched++;
                }
                catch (Exception ex)
                {
                    Log.LogWarning($"OFCM minimap loader unavailable: {ex.GetBaseException().Message}");
                }
            }
            var resourcesType = plan.Resources ? FindLoadedType("Resources", "UnityEngine.CoreModule") : null;
            if (resourcesType is not null)
            {
                patched += PatchAssetMethod(
                    resourcesType,
                    "Load",
                    generic: true,
                    parameterCount: 1,
                    nameof(OfcmAssetOverridePatch.ResourcesLoadPrefix),
                    prefix: true);
            }

#if OFCM_RF4_25034
            if (_assetService!.HasFishModels) _assetService.InstallFishFactory(_assetOverrideHarmony);
#endif
            if (patched == 0 && !_assetOverrideHarmony.GetPatchedMethods().Any())
            {
                throw new InvalidOperationException("no known asset loading methods were found.");
            }

            Log.LogInfo($"OFCM asset override installed: {patched} loader method(s). {plan}");
        }
        catch (Exception exception)
        {
            Log.LogWarning("OFCM equipment loader unavailable: " + exception.GetBaseException().Message);
        }
    }

    private int PatchAssetMethod(
        Type assetLoaderType,
        string methodName,
        bool generic,
        int parameterCount,
        string patchMethodName,
        bool prefix)
    {
        var target = FindStaticMethod(assetLoaderType, methodName, generic, parameterCount);
        if (target is null)
        {
            Log.LogWarning($"OFCM asset override: {assetLoaderType.Name}.{methodName} was not found.");
            return 0;
        }

        var patchMethod = typeof(OfcmAssetOverridePatch).GetMethod(
            patchMethodName,
            System.Reflection.BindingFlags.Static |
            System.Reflection.BindingFlags.NonPublic);
        if (patchMethod is null)
        {
            throw new MissingMethodException(typeof(OfcmAssetOverridePatch).FullName, patchMethodName);
        }

        // Harmony needs a concrete signature. Only bind the asset types this service handles.
        var types = generic
            ? (assetLoaderType.Name == "Resources" ? new[] { "MapAsset", "PaperMapAsset" }
                : new[] { "FishFamilyAsset", "FishAsset", "PaperMapAsset" }
                    .Concat(_assetService!.GearComponents).ToArray())
            : new[] { string.Empty };
        var installed = 0;
        foreach (var name in types)
        {
            try
            {
                var type = generic ? FindLoadedType(name, "Assembly-CSharp") : null;
                if (generic && type == null)
                {
                    Log.LogWarning($"OFCM asset override: missing component type {name} for {methodName}.");
                    continue;
                }
                var method = generic ? target.MakeGenericMethod(type!) : target;
                var patch = generic ? patchMethod.MakeGenericMethod(type!) : patchMethod;
                var harmonyMethod = new HarmonyMethod(patch);
                if (prefix)
                    _assetOverrideHarmony!.Patch(method, prefix: harmonyMethod);
                else
                    _assetOverrideHarmony!.Patch(method, postfix: harmonyMethod);
                installed++;
            }
            catch (Exception exception)
            {
                Log.LogWarning($"OFCM asset override {assetLoaderType.Name}.{methodName} {name} failed: " +
                    exception.GetBaseException().Message);
            }
        }
        return installed;
    }

    private void InstallMapCompatibility()
    {
        if (_assetService is null)
        {
            return;
        }

        try
        {
            var sceneType = FindLoadedType("chjdjiohcbo");
            if (sceneType is null)
            {
                Log.LogWarning("OFCM map compatibility: chjdjiohcbo type not found.");
                return;
            }

            OfcmMapCompatibilityPatch.Service = _assetService;
            _mapCompatibilityHarmony = new Harmony("community.ofcm.maps");
            var patched = 0;
            patched += PatchMapMethod(
                sceneType,
                "hpkjgmkmkdf",
                nameof(OfcmMapCompatibilityPatch.ValidScenePostfix));
            patched += PatchMapMethod(
                sceneType,
                "aeeldfdmmhb",
                nameof(OfcmMapCompatibilityPatch.SceneListPostfix));
            patched += PatchMapMethod(
                sceneType,
                "mfmfphahkne",
                nameof(OfcmMapCompatibilityPatch.NewOceanPostfix));
            if (patched == 0)
            {
                throw new InvalidOperationException("no known map compatibility methods were found.");
            }

            Log.LogInfo($"OFCM map compatibility installed: {patched} scene check(s).");
            try
            {
                _assetService.TryInjectMapCatalog();
            }
            catch (Exception exception)
            {
                Log.LogWarning($"OFCM map catalog injection failed: {exception.GetBaseException().Message}");
            }
        }
        catch (Exception exception)
        {
            SafeUnpatch(_mapCompatibilityHarmony, "map compatibility");
            _mapCompatibilityHarmony = null;
            OfcmMapCompatibilityPatch.Service = null;
            Log.LogWarning($"OFCM map compatibility installation failed: {exception.Message}");
        }
    }

    private int PatchMapMethod(Type sceneType, string methodName, string patchMethodName)
    {
        var target = FindStaticMethod(sceneType, methodName, generic: false, parameterCount: 1);
        if (target is null)
        {
            Log.LogWarning($"OFCM map compatibility: {sceneType.Name}.{methodName} was not found.");
            return 0;
        }

        var patchMethod = typeof(OfcmMapCompatibilityPatch).GetMethod(
            patchMethodName,
            System.Reflection.BindingFlags.Static |
            System.Reflection.BindingFlags.NonPublic);
        if (patchMethod is null)
        {
            throw new MissingMethodException(typeof(OfcmMapCompatibilityPatch).FullName, patchMethodName);
        }

        try
        {
            _mapCompatibilityHarmony!.Patch(target, postfix: new HarmonyMethod(patchMethod));
        }
        catch (Exception exception)
        {
            Log.LogWarning(
                $"OFCM map compatibility: {sceneType.Name}.{methodName} patch failed: " +
                exception.GetBaseException().Message);
            return 0;
        }
        Log.LogInfo($"OFCM map compatibility postfix installed: {sceneType.Name}.{methodName}.");
        return 1;
    }

    private void InstallMapPreview()
    {
        if (_assetService is null || _host is null ||
            !_host.Content.Maps.Any(map =>
                MapViews.ForMap(map).PreviewAssetId is not null ||
                !string.IsNullOrWhiteSpace(map.ThumbnailAssetId)))
        {
            return;
        }

        try
        {
            var widgetType = FindLoadedType("RUIAsyncTextureWidget", "Assembly-CSharp");
            var method = widgetType?.GetMethod(
                "OnInvalidate",
                System.Reflection.BindingFlags.Public |
                System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance,
                binder: null,
                types: Type.EmptyTypes,
                modifiers: null);
            if (widgetType is null || method is null)
            {
                Log.LogWarning("OFCM map preview: RUIAsyncTextureWidget.OnInvalidate() not found.");
                return;
            }

            OfcmMapPreviewPatch.Service = _assetService;
            _mapPreviewHarmony = new Harmony("community.ofcm.map-preview");
            var prefix = typeof(OfcmMapPreviewPatch).GetMethod(
                nameof(OfcmMapPreviewPatch.InvalidatePrefix),
                System.Reflection.BindingFlags.Static |
                System.Reflection.BindingFlags.NonPublic);
            if (prefix is null)
            {
                throw new MissingMethodException(
                    typeof(OfcmMapPreviewPatch).FullName,
                    nameof(OfcmMapPreviewPatch.InvalidatePrefix));
            }

            _mapPreviewHarmony.Patch(method, prefix: new HarmonyMethod(prefix));
            Log.LogInfo("OFCM map preview hook installed: RUIAsyncTextureWidget.OnInvalidate.");
        }
        catch (Exception exception)
        {
            SafeUnpatch(_mapPreviewHarmony, "map preview");
            _mapPreviewHarmony = null;
            OfcmMapPreviewPatch.Service = null;
            Log.LogWarning($"OFCM map preview installation failed: {exception.Message}");
        }
    }

    private void InstallFishCatalog()
    {
        if (_assetService is null)
        {
            return;
        }

        try
        {
            var collectionType = FindLoadedType("FishAssetCollection");
            var awake = collectionType?.GetMethod(
                "Awake",
                System.Reflection.BindingFlags.Public |
                System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance,
                binder: null,
                types: Type.EmptyTypes,
                modifiers: null);
            if (collectionType is null || awake is null)
            {
                Log.LogWarning("OFCM fish catalog: FishAssetCollection.Awake() not found.");
                return;
            }

            OfcmFishCatalogPatch.Service = _assetService;
            _fishCatalogHarmony = new Harmony("community.ofcm.fish-catalog");
            var postfix = typeof(OfcmFishCatalogPatch).GetMethod(
                nameof(OfcmFishCatalogPatch.AwakePostfix),
                System.Reflection.BindingFlags.Static |
                System.Reflection.BindingFlags.NonPublic);
            if (postfix is null)
            {
                throw new MissingMethodException(
                    typeof(OfcmFishCatalogPatch).FullName,
                    nameof(OfcmFishCatalogPatch.AwakePostfix));
            }

            _fishCatalogHarmony.Patch(awake, postfix: new HarmonyMethod(postfix));
            Log.LogInfo("OFCM fish catalog injection installed.");
        }
        catch (Exception exception)
        {
            SafeUnpatch(_fishCatalogHarmony, "fish catalog");
            _fishCatalogHarmony = null;
            OfcmFishCatalogPatch.Service = null;
            Log.LogWarning($"OFCM fish catalog installation failed: {exception.Message}");
        }
    }

    private void SafeUnpatch(Harmony? harmony, string component)
    {
        if (harmony is null)
        {
            return;
        }

        try
        {
            harmony.UnpatchSelf();
        }
        catch (Exception exception)
        {
            // HarmonyX can throw while rolling back a failed generic IL2CPP patch.
            // Do not let cleanup failure abort the rest of OFCM initialization.
            Log.LogWarning(
                $"OFCM {component} unpatch failed: {exception.GetBaseException().Message}");
        }
    }

    private static System.Reflection.MethodInfo? FindStaticMethod(
        Type type,
        string name,
        bool generic,
        int parameterCount) =>
        type.GetMethods(
                System.Reflection.BindingFlags.Public |
                System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Static)
            .FirstOrDefault(candidate =>
                candidate.Name == name &&
                candidate.IsGenericMethodDefinition == generic &&
                candidate.GetParameters().Length == parameterCount);

    private void InstallStartupRegionArgument(string region)
    {
        if (string.IsNullOrWhiteSpace(region))
        {
            Log.LogInfo("StartupRegion is empty; the startup region argument patch is skipped.");
            return;
        }

        OfcmStartupRegionPatch.Region = region.Trim();
        try
        {
            var environmentType = FindLoadedType("Environment", "Il2Cppmscorlib");
            var method = environmentType?.GetMethod(
                "GetCommandLineArgs",
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static,
                null,
                Type.EmptyTypes,
                null);
            if (method is null)
            {
                Log.LogWarning("Startup region patch: il2cpp Environment.GetCommandLineArgs was not found.");
                return;
            }

            var postfix = new HarmonyMethod(
                typeof(OfcmStartupRegionPatch).GetMethod(
                    nameof(OfcmStartupRegionPatch.GetCommandLineArgsPostfix),
                    System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!);
            _startupRegionHarmony = new Harmony("community.ofcm.startup-region");
            _startupRegionHarmony.Patch(method, postfix: postfix);
            Log.LogInfo(
                $"Startup region patch installed: missing {OfcmStartupRegionPatch.RegionArgument} becomes {OfcmStartupRegionPatch.Region}.");
        }
        catch (Exception exception)
        {
            Log.LogWarning($"Startup region patch failed to install: {exception.Message}");
        }
    }

    private static Type? FindLoadedType(string name, string? assemblyName = null)
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assemblyName is not null &&
                !string.Equals(assembly.GetName().Name, assemblyName, StringComparison.Ordinal))
            {
                continue;
            }

            try
            {
                var match = assembly.GetTypes().FirstOrDefault(type => type.Name == name);
                if (match is not null)
                {
                    return match;
                }
            }
            catch (System.Reflection.ReflectionTypeLoadException exception)
            {
                var match = exception.Types.FirstOrDefault(type => type?.Name == name);
                if (match is not null)
                {
                    return match;
                }
            }
            catch
            {
                // ignore unrelated dynamic assemblies
            }
        }

        return null;
    }

    private void InstallGameProbe()
    {
        try
        {
            OfcmUpdateComponent.Tick = TickOfcm;
            AddComponent<OfcmUpdateComponent>();
            Log.LogInfo("OFCM main-thread tick installed as Unity MonoBehaviour component.");
        }
        catch (Exception exception)
        {
            OfcmUpdateComponent.Tick = null;
            Log.LogWarning($"OFCM main-thread tick installation failed: {exception}");
        }
    }

    private void TickOfcm()
    {
        _negotiationRunner?.RefreshTokenCache();
        _contentRuntime?.Tick();
        _rpcEventBridge?.DrainMainThread();
        _contentRuntime?.TickMapTravel();
        _contentRuntime?.View?.TickShop(_negotiationRunner?.AcceptedToken is not null);
#if OFCM_RF4_25034
        _waterTravel?.Tick(_negotiationRunner?.AcceptedToken is not null);
#endif
        _nativePanelService?.DrainMainThread();
        _ofcmUiService?.DrainMainThread();
        try
        {
            _assetService?.TryInjectFishCatalog();
            _assetService?.TryInjectMapCatalog();
        }
        catch (Exception exception)
        {
            Log.LogWarning($"OFCM catalog maintenance failed: {exception.GetBaseException().Message}");
        }
        _host?.Tick();
        if (_probeGameApi)
        {
            ProbeGameApi();
        }
    }

    private void ProbeGameApi()
    {
        if (_host is null)
        {
            return;
        }

        var now = DateTime.UtcNow;
        if (!_gameReadySent)
        {
            _gameReadySent = true;
            _host.NotifyGameReady();
            Log.LogInfo("Game API probe fired: game ready.");
        }

        try
        {
            if (now >= _nextGeneralProbeUtc)
            {
                _nextGeneralProbeUtc = now.AddSeconds(1);
                ProbeGeneralState(now);
            }

            if (_gameplayScene &&
                (now - _sceneStableSinceUtc).TotalSeconds >= 2.0 &&
                now >= _nextFishingProbeUtc)
            {
                _nextFishingProbeUtc = now.AddMilliseconds(250);
                ProbeFishingState(now);
            }
        }
        catch (Exception exception)
        {
            if (Interlocked.Exchange(ref _probeFailureLogged, 1) == 0)
            {
                Log.LogWarning($"Game API probe read failed: {exception}");
            }
        }
    }

    private void ProbeGeneralState(DateTime now)
    {
        var host = _host!;

        if (host.GameApi.TryGetPlayerState(out var player) && player is not null)
        {
            var changed = _lastPlayerState is null || PlayerStateChanged(_lastPlayerState, player);
            if (changed || now >= _nextPlayerStateLogUtc)
            {
                Log.LogInfo(
                    $"Player state: energy={player.Energy:F4}, satiety={player.Satiety:F4}, " +
                    $"comfort={player.Comfort:F4}, luck={player.Luck?.ToString("F4") ?? "n/a"}.");
                _nextPlayerStateLogUtc = now.AddSeconds(30);
            }

            if (changed)
            {
                _lastPlayerState = player;
                host.Publish(new PlayerStateChangedEvent(player));
            }
        }

        if (host.GameApi.TryGetPlayerProfile(out var profile) && profile is not null)
        {
            _profileAvailable = true;
            _profileMissingSinceUtc = null;
            if (_lastPlayerProfile is null || ProfileChanged(_lastPlayerProfile, profile))
            {
                _lastPlayerProfile = profile;
                Log.LogInfo(
                    $"Player profile: guid={profile.PlayerGuid}, nickname={profile.Nickname ?? "n/a"}, " +
                    $"map={profile.CurrentMapKey ?? "n/a"}.");
                host.Publish(new PlayerProfileChangedEvent(profile));
            }
        }
        else
        {
            _profileAvailable = false;
            _profileMissingSinceUtc ??= now;
        }

        SceneSnapshot? scene = null;
        if (host.GameApi.TryGetScene(out scene) && scene is not null)
        {
            var sceneKey = $"{scene.Name}|{scene.Path}|{scene.BuildIndex}";
            if (!string.Equals(_lastSceneKey, sceneKey, StringComparison.Ordinal))
            {
                _lastSceneKey = sceneKey;
                _sceneStableSinceUtc = now;
                _ofcmOverlayUi?.RetireDepartedShop();
                host.Publish(new SceneChangedEvent(scene));
            }
        }

        _gameplayScene = scene is not null &&
                         scene.Name.StartsWith("level_", StringComparison.OrdinalIgnoreCase);

        UpdateSession(scene);
        if (!_gameplayScene)
        {
            ResetFishingState();
        }
    }

    private void ProbeFishingState(DateTime now)
    {
        var host = _host!;
        if (host.GameApi.TryGetRigState(out var rig) && rig is not null)
        {
            _rigMissingSinceUtc = null;
            if (!string.Equals(_lastRigType, rig.RigType, StringComparison.Ordinal))
            {
                _lastRigType = rig.RigType;
                Log.LogInfo($"Current fishing set: {rig.RigType}.");
                host.Publish(new RigChangedEvent(rig));
            }

            PublishFishingSignals(_fishingDetector.Observe(rig));
            return;
        }

        _rigMissingSinceUtc ??= now;
        if ((now - _rigMissingSinceUtc.Value).TotalSeconds < 1.0)
        {
            return;
        }

        if (_lastRigType is not null)
        {
            _lastRigType = null;
            host.Publish(new RigChangedEvent(null));
        }

        PublishFishingSignals(_fishingDetector.Observe(null));
    }

    private void PublishFishingSignals(IReadOnlyList<FishingSignal> signals)
    {
        var host = _host!;
        foreach (var signal in signals)
        {
            switch (signal.Kind)
            {
                case FishingSignalKind.PhaseChanged when signal.Rig is not null:
                    Log.LogInfo(
                        $"Fishing phase: {signal.PreviousPhase} -> {signal.Phase}, " +
                        $"load={FormatLoad(signal.Rig)}.");
                    host.Publish(new FishingStateChangedEvent(signal.PreviousPhase, signal.Rig));
                    break;
                case FishingSignalKind.Bite when signal.Rig is not null:
                    Log.LogInfo($"Bite detected on {signal.Rig.RigType}, load={FormatLoad(signal.Rig)}.");
                    host.Publish(new BiteEvent(signal.Rig));
                    break;
                case FishingSignalKind.FightStarted when signal.Rig is not null:
                    Log.LogInfo(
                        $"Fight started on {signal.Rig.RigType}, load={FormatLoad(signal.Rig)}.");
                    host.Publish(new FightStartedEvent(signal.Rig));
                    break;
                case FishingSignalKind.RoundEnded:
                    Log.LogInfo(
                        $"Fishing round ended: peak={FormatLoad(signal.PeakLoad, signal.PeakLoadRatio)}, " +
                        $"duration={signal.Duration.TotalSeconds:F1}s.");
                    host.Publish(new FishingRoundEndedEvent(
                        signal.Rig,
                        signal.PeakLoad,
                        signal.PeakLoadRatio,
                        signal.Duration,
                        signal.CapturedAt));
                    break;
            }
        }
    }

    private void UpdateSession(SceneSnapshot? scene)
    {
        var host = _host!;
        var profile = _profileAvailable ? _lastPlayerProfile : null;
        var stable = (DateTime.UtcNow - _sceneStableSinceUtc).TotalSeconds >= 2.0;

        if (!_gameplayScene)
        {
            EndCurrentSession();
            return;
        }

        if (_activeSession is not null && profile is null &&
            _profileMissingSinceUtc.HasValue &&
            (DateTime.UtcNow - _profileMissingSinceUtc.Value).TotalSeconds >= 3.0)
        {
            EndCurrentSession();
            return;
        }

        if (_activeSession is not null &&
            profile is not null &&
            !string.Equals(_activeSession.PlayerId, profile.PlayerGuid, StringComparison.Ordinal))
        {
            EndCurrentSession();
        }

        if (!stable || profile is null || !IsValidPlayerGuid(profile.PlayerGuid))
        {
            return;
        }

        if (_activeSession is not null)
        {
            return;
        }

        var session = new BepInExSessionContext(
            profile.PlayerGuid,
            profile.PlayerGuid,
            _sessionEndpointLabel);
        _activeSession = session;
        host.StartSession(session);
        Log.LogInfo(
            $"Session started: player={session.PlayerId}, scene={scene?.Name ?? "n/a"}, " +
            $"map={profile.CurrentMapKey ?? "n/a"}, endpoint={session.ServerEndpoint}.");
    }

    private void EndCurrentSession()
    {
        if (_activeSession is null)
        {
            return;
        }

        var session = _activeSession;
        _contentRuntime?.View?.ClearShop();
#if OFCM_RF4_25034
        _waterTravel?.Detach();
#endif
        _activeSession = null;
        _host?.EndSession();
        Log.LogInfo($"Session ended: player={session.PlayerId}.");
    }

    private void ResetFishingState()
    {
        var host = _host;
        if (host is null)
        {
            return;
        }

        if (_lastRigType is not null)
        {
            _lastRigType = null;
            host.Publish(new RigChangedEvent(null));
        }

        _rigMissingSinceUtc = null;
        PublishFishingSignals(_fishingDetector.Observe(null));
    }

    private static bool IsValidPlayerGuid(string playerGuid) =>
        Guid.TryParse(playerGuid, out var parsed) && parsed != Guid.Empty;

    private static string FormatLoad(RigStateSnapshot rig) =>
        FormatLoad(rig.CurrentLoad, rig.LoadRatio);

    private static string FormatLoad(float? load, float? ratio)
    {
        var loadText = load?.ToString("F4") ?? "n/a";
        var ratioText = ratio.HasValue ? $"{ratio.Value:P0}" : "n/a";
        return $"current={loadText}, ratio={ratioText}";
    }

    private static bool ProfileChanged(PlayerProfileSnapshot previous, PlayerProfileSnapshot current) =>
        !string.Equals(previous.PlayerGuid, current.PlayerGuid, StringComparison.Ordinal) ||
        !string.Equals(previous.Nickname, current.Nickname, StringComparison.Ordinal) ||
        !string.Equals(previous.Avatar, current.Avatar, StringComparison.Ordinal) ||
        !string.Equals(previous.CurrentMapKey, current.CurrentMapKey, StringComparison.Ordinal);

    private static bool PlayerStateChanged(PlayerStateSnapshot previous, PlayerStateSnapshot current) =>
        Math.Abs(previous.Energy - current.Energy) > 0.0001f ||
        Math.Abs(previous.Satiety - current.Satiety) > 0.0001f ||
        Math.Abs(previous.Comfort - current.Comfort) > 0.0001f ||
        NullableFloatChanged(previous.Luck, current.Luck);

    private static bool NullableFloatChanged(float? previous, float? current) =>
        previous.HasValue != current.HasValue ||
        (previous.HasValue && current.HasValue && Math.Abs(previous.Value - current.Value) > 0.0001f);

    private void RegisterBuiltInChatCommands(BepInExContentRuntime contentRuntime)
    {
        _host!.Chat.Register(
            "ofcm",
            contentRuntime.ExecuteOfcmCommand,
            "List OFCM content and commands.",
            usage: "!ofcm [items|maps|places|shops|commands]");
        _host.Chat.Register(
            "map",
            contentRuntime.ExecuteMapCommand,
            "Browse OFCM maps or travel by map ID or key.",
            usage: "!map [map-id-or-key] [spot]");
    }

    private void OnProcessExit(object? sender, EventArgs eventArgs)
    {
        EndCurrentSession();
        _chatBridge?.Dispose();
        _chatBridge = null;
        _contentRuntime?.Dispose();
        _contentRuntime = null;
        _host?.Dispose();
        _host = null;
    }
}

internal sealed class BepInExSessionContext : ISessionContext
{
    public BepInExSessionContext(string sessionId, string playerId, string serverEndpoint)
    {
        SessionId = sessionId;
        PlayerId = playerId;
        ServerEndpoint = serverEndpoint;
    }

    public string SessionId { get; }
    public string PlayerId { get; }
    public string ServerEndpoint { get; }
    public bool IsPrivateServer => true;
}

internal sealed class BepInExOfcmLogger : IOfcmLogger
{
    private readonly ManualLogSource _log;

    public BepInExOfcmLogger(ManualLogSource log)
    {
        _log = log;
    }

    public void Log(OfcmLogLevel level, string message, Exception? exception = null)
    {
        switch (level)
        {
            case OfcmLogLevel.Debug:
                _log.LogDebug(message);
                break;
            case OfcmLogLevel.Information:
                _log.LogInfo(message);
                break;
            case OfcmLogLevel.Warning:
                _log.LogWarning(message);
                break;
            case OfcmLogLevel.Error:
                _log.LogError(message);
                break;
            default:
                _log.LogInfo(message);
                break;
        }

        if (exception is not null)
        {
            _log.LogError(exception);
        }
    }
}


