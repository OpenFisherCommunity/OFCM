# OFCM Bundle Tool

检查并生成 OFCM AssetBundle 内容定义。以下命令从仓库根目录执行。

## 安装

```powershell
python -m venv .deps\bundle-tool-venv
.\.deps\bundle-tool-venv\Scripts\python.exe -m pip install -r client\tools\bundle\requirements.txt
```

## 命令

```powershell
$py = .\.deps\bundle-tool-venv\Scripts\python.exe
& $py client\tools\bundle\ofcm_bundle.py inspect assets\pack.bundle
& $py client\tools\bundle\ofcm_bundle.py validate assets\pack.bundle
& $py client\tools\bundle\ofcm_bundle.py manifest assets\pack.bundle `
  --content-id community.example.pack.bundle --bundle-file assets/pack.bundle
```

`validate` 会检查：

- Unity 引擎版本和 UnityFS/BundleFile 元数据；
- AssetBundle 元数据对象和正数 `path_id`；
- `m_AssetBundleName` 唯一性；
- container 资源路径和重复项；
- 所有对象可读取；
- 本地 PPtr 是否存在（Shader 特殊依赖表除外）；
- Mesh IndexBuffer 与 submesh 索引数；
- container PPtr 是否存在；
- 默认拒绝 MonoBehaviour。

`manifest` 从成品读取 SHA-256、Unity 版本、内部 Bundle 名和 CAB 名。用 `--asset-path` 指定容器中的资源，
用 `--asset-kind` 选择类型。可重复传入 `--dependency <OFCM资源ID>` 写入顶层 `dependencies`。
`properties.bundleDependencies` 保留 Unity 原始依赖名称供核对。运行时加载前会核对文件摘要。
`allocate <ModID> <局部名>` 提供导出前可用的名称和 CAB 建议值，不改写现有包。

## 测试

```powershell
.\.deps\bundle-tool-venv\Scripts\python.exe -m unittest discover `
  -s client\tools\bundle -p "test_*.py" -v
```

手工 Bundle 通常不应包含 MonoBehaviour。行为应在 OFCM Mod 运行时挂接。
