# Mod 开发

## 选择运行方式

| 方式 | 适用场景 | 入口 |
|---|---|---|
| `managed` | C# 逻辑、反射便利接口、Harmony | `client.entry` DLL |
| `native` | C/C++/Rust、inline Hook、自定义 pattern/RVA | `client.nativeEntry` |
| `declarative` | 物品、地图、鱼种/名册、商店、POI、AssetBundle | `contentFiles` |
| `sidecar` | 服务端权威玩法、独立进程 | `server.entry` |

优先使用声明式内容。只有确实需要运行时逻辑时才引入代码，避免把所有 Mod 绑定到某个混淆版本。

## 包布局

```text
community.example.lake/
  mod.json
  client/
    Example.Lake.dll
    content/items.json
    assets/lake.bundle
  server/
    lake-sidecar.exe
    content/items.json
  shared/
    contract.json
```

所有清单引用都必须是包内相对路径，不能跳出 Mod 目录。

## Managed 入口

引用 `Rf4.Ofcm.Api`，继承 `Rf4ModBase`：

```csharp
using Rf4.Ofcm.Api;

public sealed class LakeMod : Rf4ModBase
{
    public override void OnLoad(IModContext context)
    {
        context.Logger.Info($"Loading {context.ModId}");

        context.Content.RegisterItem(new ItemContentDefinition(
            id: "community.example.lake.float",
            systemId: "community_example_lake_float",
            displayName: "Lake Float",
            categoryId: 5,
            numericId: 16001,
            configTypeName: "FloatConfig"));

        context.Events.Subscribe<GameReadyEvent>(_ =>
            context.Logger.Info("Game ready"));

        context.Chat.Register(
            "lake",
            command => ChatCommandResult.HandledLocal("Lake mod is active."),
            description: "Show lake mod status");
    }

    public override void OnSessionStarted(ISessionContext session)
    {
        // 会话开始；不要在构造函数里访问游戏对象。
    }

    public override void OnShutdown()
    {
        // 作用域内容、事件和命令会由宿主回收。
    }
}
```

`entryType` 必须写命名空间完整的类型名。Mod 使用独立 `AssemblyLoadContext`，不要假设能与其他 Mod 共享静态状态。

## 原生入口

Native Mod 实现 `ofcm_native_*` 导出，见 [Native ABI](NATIVE_MOD_ABI.md) 和 `samples/native-basic`。Native 代码可以自行 Hook，但必须：

- 使用 `resolve_hook` 或自己的 version probe，不要硬编码未验证的 RVA；
- pattern 必须唯一；
- 监听 Unity 生命周期时不要在主线程阻塞；
- 对崩溃、线程和卸载失败负责；
- 在 Hook 状态 RPC 中报告 `resolved/installed/removed/failed`。

## 内容失败回滚

Mod 注册内容时必须使用自己的命名空间。例如 Mod ID 为 `community.example.lake`，内容 ID 应为：

```text
community.example.lake.float
community.example.lake.map
```

注册失败、依赖失败或 Manifest 不合法时，该 Mod 的已注册内容与事件订阅会被回滚，不污染其他 Mod。

## 客户端/服务端配套

客户端只提交意图：

```csharp
var result = await context.Rpc.CallAsync(
    "community.example.lake.open_shop",
    "{\"shopId\":\"community.example.lake.shop\"}");
```

服务端返回结果和动作意图。库存、银币、鱼获、奖励和传送成功状态必须由服务端执行并持久化，客户端不能自行宣布成功。

## 调试清单

- 日志中出现 Mod ID、版本、内容数和内容哈希。
- `contentHash` 在相同文件集合下稳定。
- 禁用 Mod 后没有残留订阅或命令。
- 使用 `scope=player` 时，玩家 A/B 不共享 numeric ID。
- 卸载后新会话不会继续解析该 Mod 的共享内容。
