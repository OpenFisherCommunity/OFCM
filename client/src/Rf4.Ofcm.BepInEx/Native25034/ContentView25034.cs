using Rf4.Ofcm.Api;
using Rf4.Ofcm.Core;

namespace Rf4.Ofcm.BepInEx;

internal sealed class ContentView25034 : IContentView
{
    private readonly IContentCatalog _catalog;
    private readonly Action<string> _log;
    private readonly NativeItemPresentation _items;
    private readonly NativeWaterLabels _water;
    private readonly NativeCrafting _crafting;
    private CommunityShopTab? _shop;

    internal ContentView25034(IContentCatalog catalog, IAssetService assets, Action<string> log)
    {
        _catalog = catalog;
        _log = log;
        _items = new NativeItemPresentation(catalog, assets, log);
        _crafting = new NativeCrafting(catalog, log);
        _water = new NativeWaterLabels(catalog, assets, log);
    }

    public ItemPresentation? Find(string id) => NativeItemPresentation.Find(id);
    public void RegisterDescriptions() { _items.RegisterDescriptions(); _water.Register(); }
    public void TickShop(bool ready) => _shop?.Tick(ready);
    public void ClearShop() => _shop?.Clear();

    public void AttachShop(IModRpcTransport transport)
    {
        _shop?.Dispose();
        _shop = new CommunityShopTab(_catalog, transport, _log);
    }

    public void Dispose()
    {
        _shop?.Dispose();
        _shop = null;
        _water.Dispose();
        _crafting.Dispose();
        _items.Dispose();
    }
}
