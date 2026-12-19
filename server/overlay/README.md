# Server Overlay

OFCM 不复制、不打包、也不维护 `rf4_server_simulator` 本体。服务端能力以补丁和独立模块的形式叠加到用户自己的上游 checkout。

## 版本锁定

`upstream.lock.json` 固定了已验证的上游提交、稳定版本、Go 版本和客户端版本。当前基线：

```text
rf4_server_simulator main@93a6029b4aaf58e625c56a3c4cb1b401a634393d
stable v0.1.13
RF4 4.0.25034
Go 1.27.3
```

本版需要上游的 `ItemCatalog`、`ItemOrigin`、`gamehost` 和 `gatewayhost` 接口。锁文件的 `commit` 决定实际检出版本，`ref` 记录来源。换用其他提交前，请重新生成补丁并在干净检出中跑完测试。详见[扩展接口分工](../../docs/SERVER_OVERLAY.md#物品扩展接口)。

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
