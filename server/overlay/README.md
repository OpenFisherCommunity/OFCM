# Server Overlay

OFCM 不复制、不打包、也不维护 `rf4_server_simulator` 本体。服务端能力以补丁和独立模块的形式叠加到用户自己的上游 checkout。

## 版本锁定

[upstream.lock.json](upstream.lock.json) 固定了已验证的上游提交、正式版参考、Go 版本和客户端版本。构建时读取其中的 `commit`，升级后请在干净检出中验证补丁。

[compatibility.json](compatibility.json) 是 OFCM 对外发布的兼容性清单。它声明 OFCM API、游戏版本、需要的 RF4SS Host API 范围和能力集。日常组合选择按这份清单协商，不要求 Hub 为每次开发提交改写上游 SHA。`upstream.lock.json` 仍保留，用于源码构建、复现和回滚。

本版使用上游的 `ItemCatalog`、`ItemOrigin`、`gamehost`、`gatewayhost` 和 gameserver 生命周期接口。网关通过 `SetAdmissionHook` 绑定内容策略，主服通过 `SetRequestHook` 和 `SetSessionObserver` 绑定请求准入及会话观察，复用 RF4SS 的凭据校验、准入取消和会话信息传递。详见[扩展接口分工](../../docs/SERVER_OVERLAY.md#登录与实时会话)。

主服在 `ConfigureRuntime` 绑定动作执行器和装备规则。存档修复和隧道端口绑定完成后，`BeforeServe` 才启动 Server Mod 进程，一次性安装 RPC 和事件处理器。没有外部进程的声明式内容包仍可使用内建 RPC。启动失败时主服不接入会话，也不发布就绪。

## 应用

```powershell
git clone https://github.com/OpenFisherCommunity/rf4_server_simulator.git D:\Code\rf4_server_simulator
$pin = (Get-Content -Raw .\server\overlay\upstream.lock.json | ConvertFrom-Json).commit
git -C D:\Code\rf4_server_simulator checkout --detach $pin
.\server\overlay\apply.ps1 -Target D:\Code\rf4_server_simulator
```

只检查兼容性：

```powershell
.\server\overlay\apply.ps1 -Target D:\Code\rf4_server_simulator -CheckOnly
```

## 验证

脚本会克隆固定提交到临时目录、应用 Overlay 并执行 `go test -count=1 ./...`：

```powershell
.\server\overlay\verify.ps1
```

保留临时 checkout 便于排查：

```powershell
.\server\overlay\verify.ps1 -Keep
```

## 内容

- `patches/core.patch`：对上游既有文件和配置的最小修改。
- `files/`：OFCM 独立 Go 模块、命令、迁移、安全策略和测试。
- 不包含上游源码、数据库、证书、日志或构建产物。

事件动作通过 `Server.PublishServerEventContext` 复用 RF4SS 的共享隧道接桩。
原有 `PublishServerEvent` 入口保持兼容，Mod 动作取消时不会再无限占用事件写入，
也不会为 OFCM 额外打开端口。
