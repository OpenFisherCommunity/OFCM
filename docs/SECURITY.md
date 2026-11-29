# 安全边界

## 允许的使用范围

- 自建 RF4 单机模拟器；
- `rf4mock`；
- 离线研究环境；
- 仅在拥有合法客户端副本的情况下做本地构建和测试。

## 明确禁止和排除

- 不连接官方服务器。
- 不修改、打包、分发 `GameAssembly.dll`。
- 不提交 `GameAssembly.dll`、游戏资源、metadata、数据库、日志、证书或私有配置。
- 不把 Mod 代码宣传成安全沙箱。
- 不把签名宣传成行为安全证明。

## 进程内 Mod

Managed 和 Native Mod 都在客户端进程中执行任意代码。它们可以读写进程内存、安装 Hook、访问网络或破坏游戏稳定性。OFCM 能提供发现、排序、内容隔离、日志和失败回滚，但不能隔离恶意代码。

Native Mod 必须：

- 校验 ABI 和 struct size；
- 校验 pattern 唯一性和 prologue；
- 不硬编码未经验证的 RVA；
- 在 RPC 工作线程调用 `rpc_call`，不要阻塞 Unity 主线程；
- 在 `shutdown` 中释放线程、Hook 和资源。

## 服务端 Mod

服务端默认使用独立 sidecar 进程。Sidecar 不直接访问数据库，只能返回动作意图；Host 做授权、范围、数量、速率和目标校验。经济、库存和奖励仍由服务端权威逻辑执行。

## 网络

- OFCM HTTP 端点要求 HTTPS。
- 除 policy 外的请求要求 Bearer token。
- 远程部署应固定证书 SHA-256 指纹。
- Web Manager 只接受 loopback。
- 客户端不信任自己提交的 server hash。
- SSE 不保证可靠补发，写操作必须幂等或带请求回执。

## 漏洞报告

不要在公开 issue 中粘贴 token、私钥、玩家数据、数据库或完整日志。通过仓库维护者提供的私密渠道报告。提交前移除：

- Authorization header；
- token 和 cookie；
- 玩家 ID 与 IP；
- 证书指纹之外的证书内容；
- 服务器配置和数据库路径。