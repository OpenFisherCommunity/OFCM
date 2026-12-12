# 集成模式

本文记录 OFCM Mod 中可复用、与具体地图或玩法无关的集成模式。目标不是让每个 Mod 自己发明生命周期、限流和文件交换协议，而是让这些边界保持一致。

## 选择最小扩展面

按以下顺序选择实现方式：

1. **声明式内容**：物品、鱼种、地图、商店、POI、AssetBundle 能表达时，使用 `contentFiles`。
2. **Managed Mod**：需要 C# 运行逻辑、聊天命令、事件订阅或游戏反射时，使用 `managed`。
3. **Server sidecar**：需要服务端权威状态且不能复用现有内容/业务动作时，使用 `sidecar`。
4. **OFCM 内置能力**：多个 Mod 重复需要同一语义时，应进入 OFCM 公共 API，而不是复制一套私有实现。
5. **HTTP 扩展**：仅当原版客户端协议已经硬编码了真正无法由 OFCM RPC/内容表达的 HTTP 契约时使用。扩展必须说明监听范围、认证、限流和失败语义。

不要把某个地图的专用 ID、票种、鱼种或资源写进 OFCM 核心。OFCM 只应拥有通用语义和机制。

## 内容身份与合并

- Mod ID、内容 ID、shop ID、池/名册 ID 都使用 Mod 自己的命名空间。
- 不写死客户端 numeric ID。由 OFCM 按玩家分配并在握手中回传。
- 多个 Mod 提供同类内容时，按语义键合并，不按数组下标或最后加载者覆盖。
- 冲突必须拒绝并定位到两个 Mod，而不是静默采用其中一个。
- Asset、native patch 与内容定义分别校验；不能因为内容 ID 不冲突就假设资源文件也不会冲突。

## 会话绑定后台工作

认证 token、游戏会话和玩家上下文在 `OnLoad` 阶段通常尚不可用。后台任务必须在会话建立后启动：

```csharp
public override void OnSessionStarted(ISessionContext session) => Start();
public override void OnSessionEnded(ISessionContext session) => Stop();
public override void OnShutdown() => Stop();
```

实现要求：

- 使用锁或 `Interlocked` 保证重复 `OnSessionStarted` 不会启动第二个任务。
- 外部进程使用同一把锁管理，确保只会存在一个实例。
- 会话结束和 Mod 卸载时取消轮询、终止子进程树并释放文件句柄。
- 不要在启动页持续打印“token 尚不可用”；在会话开始前不要启动轮询。

## RPC 轮询与退避

Gateway 默认对每个玩家限制 RPC 速率。Mod 必须把 RPC 当作有限资源：

- 优先使用 SSE 事件或服务端推送，而不是高频轮询。
- 确需轮询时，默认从 1Hz 或更低开始；不要用 250ms 轮询“假装实时”。
- 检查 `ModRpcResult.IsRateLimited`，并优先等待 `RetryAfter`。
- 连续失败采用有上限的指数退避；成功一次后恢复基础间隔。
- 不要通过提高全局 Gateway 限额来修复单个 Mod 的忙轮询。

```csharp
var delay = TimeSpan.FromSeconds(1);
while (!cancellationToken.IsCancellationRequested)
{
    var result = await context.Rpc.CallAsync("community.example.snapshot", "{}", cancellationToken);
    if (result.Ok)
    {
        Publish(result.ResultJson);
        delay = TimeSpan.FromSeconds(1);
    }
    else if (result.IsRateLimited)
    {
        delay = result.RetryAfter ?? TimeSpan.FromSeconds(2);
    }
    else
    {
        delay = TimeSpan.FromMilliseconds(Math.Min(delay.TotalMilliseconds * 2, 15000));
    }

    await Task.Delay(delay, cancellationToken);
}
```

## 外部辅助进程

外部 HUD、覆盖层或工具进程适合放在 Mod 包内，但必须由 Managed Mod 管理生命周期：

```text
client/
  Example.Mod.dll
  tools/helper/helper.exe
```

- 只从 `context.ModDirectory` 内的相对路径启动。
- 启动前验证可执行文件存在。
- 使用锁保证单实例；进程意外退出后可以按策略重建，但不能产生并发实例。
- 工作目录设为工具目录，参数使用 `ProcessStartInfo.ArgumentList`，不要拼接命令行字符串。
- 不阻塞 Unity 主线程等待工具退出。
- 会话结束、Mod 停止和进程退出时终止整个进程树。

## 跨进程状态文件

文件交换适合低频 HUD 状态，不适合事务或权威状态。写入时遵循：

1. 写入同目录下的唯一临时文件。
2. 刷新并关闭文件。
3. 用替换/移动发布最终文件。
4. 对 Windows 上短暂的文件共享冲突做有限重试。
5. 在 `finally` 中删除残留临时文件。

不要使用固定 `.tmp` 名称，因为快速更新或多个实例会冲突。读取方应容忍瞬时缺失或部分旧数据，并以时间戳判断状态是否过期。

RPC 的返回才是权威结果；文件只是展示通道，不能由客户端通过文件反向提交经济或玩法结果。

## Native 资源与补丁

- 优先使用 OFCM 语义化 AssetBundle/内容接口。
- 必须复用不可变旧容器时，使用带明确基线哈希和目标哈希的 QDP/native patch。
- 多个 Mod 修改同一目标时，OFCM 应拒绝，不应依赖加载顺序。
- 补丁事务失败必须恢复原文件；禁止只写日志后继续宣称成功。
- 专用资源留在 Mod 包，OFCM 仓库只保留格式、实现和通用测试夹具。

## 诊断与完成标准

公共改进进入 OFCM 前，至少应具备：

- 可复现的失败证据，而不是仅凭报错猜测。
- 对根因的代码级修复，而不是屏蔽日志。
- 自动化测试覆盖成功、拒绝和回滚路径。
- 文档说明 Mod 作者应如何正确使用该能力。
- 完整 Overlay 验证和 public-tree 检查通过。

## 反模式

- `OnLoad` 中立即轮询认证后的服务。
- 固定 250ms 轮询并依赖管理员提高限额。
- 固定临时文件名做跨进程发布。
- 用 `Process.Start` 启动工具但不管理退出和重复实例。
- 把 Mod 专用地图内容写进 OFCM 仓库。
- 用关闭日志代替修复能力校验、哈希或事务失败。
