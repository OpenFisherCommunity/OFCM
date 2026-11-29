using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.RemoteShopSample;

// 远程商店示例：把一个 OFCM 商店"随身携带"，任何场景都能打开并完成权威购买。
//
// 完整链路（全部走 OFCM 内建路径，本 mod 不含 sidecar）：
//   1. `!shop` → 客户端 RPC `ofcm.shop.open {shopId}`（需要 content.items 能力）；
//   2. gateway 校验商店归属（mod 只能打开自己声明的内容）并回推 SSE `ofcm.shop.open`；
//   3. 客户端宿主优先尝试 `data.nativePanel` 指向的原生商店页面（玩家在商店所在
//      场景时复用游戏 UI），否则弹出 OFCM 兜底商店面板——任何场景都可用，这就是
//      "远程"的含义；
//   4. 面板上的购买按钮 → `ofcm.shop.buy` → 隧道 → 服务端
//      `PurchaseOfcmShopItem` 在单个事务内完成扣款与入包，客户端绝不自报结果。
//
// 商店与物品内容声明在 server/content/shop.json：服务端安装本 mod 后由
// ofcmstore.InstallPackage 落库（ofcm_shop / ofcm_item_definition）。客户端
// content/items.json 提供同一批物品的注入定义，让买到的物品在背包里正确显示。
// 两端内容 ID 必须一致（community.ofcm.remote-shop.*）。
public sealed class RemoteShopMod : Rf4ModBase
{
    public const string ShopId = "community.ofcm.remote-shop.main";

    private IModContext? _context;

    public override void OnLoad(IModContext context)
    {
        _context = context;
        context.Events.Subscribe<ShopOpenRequestedEvent>(OnShopOpened);
        context.Chat.Register(
            "shop",
            command =>
            {
                _ = OpenShopAsync(context);
                return ChatCommandResult.HandledLocal("Remote shop requested…");
            },
            description: "Open the OFCM remote shop from anywhere.",
            usage: "!shop");
        context.Logger.Info("Remote shop sample loaded. Use !shop anywhere to open the shop.");
    }

    public override void OnShutdown()
    {
        if (_context is not null)
        {
            _context.Logger.Info("Remote shop sample shutting down.");
        }
    }

    private void OnShopOpened(ShopOpenRequestedEvent evt)
    {
        if (_context is null)
        {
            return;
        }
        _context.Logger.Info($"Server opened shop {evt.ShopId}.");
        if (!string.Equals(evt.ShopId, ShopId, StringComparison.Ordinal))
        {
            return;
        }
        _context.Ui.Notify("OFCM 远程商店已打开，可直接购买。", 4);
    }

    private static async Task OpenShopAsync(IModContext context)
    {
        try
        {
            var result = await context.Rpc.CallAsync(
                "ofcm.shop.open",
                $$"""{"shopId":"{{ShopId}}"}""");
            if (!result.Ok)
            {
                context.Logger.Warn($"Remote shop open failed: {result.Error}");
                context.Ui.Notify($"远程商店打开失败：{result.Error}", 6);
            }
        }
        catch (Exception ex)
        {
            context.Logger.Warn($"Remote shop open error: {ex.Message}");
            context.Ui.Notify("远程商店不可用（未完成私服内容协商？）", 6);
        }
    }
}
