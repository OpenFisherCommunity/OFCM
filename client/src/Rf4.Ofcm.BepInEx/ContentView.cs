using Rf4.Ofcm.Api;
using Rf4.Ofcm.Core;

namespace Rf4.Ofcm.BepInEx;

// Local builds may opt into a verified client adapter. SDK/contract builds
// keep the catalog, handshake, game rules and the normal OFCM shop panel.
internal interface IContentView : IDisposable
{
    ItemPresentation? Find(string id);
    void AttachShop(IModRpcTransport transport);
    void ClearShop();
    void TickShop(bool ready);
    void RegisterDescriptions();
}

internal static class ContentView
{
    internal static IContentView? Create(OfcmHost host, IAssetService assets, Action<string> log)
    {
        if (host is null || (host.Content.Items.Count == 0 && host.Content.Fish.Count == 0 && host.Content.Maps.Count == 0)) return null;
#if OFCM_RF4_25034
        if (host.GameVersion == "4.0.25034")
        {
            try { return new ContentView25034(host.Content, assets, log); }
            catch (Exception e) { log($"Shop adapter unavailable: {e.GetBaseException().Message}"); }
        }
#endif
        return null;
    }
}
