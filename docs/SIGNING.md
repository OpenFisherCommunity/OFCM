# 签名

OFCM 使用 Ed25519 PKCS#8 私钥 PEM 对 Mod 包内容签名。私钥永远不要提交到仓库或客户端包。

## 生成密钥

在应用 Overlay 后的服务端仓库中构建：

```powershell
go run .\cmd\ofcm-sign keygen --out .\ofcm-signing-key.pem
```

输出包含 `keyId` 和 base64 公钥。私钥文件权限应为仅当前用户可读。

## 签名 Mod

```powershell
go run .\cmd\ofcm-sign sign `
  --dir .\ofcm-mods\community.example.lake `
  --publisher community.example `
  --key .\ofcm-signing-key.pem
```

签名文档写入 Mod 目录，覆盖 `mod.json ID`、版本、文件列表和内容哈希。安装时服务端会重新计算文件哈希。

## 验证

```powershell
go run .\cmd\ofcm-sign verify `
  --dir .\ofcm-mods\community.example.lake `
  --trust .\ofcm-mods\.ofcm-trust.json
```

Trust Store 记录：

- publisher ID；
- key ID；
- 公钥；
- 是否撤销。

## 策略

- 没有信任记录的签名不能视为可信。
- 密钥撤销后，新安装和再次验证应失败。
- 发版升级使用新 key 时先更新 Trust Store 并保留旧 key 验证窗口。
- 签名只证明包内容未被篡改，不证明 Mod 行为安全。