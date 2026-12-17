using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

public sealed class OfcmHostOptions
{
    public OfcmHostOptions(string modsDirectory)
    {
        if (string.IsNullOrWhiteSpace(modsDirectory))
        {
            throw new ArgumentException("Mods directory is required.", nameof(modsDirectory));
        }

        ModsDirectory = Path.GetFullPath(modsDirectory);
    }

    public string ModsDirectory { get; }
    public string GameVersion { get; init; } = "4.0.25034";
    public Version ApiVersion { get; init; } = OfcmApi.ParsedVersion;
    public IGameReadOnlyApi GameApi { get; init; } = UnavailableGameReadOnlyApi.Instance;
    public IGameInteropApi GameInterop { get; init; } = UnavailableGameInteropApi.Instance;
    public IAssetService Assets { get; init; } = UnavailableAssetService.Instance;
    public INativePanelService NativePanels { get; init; } = UnavailableNativePanelService.Instance;
    public IOfcmUiService Ui { get; init; } = UnavailableOfcmUiService.Instance;
    public IModRpcTransport RpcTransport { get; init; } = UnavailableModRpcTransport.Instance;
}

public sealed class LoadedModInfo
{
    public LoadedModInfo(ModManifest manifest, IRf4Mod? instance)
    {
        Manifest = manifest;
        Instance = instance;
    }

    public ModManifest Manifest { get; }
    public IRf4Mod? Instance { get; }
}

public sealed class OfcmLoadResult
{
    public OfcmLoadResult(IReadOnlyList<LoadedModInfo> loadedMods, IReadOnlyList<OfcmIssue> issues)
    {
        LoadedMods = loadedMods;
        Issues = issues;
    }

    public IReadOnlyList<LoadedModInfo> LoadedMods { get; }
    public IReadOnlyList<OfcmIssue> Issues { get; }
    public bool HasIssues => Issues.Count > 0;
    public IReadOnlyList<string> LoadOrder => LoadedMods.Select(mod => mod.Manifest.Id).ToList();
}

public sealed class OfcmHost : IDisposable
{
    private readonly OfcmHostOptions _options;
    private readonly IOfcmLogger _logger;
    private readonly ContentRegistry _contentRegistry;
    private readonly ChatCommandRegistry _chatRegistry;
    private readonly GameEventBus _eventBus;
    private readonly MapRuntimeService _mapRuntime;
    private readonly INativePanelService _nativePanels;
    private readonly IOfcmUiService _ui;
    private readonly List<LoadedMod> _loaded = new();
    private ISessionContext? _activeSession;
    private bool _loadedOnce;
    private bool _disposed;

    public OfcmHost(OfcmHostOptions options, IOfcmLogger? logger = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? NullOfcmLogger.Instance;
        _contentRegistry = new ContentRegistry();
        _chatRegistry = new ChatCommandRegistry();
        _eventBus = new GameEventBus(_logger);
        _nativePanels = options.NativePanels;
        _ui = options.Ui;
        _mapRuntime = new MapRuntimeService(_contentRegistry, _eventBus, _logger, _options.RpcTransport);
    }

    public IContentCatalog Content => _contentRegistry;
    public ContentIndex RegisteredContent { get; private set; } = ContentIndex.Empty;
    public IMapRuntimeService Maps => _mapRuntime;
    public INativePanelService NativePanels => _nativePanels;
    public IOfcmUiService Ui => _ui;
    public IChatCommandRegistry Chat => _chatRegistry;
    public string ModsDirectory => _options.ModsDirectory;
    public string GameVersion => _options.GameVersion;
    public IReadOnlyDictionary<string, string> ModDirectories =>
        _loaded.ToDictionary(
            loaded => loaded.Manifest.Id,
            loaded => loaded.Manifest.DirectoryPath,
            StringComparer.Ordinal);
    public IGameReadOnlyApi GameApi => _options.GameApi;
    public IGameInteropApi GameInterop => _options.GameInterop;
    public IAssetService Assets => _options.Assets;
    public IModRpcTransport RpcTransport => _options.RpcTransport;
    public ISessionContext? ActiveSession => _activeSession;
    internal IEnumerable<ScopedModStateService> StateServices =>
        _loaded.Select(mod => (ScopedModStateService)mod.Context.State);

    public string? GetContentDirectory(string contentId)
    {
        if (!Content.TryGet(contentId, out var entry) || entry is null) return null;
        return _loaded.FirstOrDefault(mod => mod.Manifest.Id == entry.OwnerModId)?.Manifest.DirectoryPath;
    }

    public OfcmLoadResult Load()
    {
        ThrowIfDisposed();
        if (_loadedOnce)
        {
            throw new InvalidOperationException("OfcmHost.Load can only be called once.");
        }

        _loadedOnce = true;
        var issues = new List<OfcmIssue>();
        var discovery = ModDiscovery.Discover(_options.ModsDirectory);
        issues.AddRange(discovery.Issues);
        var disabledModIds = ModControlFile.LoadDisabledModIds(_options.ModsDirectory);
        var effectiveManifests = discovery.Manifests
            .Select(manifest => disabledModIds.Contains(manifest.Id)
                ? manifest.WithEnabled(false)
                : manifest)
            .ToList();

        var resolution = ContentPreflight.Inspect(new DependencyResolver().Resolve(
            effectiveManifests,
            _options.GameVersion,
            _options.ApiVersion));
        issues.AddRange(resolution.Issues);

        _logger.Info(
            $"Resolved {resolution.Ordered.Count} loadable mod(s) for game " +
            $"{_options.GameVersion}, API {_options.ApiVersion}.");

        var failed = new HashSet<string>(StringComparer.Ordinal);
        // Include controllers whose OnLoad failed: a disposed context cannot be rebound.
        var instances = new HashSet<IRf4Mod>(ReferenceEqualityComparer.Instance);
        foreach (var manifest in resolution.Ordered)
        {
            var missing = manifest.Dependencies.FirstOrDefault(failed.Contains);
            if (missing != null)
            {
                failed.Add(manifest.Id);
                issues.Add(new OfcmIssue("dependency", $"Dependency '{missing}' failed to load.", manifest.Id));
                continue;
            }
            ModContext? context = null;
            try
            {
                context = new ModContext(
                    manifest,
                    _logger,
                    _contentRegistry,
                    _chatRegistry,
                    _eventBus,
                    _options.GameApi,
                    _options.GameInterop,
                    _options.Assets,
                    _options.RpcTransport,
                    _mapRuntime,
                    _nativePanels,
                    _ui);
                ContentFileLoader.Load(_contentRegistry, manifest);
                _contentRegistry.ValidateFishProviders(manifest);
                _contentRegistry.ValidateOwnerReferences(manifest.Id);
                var instance = CreateInstance(manifest, context);
                if (instance != null && !instances.Add(instance))
                    throw new InvalidOperationException($"'{manifest.Id}' requires a fresh mod instance.");
                instance?.OnLoad(context);
                if (instance != null)
                {
                    _contentRegistry.ValidateOwnerReferences(manifest.Id);
                    _contentRegistry.ValidateFishProviders(manifest);
                }
                _ = RuntimeFeatures.Resolve(manifest, _contentRegistry.All);
                _loaded.Add(new LoadedMod(manifest, instance, context));
                _logger.Info($"[{manifest.Id}] loaded {manifest.Version}.");
            }
            catch (Exception exception)
            {
                failed.Add(manifest.Id);
                context?.Dispose();
                var issue = new OfcmIssue(
                    "load",
                    $"Failed to load mod: {exception.Message}",
                    manifest.Id,
                    exception);
                issues.Add(issue);
                _logger.Error(issue.ToString(), exception);
            }
        }

        // Entry points may register more definitions or fail after preflight.
        // Let every observer see the same final owners, regardless of load order.
        RegisteredContent = new ContentIndex(_contentRegistry.All);
        _eventBus.Publish(new ContentReadyEvent(RegisteredContent));
        return new OfcmLoadResult(
            _loaded.Select(mod => new LoadedModInfo(mod.Manifest, mod.Instance)).ToList(),
            issues);
    }

    private IRf4Mod? CreateInstance(ModManifest manifest, ModContext context)
    {
        if (manifest.Client?.ContentProvider is not { } providerId)
            return ModEntryLoader.LoadInstance(manifest, context);

        var provider = _loaded.SingleOrDefault(m => m.Manifest.Id == providerId);
        if (provider?.Manifest.Runtime != ModRuntimeKinds.Managed ||
            provider.Instance is not IRf4ContentProvider factory)
            throw new InvalidOperationException($"'{providerId}' does not provide declarative pack controllers.");
        return factory.CreatePack(manifest.Id)
            ?? throw new InvalidOperationException($"'{providerId}' returned no controller for '{manifest.Id}'.");
    }

    public void Tick()
    {
        ThrowIfDisposed();
        foreach (var loaded in _loaded)
        {
            ((ScopedModStateService)loaded.Context.State).DrainMainThread();
        }
    }
    public void NotifyGameReady()
    {
        ThrowIfDisposed();
        foreach (var loaded in _loaded)
        {
            try
            {
                loaded.Instance?.OnGameReady();
            }
            catch (Exception exception)
            {
                _logger.Error($"[{loaded.Manifest.Id}] OnGameReady failed.", exception);
            }
        }
    }

    public void Publish<TEvent>(TEvent gameEvent) where TEvent : class
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(gameEvent);
        _eventBus.Publish(gameEvent);
    }

    public OfcmContentManifest CreateContentManifest() =>
        ContentManifestBuilder.Build(
            _contentRegistry,
            _chatRegistry,
            _loaded.Select(mod => new LoadedModInfo(mod.Manifest, mod.Instance)).ToList());

    public bool TryExecuteChatCommand(
        string input,
        out ChatCommandContext? context,
        out ChatCommandResult? result)
    {
        ThrowIfDisposed();
        var handled = _chatRegistry.TryExecute(input, _activeSession, out context, out result);
        if (handled && context is not null && result is not null)
        {
            _eventBus.Publish(new ChatCommandExecutedEvent(context, result));
        }

        return handled;
    }

    public void StartSession(ISessionContext session)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(session);

        if (_activeSession is not null &&
            string.Equals(_activeSession.SessionId, session.SessionId, StringComparison.Ordinal))
        {
            return;
        }

        if (_activeSession is not null)
        {
            EndSession();
        }

        _activeSession = session;
        foreach (var state in StateServices)
        {
            state.StartSession();
        }
        foreach (var loaded in _loaded)
        {
            try
            {
                loaded.Instance?.OnSessionStarted(session);
            }
            catch (Exception exception)
            {
                _logger.Error($"[{loaded.Manifest.Id}] OnSessionStarted failed.", exception);
            }
        }

        _eventBus.Publish(new SessionStartedEvent(session));
    }

    public void EndSession()
    {
        ThrowIfDisposed();
        var session = _activeSession;
        if (session is null)
        {
            return;
        }

        _activeSession = null;
        foreach (var loaded in _loaded)
        {
            try
            {
                if (loaded.Instance is ISessionLifecycleMod lifecycleMod)
                {
                    lifecycleMod.OnSessionEnded(session);
                }
            }
            catch (Exception exception)
            {
                _logger.Error($"[{loaded.Manifest.Id}] OnSessionEnded failed.", exception);
            }
        }

        _eventBus.Publish(new SessionEndedEvent(session));
        foreach (var state in StateServices)
        {
            state.EndSession();
        }
    }

    public void Shutdown()
    {
        ThrowIfDisposed();
        if (_activeSession is not null)
        {
            EndSession();
        }

        for (var index = _loaded.Count - 1; index >= 0; index--)
        {
            var loaded = _loaded[index];
            try
            {
                loaded.Instance?.OnShutdown();
            }
            catch (Exception exception)
            {
                _logger.Error($"[{loaded.Manifest.Id}] OnShutdown failed.", exception);
            }
            finally
            {
                loaded.Context.Dispose();
            }
        }

        _loaded.Clear();
        RegisteredContent = ContentIndex.Empty;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Shutdown();
        _mapRuntime.Dispose();
        _disposed = true;
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(OfcmHost));
        }
    }

    private sealed record LoadedMod(ModManifest Manifest, IRf4Mod? Instance, ModContext Context);
}


