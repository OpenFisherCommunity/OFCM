using System.Collections.ObjectModel;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

internal sealed class ModContext : IModContext, IDisposable
{
    private readonly ContentRegistry _contentRegistry;
    private readonly ScopedChatCommandRegistry _chat;
    private readonly ScopedEventBus _events;
    private bool _disposed;

    public ModContext(
        ModManifest manifest,
        IOfcmLogger logger,
        ContentRegistry contentRegistry,
        ChatCommandRegistry chatRegistry,
        GameEventBus eventBus,
        IGameReadOnlyApi gameApi,
        IGameInteropApi gameInterop,
        IAssetService assets,
        IModRpcTransport rpcTransport,
        MapRuntimeService maps,
        INativePanelService nativePanels,
        IOfcmUiService ui)
    {
        Manifest = manifest;
        ModId = manifest.Id;
        ModDirectory = manifest.DirectoryPath;
        Version = manifest.Version;
        Logger = new ScopedOfcmLogger(logger, manifest.Id);
        Content = new ScopedContentRegistry(contentRegistry, manifest.Id);
        _contentRegistry = contentRegistry;
        _chat = new ScopedChatCommandRegistry(chatRegistry, manifest.Id);
        _events = new ScopedEventBus(eventBus);
        Game = gameApi;
        Interop = gameInterop;
        Assets = assets;
        Rpc = new ScopedModRpcService(rpcTransport, manifest.Id);
        Maps = new ScopedMapRuntimeService(maps, manifest.Id);
        NativePanels = nativePanels;
        Ui = ui;
        State = new ScopedModStateService(rpcTransport, manifest.Id, Logger);
        Settings = new ReadOnlyDictionary<string, string>(
            new Dictionary<string, string>(manifest.Settings, StringComparer.Ordinal));
    }

    internal ModManifest Manifest { get; }
    public string ModId { get; }
    public string ModDirectory { get; }
    public string Version { get; }
    public IOfcmLogger Logger { get; }
    public IContentRegistry Content { get; }
    public IMapRuntimeService Maps { get; }
    public INativePanelService NativePanels { get; }
    public IOfcmUiService Ui { get; }
    public IModStateService State { get; }
    public IAssetService Assets { get; }
    public IModRpcService Rpc { get; }
    public IChatCommandRegistry Chat => _chat;
    public IGameEventBus Events => _events;
    public IGameReadOnlyApi Game { get; }
    public IGameInteropApi Interop { get; }
    public IReadOnlyDictionary<string, string> Settings { get; }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _events.Dispose();
        _chat.Dispose();
        ((ScopedModRpcService)Rpc).Dispose();
        ((ScopedMapRuntimeService)Maps).Dispose();
        ((ScopedModStateService)State).Dispose();
        _contentRegistry.RemoveAllByOwner(ModId);
    }
}


