using System.Reflection;
using System.Text;
using HarmonyLib;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.MapTeleportSample;

// 游戏地图点击 hook。OFCM 宿主没有暴露游戏地图 UI 的点击事件，本 hook 用
// Harmony（mod 自带 Lib.Harmony 引用，运行时与 BepInEx 的 HarmonyX 共存）在
// 探测到的地图 UI 点击方法上打 prefix，从参数里提取世界坐标。
//
// 混淆类型名无法预知，所以分两步走：
//   1. RunProbe（!tp-probe）：把名字含 map/world 的 RF4.Client 类型及其疑似
//      点击成员 dump 到日志，供 mod 作者在实机里挑选；
//   2. settings.clickTypeName + clickMethodName 钉名后直接 patch；未钉名时按
//      候选启发式尝试，全部失败则降级提示改用 !tp 命令。
//
// prefix 里的位置写入发生在游戏 UI 点击线程（Unity 主线程），符合 interop 的
// 线程约定。
public sealed class MapClickHook
{
    private static readonly string[] ClickMethodHints =
    {
        "onclick", "onmapclick", "clickspot", "spotclick", "onspotclicked", "selectspot",
    };

    private static MapClickHook? _active;

    private readonly IModContext _context;
    private readonly Action<double, double> _onWorldClick;
    private Harmony? _harmony;

    public MapClickHook(IModContext context, Action<double, double> onWorldClick)
    {
        _context = context;
        _onWorldClick = onWorldClick;
    }

    public bool Installed { get; private set; }

    public void TryInstall()
    {
        if (Installed)
        {
            return;
        }
        var interop = _context.Interop;
        if (!interop.IsAvailable)
        {
            _context.Logger.Warn("Map click hook unavailable: interop not ready.");
            _context.Ui.Notify("地图点击传送不可用（interop 未就绪），请改用 !tp 命令", 8);
            return;
        }
        _harmony = new Harmony("community.ofcm.map-teleport.click");

        var pinned = ResolvePinnedTarget();
        if (pinned is not null && TryPatch(pinned.Value))
        {
            Installed = true;
            _context.Logger.Info($"Map click hook installed on {pinned.Value.Type}.{pinned.Value.Method}.");
            _context.Ui.Notify("地图点击传送已启用：打开地图点击任意位置即可传送", 6);
            return;
        }

        foreach (var candidate in EnumerateClickCandidates())
        {
            if (TryPatch(candidate))
            {
                Installed = true;
                _context.Logger.Info(
                    $"Map click hook installed via probe on {candidate.Type}.{candidate.Method}. " +
                    "建议把这两个名字写进 settings.clickTypeName / clickMethodName 固化。");
                _context.Ui.Notify("地图点击传送已启用（探测命中，建议钉名固化）", 6);
                return;
            }
        }
        _context.Logger.Warn(
            "Map click hook not installed: no click target found. Run !tp-probe and pin names in settings.");
        _context.Ui.Notify("地图点击传送未启用：运行 !tp-probe 探测后在 settings 钉名，或改用 !tp 命令", 10);
    }

    public void Uninstall()
    {
        if (!Installed)
        {
            return;
        }
        _harmony?.UnpatchAll("community.ofcm.map-teleport.click");
        Installed = false;
        if (_active == this)
        {
            _active = null;
        }
    }

    private (string Type, string Method)? ResolvePinnedTarget()
    {
        _context.Settings.TryGetValue("clickTypeName", out var typeName);
        _context.Settings.TryGetValue("clickMethodName", out var methodName);
        if (string.IsNullOrWhiteSpace(typeName) || string.IsNullOrWhiteSpace(methodName))
        {
            return null;
        }
        return (typeName.Trim(), methodName.Trim());
    }

    private bool TryPatch((string Type, string Method) target)
    {
        try
        {
            var managedType = AccessTools.TypeByName(target.Type);
            if (managedType is null)
            {
                return false;
            }
            var method = AccessTools.Method(managedType, target.Method);
            if (method is null || _harmony is null)
            {
                return false;
            }
            _active = this;
            var prefix = typeof(MapClickHook).GetMethod(nameof(Prefix), BindingFlags.NonPublic | BindingFlags.Static);
            _harmony.Patch(method, prefix: new HarmonyMethod(prefix));
            return true;
        }
        catch (Exception ex)
        {
            _active = null;
            _context.Logger.Warn($"Map click hook patch failed on {target.Type}.{target.Method}: {ex.Message}");
            return false;
        }
    }

    // Harmony prefix 是静态方法；单 mod 单 hook 用静态实例满足示例用途。
    private static void Prefix(object[] __args)
    {
        if (__args is null || __args.Length == 0 || _active is null)
        {
            return;
        }
        double? x = null;
        double? z = null;
        foreach (var argument in __args)
        {
            if (argument is null)
            {
                continue;
            }
            var argumentType = argument.GetType();
            if (argumentType.Name.Equals("Vector3", StringComparison.Ordinal))
            {
                var vx = argumentType.GetProperty("x")?.GetValue(argument);
                var vz = argumentType.GetProperty("z")?.GetValue(argument);
                if (vx is not null && vz is not null)
                {
                    x = Convert.ToDouble(vx);
                    z = Convert.ToDouble(vz);
                    break;
                }
            }
            else if (argument is float or double && x is null)
            {
                x = Convert.ToDouble(argument);
            }
            else if (argument is float or double && x.HasValue && !z.HasValue)
            {
                z = Convert.ToDouble(argument);
            }
        }
        if (x.HasValue && z.HasValue && Math.Abs(x.Value) < 1e6 && Math.Abs(z.Value) < 1e6)
        {
            _active._onWorldClick.Invoke(x.Value, z.Value);
        }
    }

    private IEnumerable<(string Type, string Method)> EnumerateClickCandidates()
    {
        foreach (var typeName in CollectCandidateTypeNames(_context.Interop))
        {
            var managedType = AccessTools.TypeByName(typeName);
            if (managedType is null)
            {
                continue;
            }
            foreach (var method in managedType.GetMethods(
                         BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static))
            {
                if (ClickMethodHints.Any(hint => method.Name.Contains(hint, StringComparison.OrdinalIgnoreCase)))
                {
                    yield return (typeName, method.Name);
                }
            }
        }
    }

    private static IEnumerable<string> CollectCandidateTypeNames(IGameInteropApi interop)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var hint in new[] { "map", "world" })
        {
            foreach (var descriptor in interop.FindTypes(hint, 120))
            {
                var fullName = descriptor.FullName;
                if (fullName.StartsWith("RF4.Client.", StringComparison.Ordinal) &&
                    !fullName.Contains("UI.", StringComparison.Ordinal) &&
                    seen.Add(fullName))
                {
                    yield return fullName;
                }
            }
        }
    }

    // !tp-probe：把名字含 map/world 的 RF4.Client 类型、其疑似点击方法与位置
    // 成员写进日志，供作者挑选后钉进 settings。
    public static void RunProbe(IModContext context)
    {
        var output = new StringBuilder();
        var interop = context.Interop;
        if (!interop.IsAvailable)
        {
            output.AppendLine("interop 不可用（游戏 API 未就绪）");
        }
        else
        {
            var typeNames = CollectCandidateTypeNames(interop).ToList();
            output.AppendLine($"探测到 {typeNames.Count} 个 RF4.Client.*Map*/World* 类型：");
            foreach (var typeName in typeNames.Take(30))
            {
                output.AppendLine($"  TYPE {typeName}");
                var managedType = AccessTools.TypeByName(typeName);
                if (managedType is null)
                {
                    continue;
                }
                foreach (var method in managedType.GetMethods(
                             BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static))
                {
                    if (ClickMethodHints.Any(hint => method.Name.Contains(hint, StringComparison.OrdinalIgnoreCase)))
                    {
                        var parameters = string.Join(", ", method.GetParameters()
                            .Select(p => $"{p.ParameterType.Name} {p.Name}"));
                        output.AppendLine($"    CLICK {methodName(method)}({parameters})  ← settings.clickMethodName 候选");
                    }
                }
                foreach (var member in managedType.GetMembers(
                             BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
                {
                    if (member.Name.Contains("position", StringComparison.OrdinalIgnoreCase) ||
                        member.Name.Contains("worldpos", StringComparison.OrdinalIgnoreCase))
                    {
                        output.AppendLine($"    MEMBER {member.MemberType} {member.Name}  ← 坐标成员候选");
                    }
                }
            }
            output.AppendLine("把选中的类型/方法名填进 mod.json settings.clickTypeName / clickMethodName 后重启游戏。");
        }
        context.Logger.Info($"!tp-probe dump:\n{output}");
        context.Ui.Notify("探测完成，日志已输出候选类型与方法", 6);
    }

    private static string methodName(MethodInfo method) => method.Name;
}
