# 架构

## 总览

```text
RF4 client (private/mock only)
  BepInEx 6 IL2CPP
    Rf4.Ofcm.BepInEx
      Rf4.Ofcm.Core
        managed / native / declarative mods
        content registry, event bus, map/runtime services
      OFCM RPC + SSE client
            |
            | HTTPS, Bearer token, content hash
            v
rf4_server_simulator + OFCM overlay
  gateway
    /ofcm/v1/policy
    /ofcm/v1/handshake
    /ofcm/v1/item-bindings
    /ofcm/v1/rpc
    /ofcm/v1/events
    /ofcm/admin (loopback only)
  gameserver
    authoritative economy, inventory, shop, map and mod actions
  sidecar host
    versioned stdio protocol for server-side mod processes
```

## 客户端分层

- `Rf4.Ofcm.Api`：稳定的社区接口、事件和内容 DTO。不暴露混淆 IL2CPP 类型。
- `Rf4.Ofcm.Core`：Manifest、依赖排序、AssemblyLoadContext、内容注册、哈希、RPC 客户端、状态和回滚。
- `Rf4.Ofcm.BepInEx`：Unity/BepInEx 引导、只读游戏探针、Harmony 聊天桥、AssetBundle 加载和默认 UI。
- Managed Mod：普通 .NET DLL，可用 `IGameInteropApi` 自行进行版本适配。
- Native Mod：通过 `ofcm_native_api.h` 接收宿主 API，自行管理 ABI、Hook 和线程边界。

## 服务端分层

- Overlay patch：只修改接入点、配置、realtime 准入和少量核心路径。
- `internal/ofcm*`：协议、清单、签名、存储、迁移、Host、Gateway 和错误隔离。
- `internal/ofcmplugin`：sidecar 的 `ofcm.mod.v1` 协议；不共享 Go ABI，不使用 Go `plugin`。
- OFCM 自有表统一使用 `ofcm_` 前缀和独立迁移记录。

## 权威边界

客户端可以读取、展示和提交意图，但不能直接决定经济结果。服务端接收 Mod 返回的 `Action`，先做用户、Mod、能力、数量、目标和速率校验，再调用现有业务逻辑。

客户端内容不会写进核心静态表。每个内容定义按 `contentHash + contentId` 保存；客户端 numeric ID 按玩家绑定。未绑定玩家继续走原版路径。

## 失败隔离

- Mod 清单或依赖失败不会阻止不相关 Mod 加载。
- 内容注册失败会回滚该 Mod 已提交的注册和事件订阅。
- Managed DLL 使用独立 `AssemblyLoadContext`；Native DLL 的进程内崩溃仍由 Mod 作者负责。
- 服务端 sidecar 独立进程运行，崩溃或超时由 Host 处理。
- 服务端写操作必须幂等或带请求回执，不能假设 SSE 一定送达。

## 不做什么

- 不把混淆类型名写成永久公共 API。
- 不通过修改或分发 `GameAssembly.dll` 实现兼容。
- 不连接官方服务器。
- 不声称进程内 Mod 是安全沙箱。