# Native Mod ABI

头文件：`sdk/native/include/ofcm_native_api.h`。ABI 版本为 `1`。

## 导出函数

| 导出 | 作用 |
|---|---|
| `ofcm_native_api_version` | 返回 `OFCM_NATIVE_ABI_VERSION` |
| `ofcm_native_load` | 接收 `OfcmNativeHostApiV1`，返回 0 表示成功 |
| `ofcm_native_game_ready` | Unity 游戏进入可访问状态 |
| `ofcm_native_session_started` | 模拟器会话开始，带玩家 ID、端点、单机标记 |
| `ofcm_native_session_ended` | 会话结束 |
| `ofcm_native_shutdown` | 插件卸载或进程关闭 |

宿主 API 提供：

- `log`
- `get_module_base`
- `get_export`
- `rpc_call`
- `get_hook_api`

## 兼容性

调用方必须先检查：

```c
if (!host || host->abi_version != OFCM_NATIVE_ABI_VERSION) {
    return 1;
}
```

新增字段只能追加；读取追加字段前检查 `struct_size`，不要假设旧宿主提供该字段。

## Hook API

```c
const OfcmNativeHookApiV1* hooks = host->get_hook_api();
if (hooks && hooks->abi_version == OFCM_NATIVE_HOOK_ABI_VERSION) {
    void* address = NULL;
    char error[512];
    size_t written = 0;
    if (hooks->resolve_hook("lake.update", &address,
            error, sizeof(error), &written) == 0) {
        /* address 已通过 export/rva/pattern 和 prologue 校验 */
    }
}
```

Hook 状态可报告为：

```text
unknown / resolved / installed / removed / failed
```

服务端会将状态写入 `ofcm_hook_status` 并在 Web Manager 展示。

## 线程与安全

- `rpc_call` 只能从工作线程同步调用，不能在 Unity 主线程阻塞。
- Native Mod 是任意代码；OFCM 没有安全沙箱。
- 不要硬编码 RVA。Pattern 必须检查唯一性，Prologue 校验失败必须停止。
- 不要在 `DllMain` 里加载 Unity、创建托管对象或执行耗时操作。
- 进程退出时由宿主调用 `shutdown`；不要依赖 `.NET Finalizer` 或未定义卸载顺序。
- 生成的 DLL 必须与客户端架构、运行时和编译器 ABI 匹配。

## 最小示例

```c
#include "ofcm_native_api.h"

static const OfcmNativeHostApiV1* g_host;

OFCM_NATIVE_EXPORT uint32_t OFCM_CALL ofcm_native_api_version(void) {
    return OFCM_NATIVE_ABI_VERSION;
}

OFCM_NATIVE_EXPORT int32_t OFCM_CALL ofcm_native_load(
    const OfcmNativeHostApiV1* host) {
    if (!host || host->abi_version != OFCM_NATIVE_ABI_VERSION) return 1;
    g_host = host;
    return 0;
}

OFCM_NATIVE_EXPORT void OFCM_CALL ofcm_native_shutdown(void) {
    g_host = 0;
}
```

完整示例见 `samples/native-basic/`。