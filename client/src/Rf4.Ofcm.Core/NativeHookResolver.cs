using System.Globalization;
using System.Runtime.InteropServices;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

internal sealed class HookPattern
{
    private HookPattern(byte[] bytes, bool[] mask)
    {
        Bytes = bytes;
        Mask = mask;
    }

    public byte[] Bytes { get; }
    public bool[] Mask { get; }
    public int Length => Bytes.Length;
    public int FirstFixedIndex { get; private init; }

    public static bool TryParse(string value, out HookPattern pattern, out string error)
    {
        pattern = null!;
        error = string.Empty;
        var tokens = value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0)
        {
            error = "empty_pattern";
            return false;
        }

        var bytes = new byte[tokens.Length];
        var mask = new bool[tokens.Length];
        var firstFixed = -1;
        for (var index = 0; index < tokens.Length; index++)
        {
            var token = tokens[index];
            if (token is "?" or "??")
            {
                continue;
            }
            if (token.Length != 2 || !byte.TryParse(token, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out bytes[index]))
            {
                error = $"invalid_pattern_token:{token}";
                return false;
            }
            mask[index] = true;
            if (firstFixed < 0)
            {
                firstFixed = index;
            }
        }
        if (firstFixed < 0)
        {
            error = "pattern_has_no_fixed_bytes";
            return false;
        }

        pattern = new HookPattern(bytes, mask) { FirstFixedIndex = firstFixed };
        return true;
    }

    public bool Matches(ReadOnlySpan<byte> data, int offset)
    {
        if (offset < 0 || offset + Length > data.Length || data[offset + FirstFixedIndex] != Bytes[FirstFixedIndex])
        {
            return false;
        }
        for (var index = 0; index < Length; index++)
        {
            if (Mask[index] && data[offset + index] != Bytes[index])
            {
                return false;
            }
        }
        return true;
    }
}

internal sealed record NativeHookReport(string HookId, string State, string Detail, string Address);

internal sealed class NativeHookResolver
{
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint ProcessVmRead = 0x0010;

    private readonly Dictionary<string, HookDescriptor> _hooks;
    private readonly Dictionary<string, IntPtr> _resolved = new(StringComparer.Ordinal);
    private readonly object _gate = new();
    private readonly IOfcmLogger _log;
    private readonly Action<NativeHookReport>? _onReport;

    public NativeHookResolver(IReadOnlyList<HookDescriptor> hooks, IOfcmLogger log, Action<NativeHookReport>? onReport = null)
    {
        _hooks = hooks.ToDictionary(hook => hook.Id, StringComparer.Ordinal);
        _log = log;
        _onReport = onReport;
    }

    public bool TryResolve(string hookId, out IntPtr address, out string error)
    {
        address = IntPtr.Zero;
        error = string.Empty;
        if (!_hooks.TryGetValue(hookId, out var hook))
        {
            error = "hook_not_declared";
            return false;
        }

        lock (_gate)
        {
            if (_resolved.TryGetValue(hookId, out address) && address != IntPtr.Zero)
            {
                return true;
            }
        }

        if (!TryResolveTarget(hook, out address, out error))
        {
            _log.Warn($"Native hook '{hookId}' resolution failed: {error}.");
            return false;
        }

        lock (_gate)
        {
            _resolved[hookId] = address;
        }
        _log.Info($"Native hook '{hookId}' resolved at 0x{address.ToInt64():X}.");
        Notify(hookId, "resolved", string.Empty, address);
        return true;
    }

    public bool Report(string hookId, int status, string? detail)
    {
        if (!_hooks.ContainsKey(hookId))
        {
            _log.Warn($"Native hook report rejected for undeclared ID '{hookId}'.");
            return false;
        }

        var detailText = string.IsNullOrWhiteSpace(detail) ? string.Empty : detail.Trim();
        var suffix = string.IsNullOrWhiteSpace(detailText) ? string.Empty : $" {detailText}";
        var state = status switch
        {
            1 => "installed",
            2 => "removed",
            3 => "failed",
            _ => "unknown"
        };
        switch (status)
        {
            case 1:
                _log.Info($"Native hook '{hookId}' installed.{suffix}");
                break;
            case 2:
                _log.Info($"Native hook '{hookId}' removed.{suffix}");
                break;
            case 3:
                _log.Error($"Native hook '{hookId}' failed.{suffix}");
                break;
            default:
                _log.Info($"Native hook '{hookId}' status={status}.{suffix}");
                break;
        }
        Notify(hookId, state, detailText, IntPtr.Zero);
        return true;
    }

    private void Notify(string hookId, string state, string detail, IntPtr address)
    {
        if (_onReport is null)
        {
            return;
        }
        try
        {
            _onReport(new NativeHookReport(
                hookId,
                state,
                detail,
                address == IntPtr.Zero ? string.Empty : $"0x{address.ToInt64():X}"));
        }
        catch (Exception exception)
        {
            _log.Warn($"Native hook '{hookId}' status callback failed.", exception);
        }
    }

    private bool TryResolveTarget(HookDescriptor hook, out IntPtr address, out string error)
    {
        address = IntPtr.Zero;
        error = string.Empty;
        var module = FindModule(hook.Module);
        if (module == IntPtr.Zero)
        {
            error = $"module_not_loaded:{hook.Module}";
            return false;
        }
        if (!TryGetModuleInfo(module, out var baseAddress, out var moduleSize))
        {
            error = $"module_info_unavailable:{hook.Module}";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(hook.Export))
        {
            address = GetProcAddress(module, hook.Export);
            if (address == IntPtr.Zero)
            {
                error = $"export_not_found:{hook.Export}";
                return false;
            }
        }
        else if (!string.IsNullOrWhiteSpace(hook.Rva))
        {
            if (!TryParseRva(hook.Rva, out var rva) || rva >= moduleSize)
            {
                error = $"rva_invalid:{hook.Rva}";
                return false;
            }
            address = baseAddress + checked((int)rva);
        }
        else if (!string.IsNullOrWhiteSpace(hook.Pattern))
        {
            if (!HookPattern.TryParse(hook.Pattern, out var pattern, out error))
            {
                return false;
            }
            if (!TryFindPattern(baseAddress, moduleSize, pattern, out address, out var duplicateMatch))
            {
                error = duplicateMatch ? "pattern_not_unique" : "pattern_not_found";
                return false;
            }
        }
        else
        {
            error = "hook_target_missing";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(hook.Prologue))
        {
            if (!HookPattern.TryParse(hook.Prologue, out var prologue, out error))
            {
                return false;
            }
            var actual = ReadBytes(address, prologue.Length);
            if (actual is null || !prologue.Matches(actual, 0))
            {
                error = "prologue_mismatch";
                address = IntPtr.Zero;
                return false;
            }
        }
        return true;
    }

    private static IntPtr FindModule(string moduleName)
    {
        var handle = GetModuleHandleW(moduleName);
        if (handle != IntPtr.Zero || moduleName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            return handle;
        }
        return GetModuleHandleW(moduleName + ".dll");
    }

    private static bool TryGetModuleInfo(IntPtr module, out IntPtr baseAddress, out uint moduleSize)
    {
        baseAddress = IntPtr.Zero;
        moduleSize = 0;
        var process = GetCurrentProcess();
        if (!GetModuleInformation(process, module, out var info, (uint)Marshal.SizeOf<ModuleInfo>()))
        {
            return false;
        }
        baseAddress = info.BaseOfDll;
        moduleSize = info.SizeOfImage;
        return baseAddress != IntPtr.Zero && moduleSize > 0;
    }

    private static bool TryFindPattern(
        IntPtr baseAddress, uint moduleSize, HookPattern pattern, out IntPtr address, out bool duplicateMatch)
    {
        address = IntPtr.Zero;
        duplicateMatch = false;
        const int chunkSize = 1024 * 1024;
        var overlap = Math.Max(0, pattern.Length - 1);
        long offset = 0;
        while (offset < moduleSize)
        {
            var remaining = (int)Math.Min((long)chunkSize + overlap, moduleSize - offset);
            var buffer = ReadBytes(baseAddress + checked((int)offset), remaining);
            if (buffer is not null)
            {
                var lastStart = buffer.Length - pattern.Length;
                for (var index = 0; index <= lastStart; index++)
                {
                    if (!pattern.Matches(buffer, index))
                    {
                        continue;
                    }
                    var candidate = baseAddress + checked((int)offset + index);
                    if (address == IntPtr.Zero)
                    {
                        address = candidate;
                        continue;
                    }
                    if (candidate == address)
                    {
                        // The chunk overlap can rediscover the same match.
                        continue;
                    }
                    duplicateMatch = true;
                    address = IntPtr.Zero;
                    return false;
                }
            }
            offset += chunkSize;
        }
        return address != IntPtr.Zero;
    }

    private static byte[]? ReadBytes(IntPtr address, int length)
    {
        if (address == IntPtr.Zero || length <= 0)
        {
            return null;
        }
        var buffer = new byte[length];
        var process = OpenProcess(ProcessQueryLimitedInformation | ProcessVmRead, false, (uint)Environment.ProcessId);
        if (process == IntPtr.Zero)
        {
            process = GetCurrentProcess();
        }
        try
        {
            return ReadProcessMemory(process, address, buffer, (nuint)buffer.Length, out var read) && read == (nuint)buffer.Length
                ? buffer
                : null;
        }
        finally
        {
            if (process != GetCurrentProcess())
            {
                CloseHandle(process);
            }
        }
    }

    private static bool TryParseRva(string value, out long rva)
    {
        value = value.Trim();
        if (value.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            return long.TryParse(value[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out rva);
        }
        return long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out rva);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ModuleInfo
    {
        public IntPtr BaseOfDll;
        public uint SizeOfImage;
        public IntPtr EntryPoint;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr GetModuleHandleW(string moduleName);
    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
    private static extern IntPtr GetProcAddress(IntPtr module, string exportName);
    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, uint processId);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadProcessMemory(IntPtr process, IntPtr baseAddress, [Out] byte[] buffer, nuint size, out nuint read);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);
    [DllImport("psapi.dll", SetLastError = true)]
    private static extern bool GetModuleInformation(IntPtr process, IntPtr module, out ModuleInfo info, uint size);
}
