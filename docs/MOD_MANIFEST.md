# Mod 清单规范

清单文件固定为包根目录下的 `mod.json`。新包使用 `apiVersion: 0.9.0`，旧包可以保留 0.8.0。

## 顶层字段

| 字段 | 必填 | 说明 |
|---|---|---|
| `id` | 是 | 小写命名空间，建议反向域名；只能包含小写字母、数字、点、下划线和连字符 |
| `name` | 是 | 显示名称 |
| `version` | 是 | Mod 版本 |
| `apiVersion` | 是 | OFCM API 版本 |
| `gameVersion` | 建议 | 目标 RF4 版本或 `*` |
| `requiresRuntime` | 否 | 0.9 起按运行端声明需要的内置能力，见[独立水域](INDEPENDENT_WATERS.md) |
| `scope` | 是 | `player` 或 `global` |
| `enabled` | 否 | 默认 `true` |
| `dependencies` | 否 | 必须存在的 Mod ID |
| `loadAfter` | 否 | 仅在目标可加载时排在其后。目标缺失、禁用或校验失败时，声明方仍可加载。可加载的 Mod 之间不能形成排序环。 |
| `client` | 否 | 客户端部分 |
| `server` | 否 | 服务端部分 |
| `shared` | 否 | 双端共享契约 |
| `settings` | 否 | 字符串键值设置 |

## 客户端部分

```json
{
  "client": {
    "enabled": true,
    "runtime": "managed",
    "entry": "Example.Lake.dll",
    "entryType": "Example.LakeMod",
    "contentFiles": ["client/content/items.json"],
    "requiredFiles": ["client/tools/helper.exe", "client/data/names.json"],
    "capabilities": ["state.read", "content.items", "rpc.handle"],
    "hooks": []
  }
}
```

`client.requiredFiles` 可选，用来列出随 Mod 交付的辅助程序、脚本和数据。每项都是相对 Mod 根目录的文件路径，使用 `/` 分隔。不得包含绝对路径、空段、`.`、`..`、通配符、链接或重复路径。不要把外部依赖、可选配置或首次运行才生成的文件列在这里。

SDK 打包和复验时检查文件是否齐全。玩家端的 `doctor`、`validate`、原生准备和加载会在解析依赖时检查已启用的客户端。缺失文件会阻止该 Mod 和依赖它的 Mod 加载，补齐文件后可重新检查。检查仅确认文件存在，不执行程序，也不安装依赖或验证文件内容。旧版 OFCM 会忽略此字段。

### 可选的内容包前置

多个声明式包可以复用同一个托管 Mod 的逻辑。把它的 ID 同时写入 `dependencies` 和 `client.contentProvider`，并列出至少一个内容文件。例如：

```json
{
  "id": "example.lake",
  "version": "1.0.0",
  "apiVersion": "0.9.0",
  "dependencies": ["example.factory"],
  "client": {
    "runtime": "declarative",
    "contentProvider": "example.factory",
    "contentFiles": ["items.json"]
  }
}
```

前置的托管入口实现 `IRf4ContentProvider`，在 `CreatePack(string packId)` 中为每个包返回新的 `IRf4Mod`。宿主在内容预检后用包自己的上下文调用 `OnLoad`，命令、内容和 RPC 归属于包。关闭时先卸载包，再卸载前置。包自身只声明数据，不能同时配置托管或原生入口、库搜索路径或原生补丁。

缺少前置、前置未启用或类型不符时，该包无法加载。返回空值、复用实例或抛出异常会使该包加载失败，宿主会清理它的注册。未指定此字段的声明式包保持原行为。旧宿主可能忽略此字段，分发前请确认宿主已支持该接口。

### Native

```json
{
  "client": {
    "enabled": true,
    "runtime": "native",
    "nativeEntry": "ofcm_native_sample.dll",
    "capabilities": ["hook.install", "module.lookup"],
    "hooks": [
      {
        "id": "lake.update",
        "module": "GameAssembly.dll",
        "pattern": "48 8B ?? ?? ?? ?? ?? 48 85 C0",
        "prologue": "48 8B",
        "mode": "inline"
      }
    ]
  }
}
```

Hook 必须提供 `export`、`rva` 或 `pattern` 之一。Pattern 必须唯一，声明了 `prologue` 时宿主会校验原始字节。

## 服务端部分

```json
{
  "server": {
    "enabled": true,
    "required": true,
    "protocol": "ofcm.mod.v1",
    "runtime": "sidecar",
    "entry": "server/lake-sidecar.exe",
    "contentFiles": ["server/content/items.json"],
    "configWireDirectory": "server/config_wire",
    "capabilities": ["content.items", "items.grant", "chat.send"],
    "expectedClientContentHash": "",
    "stateSchemaVersion": 1
  }
}
```

- `required=true` 表示客户端没有匹配契约时拒绝进入。
- `entry` 是 sidecar 可执行文件，使用 `ofcm.mod.v1` stdio JSON。
- 服务端不能直接链接上游 Go 内部包。
- 服务端内容文件由 OFCM 扫描、校验、持久化和玩家隔离解析。
- `configWireDirectory` 声明该 Mod 需要的原生 `config_wire` 资源目录。它是全局单例资源：
  多个启用 Mod 声明不同内容时启动失败；内容指纹完全相同才允许复用。目录内必须包含
  `index.json` 与 `type_1.bin` 至 `type_9.bin`，OFCM 启动时会校验文件大小、SHA1 和版本表。

## 共享契约

```json
{
  "shared": {
    "contractFile": "shared/contract.json",
    "contractVersion": 1,
    "files": ["shared/items.json", "shared/maps.json"]
  }
}
```

共享契约中的 ID、DTO、能力名和内容版本必须两端一致；纯服务端平衡参数不应进入共享契约哈希。

## 校验规则

- Mod ID 必须唯一。
- 依赖必须存在；循环依赖整组拒绝。
- 路径必须位于包内，拒绝符号链接逃逸和 ZIP Slip。
- 内容 ID 必须以 `mod.id + "."` 开头。新包可以省略内容条目的 `id`，让 OFCM 按 Mod、种类和局部名[自动分配内容 ID](CONTENT_API.md#自动分配内容-id)。Mod 本身的 ID 仍须唯一。
- 物品 numeric ID 由 OFCM 客户端在真实游戏目录上统一分配并持久化；Mod 内容文件不得自行声明或占用固定 ID。分配结果通过 `/ofcm/v1/item-bindings` 回传服务端。
- 声明 `hook.install` 才能提交 Hook 状态和安装 Hook。

## Native Client Patches

Native scene/file patches are optional and are installed before the game process starts:

```json
{
  "client": {
    "runtime": "declarative",
    "native": {
      "region": "CN",
      "baseline": {
        "globalgamemanagersSha256": "<clean-client-hash>"
      },
      "files": [
        {
          "id": "resources",
          "path": "rf4_x64_Data/resources.assets",
          "source": "client/native/resources.assets",
          "mode": "copy",
          "baseSha256": "<clean-client-hash>",
          "targetSha256": "<target-file-hash>",
          "backup": true,
          "required": true
        }
      ],
      "managedScenes": [
        {
          "sceneName": "level_local_example",
          "sceneAssetPath": "Assets/Levels/level_local_example/level_local_example.unity",
          "source": "client/native/level29"
        }
      ]
    }
  }
}
```

`native.files` target paths are global. `managedScenes` do not contain build indexes or a
`globalgamemanagers` payload: OFCM reads the clean baseline, allocates persistent scene
indexes (26 built-in RF4 scenes make the first custom scene `level29`), copies each scene
source to its allocated `levelNN`, and semantically merges BuildSettings once for all
enabled mods. Legacy `buildScenes` remains readable for compatibility but is not the
production format because it cannot support simultaneous map mods safely. See
`ASSET_RESOURCE_SPEC.md`.

`native.files[].mode` accepts:

- `copy`: the source bytes are the target bytes and `targetSha256` must match the source;
- `qdp`: the source is a QDP1 patch applied against the declared `baseSha256` target file,
  and `targetSha256` verifies the materialized result. OFCM supports both COPY and LITERAL
  opcodes and rejects unknown opcodes or out-of-range COPY spans.

For a QDP file with multiple supported originals, keep the primary `source`, `baseSha256`
and `targetSha256` and add a `variants` array to that file. Each entry contains the
same three fields for one additional baseline. Use distinct hashes across all inputs
and outputs. The SDK checks required sources, and the client selects by SHA-256 of
the original file (the transaction backup during reconciliation). An installed target
is recognized by its output digest. Unknown bases block preparation. All variants share
one owner, target path and backup policy. Variants are unavailable for shared additive
files and the pinned fish, bait and lure catalogs.

### Shared native bundles

An exclusive target rejects other writers. For shared additions every author sets
`"merge": "unityfs-additive"` on a required, backed-up `mode: "qdp"` file.
Each QDP must independently target the same original SHA-256. Declare the digest
of your own decoded donor as `targetSha256`. OFCM computes the combined hash.
Even a single additive donor undergoes structural comparison with the original.
The Player processes contributors in ordinal Mod ID order and records one backup
and one output per path. No Mod may deploy DLLs as native patch targets.

Use independent AssetBundles first. For restrictions and diagnostics see
[resource ownership](ASSET_RESOURCE_SPEC.md#file-ownership).

CLI:

```text
ofcm native plan    <mods-dir> --game-dir <game-dir> --python <python-exe>
ofcm native apply   <mods-dir> --game-dir <game-dir> --python <python-exe>
ofcm native verify  --game-dir <game-dir>
ofcm native restore --game-dir <game-dir>
```
