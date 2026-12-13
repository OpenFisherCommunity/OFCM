# Server Overlay

OFCM 不复制、不打包、也不维护 `rf4_server_simulator` 本体。服务端能力以补丁和独立模块的形式叠加到用户自己的上游 checkout。

## 版本锁定

`upstream.lock.json` 固定了已验证的上游提交、稳定版本、Go 版本和客户端版本。当前基线：

```text
rf4_server_simulator main@5cdae93eff49c6944a8e3947fd15652e0dcc13fb
stable v0.1.13
RF4 4.0.25034
Go 1.27.3
```

上游发生变化时，不应直接覆盖锁文件；应先更新 patch、在干净 checkout 中重放、跑完整测试，再提交新的锁文件与 patch。

## 应用

```powershell
git clone https://github.com/OpenFisherCommunity/rf4_server_simulator.git D:\Code\rf4_server_simulator
git -C D:\Code\rf4_server_simulator checkout 5cdae93eff49c6944a8e3947fd15652e0dcc13fb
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
