#include "ofcm_native_api.h"

static const OfcmNativeHostApiV1* g_host;
static const OfcmNativeHookApiV1* g_hook_api;

OFCM_NATIVE_EXPORT uint32_t OFCM_CALL ofcm_native_api_version(void) {
    return OFCM_NATIVE_ABI_VERSION;
}

OFCM_NATIVE_EXPORT int32_t OFCM_CALL ofcm_native_load(const OfcmNativeHostApiV1* host) {
    if (!host || host->abi_version != OFCM_NATIVE_ABI_VERSION) return 1;
    g_host = host;
    if (host->struct_size >= offsetof(OfcmNativeHostApiV1, get_hook_api) +
                             sizeof(host->get_hook_api) && host->get_hook_api) {
        g_hook_api = host->get_hook_api();
        if (g_hook_api && g_hook_api->abi_version != OFCM_NATIVE_HOOK_ABI_VERSION) {
            g_hook_api = NULL;
        }
    }
    if (host->log) {
        host->log(OFCM_LOG_INFO,
                  g_hook_api ? "OFCM native sample loaded; hook API available"
                             : "OFCM native sample loaded; hook API unavailable",
                  NULL);
    }
    return 0;
}

OFCM_NATIVE_EXPORT void OFCM_CALL ofcm_native_game_ready(void) {
    void* base = g_host && g_host->get_module_base
        ? g_host->get_module_base("GameAssembly.dll") : NULL;
    if (g_host && g_host->log && base) {
        g_host->log(OFCM_LOG_INFO, "GameAssembly.dll resolved", NULL);
    }
}

OFCM_NATIVE_EXPORT void OFCM_CALL ofcm_native_session_started(
    const char* player_id, const char* server_endpoint, int32_t private_server) {
    (void)player_id;
    (void)server_endpoint;
    if (g_host && g_host->log && private_server) {
        g_host->log(OFCM_LOG_INFO, "Private-server session started", NULL);
    }
}

OFCM_NATIVE_EXPORT void OFCM_CALL ofcm_native_session_ended(void) {
    if (g_host && g_host->log) g_host->log(OFCM_LOG_DEBUG, "Session ended", NULL);
}

OFCM_NATIVE_EXPORT void OFCM_CALL ofcm_native_shutdown(void) {
    if (g_host && g_host->log) g_host->log(OFCM_LOG_INFO, "OFCM native sample shutdown", NULL);
    g_host = NULL;
    g_hook_api = NULL;
}
