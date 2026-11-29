# OFCM Remote Shop Sample（远程商店示例）

演示 mod 如何把一个 OFCM 商店"随身携带"：任意场景输入 `!shop` 打开商店面板并完成服务端权威购买。全程使用 OFCM 内建路径，**不含 sidecar**。

## 链路

1. `!shop` → 客户端 RPC `ofcm.shop.open {shopId}`（capability `content.items`）；
2. gateway 校验商店归属后回推 SSE `ofcm.shop.open {shopId, displayName, data}`；
3. 客户端宿主优先打开 `data.nativePanel` 指向的原生商店页（在商店所在场景时），否则弹出 OFCM 兜底商店面板（任何场景可用）；
4. 面板购买 → `ofcm.shop.buy` → 隧道 → `PurchaseOfcmShopItem` 单事务扣款+入包。

## 内容分布

| 文件 | 端 | 作用 |
|---|---|---|
| `content/items.json` | 客户端 | 三个演示浮漂的注入定义（背包正确显示） |
| `server/content/shop.json` | 服务端 | 物品定义（购买来源）+ 商店定义（`ofcm_shop` 落库） |

服务端内容必须在服务端安装本 mod 才会生效：客户端握手包不写 `ofcm_shop`。

## 安装

客户端（`Mods/OFCM/community.ofcm.remote-shop/`）与服务端（`gateway.ofcm.mods_directory` 下的同名目录）使用**同一个 mod 包**：

```text
community.ofcm.remote-shop/
  mod.json
  Rf4.Ofcm.RemoteShopSample.dll
  content/items.json
  server/content/shop.json
```

- 客户端：构建本工程（`dotnet build -c Release`），把输出目录（含 `mod.json`、DLL、两个 content 文件）拷入 `BepInEx/plugins/OFCM/Mods/OFCM/community.ofcm.remote-shop/`；
- 服务端：把同样的目录放进 `mods_directory`（或用 Web Manager 的 ZIP 安装），重启 ofcm-gameserver 使内容落库；
- 玩家完成内容协商（握手）后 `!shop` 即可用；购买需要服务端确认商店归属（`community.ofcm.remote-shop.main`）。

## 能力

- `content.items`：`ofcm.shop.open` / `ofcm.shop.buy`（服务端强制校验）
- `ui.native-panels`：声明使用原生商店页适配器（约定值）
