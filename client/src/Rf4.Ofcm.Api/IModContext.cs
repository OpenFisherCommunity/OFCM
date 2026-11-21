namespace Rf4.Ofcm.Api;

public interface IModContext
{
    string ModId { get; }
    string ModDirectory { get; }
    string Version { get; }
    IOfcmLogger Logger { get; }
    IContentRegistry Content { get; }
    IMapRuntimeService Maps { get; }
    INativePanelService NativePanels { get; }
    IOfcmUiService Ui { get; }
    IModStateService State { get; }
    IAssetService Assets { get; }
    IModRpcService Rpc { get; }
    IChatCommandRegistry Chat { get; }
    IGameEventBus Events { get; }
    IGameReadOnlyApi Game { get; }
    IGameInteropApi Interop { get; }
    IReadOnlyDictionary<string, string> Settings { get; }
}


