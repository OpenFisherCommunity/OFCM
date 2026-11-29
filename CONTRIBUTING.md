# Contributing

## 范围

欢迎提交客户端宿主、服务端 Overlay、Native SDK、示例、测试和最终态文档。不要提交 RF4 游戏二进制、`GameAssembly.dll`、metadata、数据库、日志、私钥、证书或上游仓库的完整副本。

## 必须先通过

客户端纯逻辑测试：

```powershell
dotnet build .\client\tests\Rf4.Ofcm.Tests\Rf4.Ofcm.Tests.csproj -c Debug
dotnet run --project .\client\tests\Rf4.Ofcm.Tests\Rf4.Ofcm.Tests.csproj -c Debug --no-build
```

服务端 Overlay：

```powershell
.\server\overlay\verify.ps1
```

公开目录约束：

```powershell
.\scripts\check-public-tree.ps1
```

## 版本更新

修改服务端时应同时更新：

- `server/overlay/upstream.lock.json`；
- `server/overlay/patches/core.patch`；
- `server/overlay/files/`；
- `docs/SERVER_OVERLAY.md` 和 README 兼容表。

只改锁文件版本号而不重新生成、重放和测试 patch 的 PR 不会被接受。

## Mod 内容

- 内容 ID 必须属于 Mod 命名空间。
- 不提交真实玩家数据。
- 不在代码中硬编码官方服务器地址或私有 token。
- 示例只能连接 `rf4mock`、loopback 或显式配置的模拟器地址。
- 文档只记录最终操作方式，不提交一次性事故日志和反复决策记录。

## 提交

推荐小而明确的提交。提交信息说明行为变化和验证命令，不要只写“update”。