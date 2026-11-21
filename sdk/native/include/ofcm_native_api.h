#ifndef OFCM_NATIVE_API_H
#define OFCM_NATIVE_API_H

#include <stddef.h>
#include <stdint.h>

#if defined(_WIN32)
#define OFCM_NATIVE_EXPORT __declspec(dllexport)
#define OFCM_CALL __cdecl
#else
#define OFCM_NATIVE_EXPORT __attribute__((visibility("default")))
#define OFCM_CALL
#endif

#ifdef __cplusplus
extern "C" {
#endif

#define OFCM_NATIVE_ABI_VERSION 1u

enum OfcmLogLevel {
    OFCM_LOG_DEBUG = 0,
    OFCM_LOG_INFO = 1,
    OFCM_LOG_WARN = 2,
    OFCM_LOG_ERROR = 3
};

typedef void (OFCM_CALL *ofcm_log_fn)(
    int32_t level,
    const char* message,
    const char* exception_text);

typedef void* (OFCM_CALL *ofcm_get_module_base_fn)(const char* module_name);
typedef void* (OFCM_CALL *ofcm_get_export_fn)(const char* module_name, const char* export_name);

/* Synchronous RPC bridge. Call from a worker thread, never the Unity main thread. */
typedef int32_t (OFCM_CALL *ofcm_rpc_call_fn)(
    const char* method,
    const char* payload_json,
    char* result_buffer,
    size_t result_capacity,
    size_t* result_written,
    char* error_buffer,
    size_t error_capacity,
    size_t* error_written);

#define OFCM_NATIVE_HOOK_ABI_VERSION 1u

enum OfcmHookReportStatus {
    OFCM_HOOK_STATUS_UNKNOWN = 0,
    OFCM_HOOK_STATUS_INSTALLED = 1,
    OFCM_HOOK_STATUS_REMOVED = 2,
    OFCM_HOOK_STATUS_FAILED = 3
};

typedef int32_t (OFCM_CALL *ofcm_resolve_hook_fn)(
    const char* hook_id,
    void** address,
    char* error_buffer,
    size_t error_capacity,
    size_t* error_written);

typedef int32_t (OFCM_CALL *ofcm_report_hook_fn)(
    const char* hook_id,
    int32_t status,
    const char* detail);

typedef struct OfcmNativeHookApiV1 {
    uint32_t abi_version;
    uint32_t struct_size;
    ofcm_resolve_hook_fn resolve_hook;
    ofcm_report_hook_fn report_hook;
} OfcmNativeHookApiV1;

typedef const OfcmNativeHookApiV1* (OFCM_CALL *ofcm_get_hook_api_fn)(void);

typedef struct OfcmNativeHostApiV1 {
    uint32_t abi_version;
    uint32_t struct_size;
    const char* mod_id;
    const char* mod_dir;
    const char* game_version;
    const char* manifest_json;
    ofcm_log_fn log;
    ofcm_get_module_base_fn get_module_base;
    ofcm_get_export_fn get_export;
    ofcm_rpc_call_fn rpc_call;
    /* Appended without changing ABI v1. Old Mods may ignore it when checking
       struct_size before reading the field. */
    ofcm_get_hook_api_fn get_hook_api;
} OfcmNativeHostApiV1;

OFCM_NATIVE_EXPORT uint32_t OFCM_CALL ofcm_native_api_version(void);
OFCM_NATIVE_EXPORT int32_t OFCM_CALL ofcm_native_load(const OfcmNativeHostApiV1* host);
OFCM_NATIVE_EXPORT void OFCM_CALL ofcm_native_game_ready(void);
OFCM_NATIVE_EXPORT void OFCM_CALL ofcm_native_session_started(
    const char* player_id,
    const char* server_endpoint,
    int32_t private_server);
OFCM_NATIVE_EXPORT void OFCM_CALL ofcm_native_session_ended(void);
OFCM_NATIVE_EXPORT void OFCM_CALL ofcm_native_shutdown(void);

#ifdef __cplusplus
}
#endif

#endif