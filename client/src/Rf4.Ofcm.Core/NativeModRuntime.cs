using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

internal sealed class NativeModInstance : IRf4Mod, ISessionLifecycleMod, IDisposable
{
    private const uint NativeAbiVersion = 1;
    private const int RpcOk = 0;
    private const int RpcFailed = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeHostApi
    {
        public uint AbiVersion;
        public uint StructSize;
        public IntPtr ModId;
        public IntPtr ModDirectory;
        public IntPtr GameVersion;
        public IntPtr ManifestJson;
        public IntPtr Log;
        public IntPtr GetModuleBase;
        public IntPtr GetExport;
        public IntPtr RpcCall;
        public IntPtr GetHookApi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeHookApi
    {
        public uint AbiVersion;
        public uint StructSize;
        public IntPtr ResolveHook;
        public IntPtr ReportHook;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void LogDelegate(int level, IntPtr message, IntPtr exceptionText);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr GetModuleBaseDelegate(IntPtr moduleName);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr GetExportDelegate(IntPtr moduleName, IntPtr exportName);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int RpcCallDelegate(
        IntPtr method, IntPtr payloadJson, IntPtr resultBuffer, UIntPtr resultCapacity,
        out UIntPtr resultWritten, IntPtr errorBuffer, UIntPtr errorCapacity, out UIntPtr errorWritten);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr GetHookApiDelegate();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int ResolveHookDelegate(
        IntPtr hookId, out IntPtr address, IntPtr errorBuffer, UIntPtr errorCapacity, out UIntPtr errorWritten);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int ReportHookDelegate(IntPtr hookId, int status, IntPtr detail);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate uint NativeVersionDelegate();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NativeLoadDelegate(IntPtr host);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void NativeVoidDelegate();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void NativeSessionDelegate(IntPtr playerId, IntPtr endpoint, int privateServer);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr GetModuleHandleW(string moduleName);
    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
    private static extern IntPtr GetProcAddress(IntPtr module, string exportName);

    private readonly ModContext _context;
    private readonly IntPtr _libraryHandle;
    private readonly NativeLoadDelegate _load;
    private readonly NativeVoidDelegate? _gameReady;
    private readonly NativeSessionDelegate? _sessionStarted;
    private readonly NativeVoidDelegate? _sessionEnded;
    private readonly NativeVoidDelegate? _shutdown;
    private readonly LogDelegate _log;
    private readonly GetModuleBaseDelegate _getModuleBase;
    private readonly GetExportDelegate _getExport;
    private readonly RpcCallDelegate _rpcCall;
    private readonly NativeHookResolver _hookResolver;
    private readonly GetHookApiDelegate _getHookApi;
    private readonly ResolveHookDelegate _resolveHook;
    private readonly ReportHookDelegate _reportHook;
    private readonly IntPtr _hostApiPointer;
    private IntPtr _hookApiPointer;
    private readonly IReadOnlyList<IntPtr> _hostStrings;
    private int _disposed;
    private NativeModInstance(
        ModContext context,
        IntPtr library,
        NativeLoadDelegate load,
        NativeVersionDelegate version,
        NativeVoidDelegate? gameReady,
        NativeSessionDelegate? sessionStarted,
        NativeVoidDelegate? sessionEnded,
        NativeVoidDelegate? shutdown)
    {
        _context = context;
        _libraryHandle = library;
        _load = load;
        _gameReady = gameReady;
        _sessionStarted = sessionStarted;
        _sessionEnded = sessionEnded;
        _shutdown = shutdown;
        _log = OnNativeLog;
        _getModuleBase = OnGetModuleBase;
        _getExport = OnGetExport;
        _rpcCall = OnRpcCall;
        _hookResolver = new NativeHookResolver(context.Manifest.Hooks, context.Logger, PublishHookReport);
        _getHookApi = OnGetHookApi;
        _resolveHook = OnResolveHook;
        _reportHook = OnReportHook;

        var manifestJson = File.Exists(context.Manifest.ManifestPath) ? File.ReadAllText(context.Manifest.ManifestPath) : "{}";
        var strings = new[]
        {
            Marshal.StringToCoTaskMemUTF8(context.ModId),
            Marshal.StringToCoTaskMemUTF8(context.ModDirectory),
            Marshal.StringToCoTaskMemUTF8(context.Manifest.GameVersion),
            Marshal.StringToCoTaskMemUTF8(manifestJson)
        };
        _hostStrings = strings;
        var host = new NativeHostApi
        {
            AbiVersion = NativeAbiVersion,
            StructSize = (uint)Marshal.SizeOf<NativeHostApi>(),
            ModId = strings[0],
            ModDirectory = strings[1],
            GameVersion = strings[2],
            ManifestJson = strings[3],
            Log = Marshal.GetFunctionPointerForDelegate(_log),
            GetModuleBase = Marshal.GetFunctionPointerForDelegate(_getModuleBase),
            GetExport = Marshal.GetFunctionPointerForDelegate(_getExport),
            RpcCall = Marshal.GetFunctionPointerForDelegate(_rpcCall),
            GetHookApi = Marshal.GetFunctionPointerForDelegate(_getHookApi)
        };
        var hookApi = new NativeHookApi
        {
            AbiVersion = 1,
            StructSize = (uint)Marshal.SizeOf<NativeHookApi>(),
            ResolveHook = Marshal.GetFunctionPointerForDelegate(_resolveHook),
            ReportHook = Marshal.GetFunctionPointerForDelegate(_reportHook)
        };
        _hookApiPointer = Marshal.AllocHGlobal(Marshal.SizeOf<NativeHookApi>());
        Marshal.StructureToPtr(hookApi, _hookApiPointer, false);
        _hostApiPointer = Marshal.AllocHGlobal(Marshal.SizeOf<NativeHostApi>());
        Marshal.StructureToPtr(host, _hostApiPointer, false);
        var loaded = _load(_hostApiPointer);
        if (loaded != 0)
        {
            Dispose();
            throw new InvalidOperationException($"Native Mod load failed with status {loaded}: {context.ModId}");
        }
        context.Logger.Info($"Native runtime loaded ABI {version()} with {context.Manifest.Hooks.Count} declared hook(s).");
    }

    public static NativeModInstance Create(ModManifest manifest, ModContext context)
    {
        if (string.IsNullOrWhiteSpace(manifest.NativeEntry))
        {
            throw new InvalidOperationException("nativeEntry is required for native runtime.");
        }
        var path = PathSafety.ResolveExistingFile(manifest.DirectoryPath, manifest.NativeEntry, "nativeEntry");
        var library = NativeLibrary.Load(path);
        try
        {
            var version = RequireExport<NativeVersionDelegate>(library, "ofcm_native_api_version");
            var actualVersion = version();
            if (actualVersion != NativeAbiVersion)
            {
                throw new InvalidOperationException(
                    $"Unsupported OFCM native ABI version {actualVersion}; expected {NativeAbiVersion}.");
            }
            var load = RequireExport<NativeLoadDelegate>(library, "ofcm_native_load");
            return new NativeModInstance(
                context, library, load, version,
                OptionalExport<NativeVoidDelegate>(library, "ofcm_native_game_ready"),
                OptionalExport<NativeSessionDelegate>(library, "ofcm_native_session_started"),
                OptionalExport<NativeVoidDelegate>(library, "ofcm_native_session_ended"),
                OptionalExport<NativeVoidDelegate>(library, "ofcm_native_shutdown"));
        }
        catch
        {
            NativeLibrary.Free(library);
            throw;
        }
    }

    public void OnLoad(IModContext context) { }
    public void OnGameReady() => Invoke(_gameReady, nameof(OnGameReady));

    public void OnSessionStarted(ISessionContext session)
    {
        if (_sessionStarted is null) return;
        var player = Marshal.StringToCoTaskMemUTF8(session.PlayerId ?? string.Empty);
        var endpoint = Marshal.StringToCoTaskMemUTF8(session.ServerEndpoint ?? string.Empty);
        try
        {
            _sessionStarted(player, endpoint, session.IsPrivateServer ? 1 : 0);
        }
        catch (Exception exception)
        {
            _context.Logger.Error("Native OnSessionStarted failed.", exception);
        }
        finally
        {
            Marshal.FreeCoTaskMem(player);
            Marshal.FreeCoTaskMem(endpoint);
        }
    }

    public void OnSessionEnded(ISessionContext session) => Invoke(_sessionEnded, nameof(OnSessionEnded));
    public void OnShutdown() => Invoke(_shutdown, nameof(OnShutdown));
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        if (_hostApiPointer != IntPtr.Zero) Marshal.FreeHGlobal(_hostApiPointer);
        if (_hookApiPointer != IntPtr.Zero) Marshal.FreeHGlobal(_hookApiPointer);
        foreach (var pointer in _hostStrings) Marshal.FreeCoTaskMem(pointer);
        NativeLibrary.Free(_libraryHandle);
    }

    private void Invoke(NativeVoidDelegate? callback, string name)
    {
        if (callback is null) return;
        try { callback(); }
        catch (Exception exception) { _context.Logger.Error($"Native {name} failed.", exception); }
    }

    private void OnNativeLog(int level, IntPtr message, IntPtr exceptionText)
    {
        var text = Marshal.PtrToStringUTF8(message) ?? string.Empty;
        var detail = Marshal.PtrToStringUTF8(exceptionText);
        var logLevel = level switch
        {
            <= 0 => OfcmLogLevel.Debug,
            1 => OfcmLogLevel.Information,
            2 => OfcmLogLevel.Warning,
            _ => OfcmLogLevel.Error
        };
        _context.Logger.Log(logLevel, text,
            string.IsNullOrWhiteSpace(detail) ? null : new InvalidOperationException(detail));
    }

    private IntPtr OnGetModuleBase(IntPtr moduleName)
    {
        var name = Marshal.PtrToStringAnsi(moduleName);
        return string.IsNullOrWhiteSpace(name) ? IntPtr.Zero : GetModuleHandleW(name);
    }

    private IntPtr OnGetExport(IntPtr moduleName, IntPtr exportName)
    {
        var module = OnGetModuleBase(moduleName);
        var name = Marshal.PtrToStringAnsi(exportName);
        return module == IntPtr.Zero || string.IsNullOrWhiteSpace(name)
            ? IntPtr.Zero : GetProcAddress(module, name);
    }

    private void PublishHookReport(NativeHookReport report)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                var payload = JsonSerializer.Serialize(new
                {
                    hooks = new[]
                    {
                        new
                        {
                            id = report.HookId,
                            state = report.State,
                            detail = report.Detail,
                            address = report.Address
                        }
                    }
                });
                var result = await _context.Rpc.CallAsync("ofcm.hook.status", payload, timeout.Token).ConfigureAwait(false);
                if (!result.Ok)
                {
                    _context.Logger.Warn(
                        $"Native hook '{report.HookId}' status upload failed: {result.Error ?? "unknown error"}.");
                }
            }
            catch (Exception exception)
            {
                _context.Logger.Debug($"Native hook status upload skipped: {exception.Message}");
            }
        });
    }

    private IntPtr OnGetHookApi() => _hookApiPointer;

    private int OnResolveHook(
        IntPtr hookId, out IntPtr address, IntPtr errorBuffer, UIntPtr errorCapacity, out UIntPtr errorWritten)
    {
        address = IntPtr.Zero;
        var id = Marshal.PtrToStringUTF8(hookId) ?? string.Empty;
        if (_hookResolver.TryResolve(id, out address, out var error))
        {
            errorWritten = UIntPtr.Zero;
            return 0;
        }
        address = IntPtr.Zero;
        WriteBuffer(errorBuffer, errorCapacity, out errorWritten, error);
        return 1;
    }

    private int OnReportHook(IntPtr hookId, int status, IntPtr detail)
    {
        var id = Marshal.PtrToStringUTF8(hookId) ?? string.Empty;
        var text = detail == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(detail);
        return _hookResolver.Report(id, status, text) ? 0 : 1;
    }

    private int OnRpcCall(
        IntPtr method, IntPtr payloadJson, IntPtr resultBuffer, UIntPtr resultCapacity,
        out UIntPtr resultWritten, IntPtr errorBuffer, UIntPtr errorCapacity, out UIntPtr errorWritten)
    {
        resultWritten = UIntPtr.Zero;
        errorWritten = UIntPtr.Zero;
        var methodName = Marshal.PtrToStringUTF8(method) ?? string.Empty;
        var payload = Marshal.PtrToStringUTF8(payloadJson) ?? "{}";
        ModRpcResult result;
        try
        {
            result = _context.Rpc.CallAsync(methodName, payload, CancellationToken.None)
                .GetAwaiter().GetResult();
        }
        catch (Exception exception)
        {
            WriteBuffer(errorBuffer, errorCapacity, out errorWritten, exception.Message);
            return RpcFailed;
        }
        if (result.Ok)
        {
            WriteBuffer(resultBuffer, resultCapacity, out resultWritten, result.ResultJson);
            return RpcOk;
        }
        WriteBuffer(errorBuffer, errorCapacity, out errorWritten, result.Error ?? "RPC failed");
        return RpcFailed;
    }

    private static void WriteBuffer(IntPtr buffer, UIntPtr capacity, out UIntPtr written, string text)
    {
        written = UIntPtr.Zero;
        if (buffer == IntPtr.Zero || capacity == UIntPtr.Zero) return;
        var bytes = Encoding.UTF8.GetBytes(text);
        var limit = checked((int)Math.Min((ulong)capacity.ToUInt64() - 1, (ulong)bytes.Length));
        if (limit > 0) Marshal.Copy(bytes, 0, buffer, limit);
        Marshal.WriteByte(buffer, limit, 0);
        written = (UIntPtr)(uint)(limit + 1);
    }

    private static T RequireExport<T>(IntPtr library, string name) where T : Delegate =>
        OptionalExport<T>(library, name) ?? throw new InvalidOperationException($"Native export not found: {name}");

    private static T? OptionalExport<T>(IntPtr library, string name) where T : Delegate
    {
        if (!NativeLibrary.TryGetExport(library, name, out var address)) return null;
        return Marshal.GetDelegateForFunctionPointer<T>(address);
    }
}