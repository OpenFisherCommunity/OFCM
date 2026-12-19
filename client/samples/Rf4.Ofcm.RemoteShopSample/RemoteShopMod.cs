using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.RemoteShopSample;

// 远程商店示例：把一个 OFCM 商店"随身携带"，任何场景都能打开并完成权威购买。
//
// 完整链路（全部走 OFCM 内建路径，本 mod 不含 sidecar）：
//   1. `!shop` → 客户端 RPC `ofcm.shop.open {shopId}`（需要 content.items 能力）；
//   2. gateway 校验商店归属（mod 只能打开自己声明的内容）并回推 SSE `ofcm.shop.open`；
//   3. 使用 OFCM 商店面板显示本包货架，避免打开场景里的原版商店。
//   4. ofcm.shop.buy 由服务端扣款并入包。两端共用 content/items.json。
public sealed class RemoteShopMod : Rf4ModBase
{
    public const string ShopId = "community.ofcm.remote-shop.main";

    private IModContext? _context;
    private CancellationTokenSource? _session;

    public override void OnLoad(IModContext context)
    {
        _context = context;
        context.Events.Subscribe<ShopOpenRequestedEvent>(OnShopOpened);
        context.Chat.Register(
            "shop",
            command =>
            {
                if (_session is null)
                    return ChatCommandResult.HandledLocal("请先进入单机水域，再打开远程商店。");
                _ = OpenShopAsync(context, _session.Token);
                return ChatCommandResult.HandledLocal("Remote shop requested…");
            },
            description: "Open the OFCM remote shop from anywhere.",
            usage: "!shop");
        context.Logger.Info("Remote shop sample loaded. Use !shop anywhere to open the shop.");
    }

    public override void OnSessionStarted(ISessionContext session)
    {
        EndSession();
        if (session.IsPrivateServer) _session = new CancellationTokenSource();
    }

    public override void OnSessionEnded(ISessionContext session) => EndSession();

    private void EndSession()
    {
        var previous = _session;
        _session = null;
        if (previous is null) return;
        try { previous.Cancel(); }
        finally { previous.Dispose(); }
    }

    public override void OnShutdown()
    {
        _context = null;
        EndSession();
    }

    private void OnShopOpened(ShopOpenRequestedEvent evt)
    {
        if (_context is null || _session is null)
        {
            return;
        }
        if (!string.Equals(evt.ShopId, ShopId, StringComparison.Ordinal))
        {
            return;
        }
        _context.Ui.Notify("OFCM 远程商店已打开，可直接购买。", 4);
    }

    private static async Task OpenShopAsync(IModContext context, CancellationToken token)
    {
        try
        {
            var result = await context.Rpc.CallAsync(
                "ofcm.shop.open",
                $$"""{"shopId":"{{ShopId}}"}""", token);
            if (token.IsCancellationRequested) return;
            if (!result.Ok)
            {
                context.Logger.Warn($"Remote shop open failed: {result.Error}");
                context.Ui.Notify($"远程商店打开失败：{result.Error}", 6);
            }
        }
        catch (Exception ex)
        {
            if (token.IsCancellationRequested) return;
            context.Logger.Warn($"Remote shop open error: {ex.Message}");
            context.Ui.Notify("远程商店不可用（未完成内容协商？）", 6);
        }
    }
}
