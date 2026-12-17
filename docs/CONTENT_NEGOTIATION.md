# 客户端/服务端协议

OFCM 不修改 RF4 的既有 Hermes 命令表，而是新增独立的 HTTPS/SSE 通道。协议版本为 `ofcm.v1`。

## 运行能力与旧包兼容

协议版本 `ofcm.v1` 与 Mod 清单的 `apiVersion` 分开演进。0.9 会把显式要求和声明产生的要求合并、按端排序去重。需要服务端配合时，握手的对应 Mod 携带 `requiresRuntime: {client: [...], server: [...]}`。服务器从本机安装的文件核对能力；客户端声明不能授予权限。只需要客户端功能的要求在本机预检时核对。

纯旧包组合继续使用 0.8 的内容摘要格式；混合启用时旧包本身的摘要保持不变，组合摘要反映新契约。新登录中如有扩展装备，网关和游戏服务端会等当次物品编号绑定就绪再恢复它们，避免把上一次组合的编号解释成另一件商品。

## 端点

| 方法 | 路径 | 作用 |
|---|---|---|
| `GET` | `/ofcm/v1/policy` | 查询服务器要求的内容哈希、能力和 Mod |
| `POST` | `/ofcm/v1/handshake` | 提交客户端内容清单并要求准入 |
| `POST` | `/ofcm/v1/item-bindings` | 提交客户端实际注入的 numeric ID |
| `POST` | `/ofcm/v1/rpc` | 通用 Mod RPC |
| `GET` | `/ofcm/v1/events` | SSE 事件流 |
| `GET` | `/ofcm/v1/content/<sha256>` | 按内容哈希下载已登记文件 |
| `GET` | `/ofcm/admin` | 仅 loopback 的本机 Web Manager |

所有 `/ofcm/` HTTP 请求要求 TLS；除 policy 外都需要 Bearer token。`/ofcm/admin` 额外限制 `RemoteAddr` 为 loopback。

## Handshake

```json
{
  "apiVersion": "ofcm.v1",
  "clientId": "install-id",
  "contentHash": "<64-char SHA-256>",
  "mods": [
    {
      "id": "community.example.lake",
      "version": "1.0.0",
      "contentHash": "<client content hash>",
      "contractHash": "<shared contract hash>",
      "sides": ["client", "server"]
    }
  ],
  "capabilities": ["content.items", "rpc.handle"],
  "content": [],
  "items": []
}
```

服务端返回：

```json
{
  "accepted": true,
  "apiVersion": "ofcm.v1",
  "contentHash": "<bound hash>",
  "requiredCapabilities": ["content.items"],
  "requiredMods": [],
  "expiresAt": 0,
  "serverTime": 0
}
```

`accepted=false` 时客户端不会进入需要 OFCM 准入的 realtime 会话。客户端在登录 token 或服务端暂时不可用时持续后台重试，而不是只尝试一次。

## 三类哈希

- `clientHash`：客户端插件、资源和客户端内容。
- `serverHash`：服务端代码、内容和状态 schema；服务器本地计算，不信任客户端。
- `contractHash`：两端共享的 ID、DTO、schema 和能力。

规则：

- `contractHash` 必须两端一致。
- `clientHash` 必须命中服务端为该版本记录的期望值。
- 纯服务端平衡参数只进入服务端哈希，不应阻止客户端进入。
- 任何共享 item/map/POI 内容 ID 变化都必须改变 contract hash。

## numeric ID 绑定

客户端目录注入成功后提交：

```json
{
  "contentHash": "<bound hash>",
  "items": [
    { "systemId": "community_example_lake_float", "numericId": 16001 }
  ]
}
```

绑定按玩家保存。玩家 A 和玩家 B 可以给不同 mod 内容使用同一个 numeric ID。实例记录同时保存创建时的 `contentHash` 和定义 ID，Mod 升级或卸载后仍能按来源解码。

客户端不会从 Mod 文件读取固定 numeric ID。OFCM 在游戏目录中为已启用 Mod 的
`systemId` 稳定分配 ID，将分配写入 `item-bindings.json` 后，再提交上面的实际绑定。
这避免两个地图 Mod 同时从 `16434` 开始而互相覆盖。

换设备后，请按新客户端的实际分配重新提交绑定。已购物品的[显示编号](SERVER_OVERLAY.md#背包物品编号)会跟随本次绑定，实例属性仍按创建时的定义解析。

## RPC

```json
{
  "apiVersion": "ofcm.v1",
  "requestId": "uuid",
  "modId": "community.example.lake",
  "method": "community.example.lake.status",
  "payload": {}
}
```

服务端检查：

- Bearer token 对应的 user；
- 已接受的 handshake 和有效期；
- Mod 是否存在、是否启用；
- capability 是否被批准；
- 请求大小、速率和超时。

RPC 返回 `ok/result/error`。业务结果不通过 HTTP 状态码表达。

## SSE

事件格式：

```json
{
  "eventId": "uuid",
  "modId": "community.example.lake",
  "event": "ofcm.shop.open",
  "payload": {},
  "serverTime": 0
}
```

客户端按用户和 Mod 过滤。SSE 断线重连不保证补发所有事件，因此经济写操作必须幂等并使用请求回执。

调用 `ofcm.shop.buy` 时，每次主动购买使用新的 `requestId`。超时重试请在 24 小时内复用原编号和购买参数。回执按玩家隔离。同一编号改买其他商店、购买行、物品或数量时，即使新请求本身有效，也会返回 `shop_request_conflict`。空编号沿用逐次购买的旧行为。

## 玩家级隔离

- 定义按 `contentHash + contentId` 寻址。
- numeric ID 按玩家绑定。
- 商店、POI、地图和通用内容都按玩家 binding 解析。
- 未绑定玩家继续走原版路径。
- 服务端安装包中的同名内容优先于客户端动态内容。
