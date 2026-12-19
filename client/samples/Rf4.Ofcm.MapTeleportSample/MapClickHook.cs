using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Linq;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.MapTeleportSample;

// 游戏纸图点击 hook（纯反射实现，无编译期 Unity 引用）。
//
// 原理：RUIPaperMapWidget.Update 每帧把鼠标悬停处的地图/世界坐标算好用于
// "x:y" 显示（反编译公式：RUIRoot.giaimnofkod(鼠标屏幕位置, m_texture)
// → 局部坐标 → (局部 - texturePapermapOffset) / texturePapermapScale / 5），
// 但不落盘。本 hook patch 同一个 Update：按相同公式计算悬停坐标并记录，
// 右键松开的一帧取最近值交给 mod（弹确认面板后传送）。
//
// settings.clickTypeName 可钉死 widget 类型；未设置时按 map/world 关键词探测。
// settings.debug=true 时按 2 秒节流输出计算结果。
public sealed class MapClickHook
{
    private static MapClickHook? _active;

    private readonly IModContext _context;
    private readonly Action<double, double> _onWorldClick;
    private Harmony? _harmony;

    private static (double X, double Z, float At)? _lastConverted;
    private static bool _debugLog;
    private static float _lastDebugAt;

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
        _debugLog = _context.Settings.TryGetValue("debug", out var debug) &&
                    debug.Equals("true", StringComparison.OrdinalIgnoreCase);

        var candidates = new List<string>();
        if (_context.Settings.TryGetValue("clickTypeName", out var pinned) &&
            !string.IsNullOrWhiteSpace(pinned))
        {
            candidates.Add(pinned.Trim());
        }
        candidates.AddRange(CollectCandidateTypeNames(interop)
            .Where(name => !candidates.Contains(name, StringComparer.Ordinal)));

        foreach (var typeName in candidates)
        {
            if (TryPatchUpdate(typeName))
            {
                Installed = true;
                _context.Logger.Info($"Map click hook installed on {typeName}.Update.");
                _context.Ui.Notify("地图点击传送已启用：打开地图右键点击任意位置即可传送", 6);
                return;
            }
        }
        _context.Logger.Warn(
            "Map click hook not installed: no map widget found. Run !tp-probe and pin names in settings.");
        _context.Ui.Notify("地图点击传送未启用：运行 !tp-probe 探测后在 settings 钉名，或改用 !tp 命令", 10);
    }

    internal void ResetHover()
    {
        _lastConverted = null;
        _lastLabelScanAt = float.NegativeInfinity;
        _labelScanFailed = false;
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

    private bool TryPatchUpdate(string typeName)
    {
        try
        {
            var managedType = AccessTools.TypeByName(typeName);
            var update = AccessTools.Method(managedType, "Update");
            if (update is null || _harmony is null)
            {
                return false;
            }
            _active = this;
            var postfix = typeof(MapClickHook).GetMethod(nameof(UpdatePostfix), BindingFlags.NonPublic | BindingFlags.Static);
            _harmony.Patch(update, postfix: new HarmonyMethod(postfix));
            return true;
        }
        catch (Exception ex)
        {
            _active = null;
            _context.Logger.Warn($"Map click hook patch failed on {typeName}.Update: {ex.Message}");
            return false;
        }
    }

    // Update postfix：每 0.25s 扫描场景里的 NGUI 标签，抓取游戏自己计算的
    // "x:y" 悬停世界坐标（已含地图纹理的世界基准，取整到米）；右键松开帧
    // 取最近的标签坐标触发回调。公式换算（ComputeHoverMapPosition）仅作
    // 标签缺失时的兜底。
    private static void UpdatePostfix(object __instance)
    {
        if (_active is null)
        {
            return;
        }
        var now = NowSeconds();
        if (now - _lastLabelScanAt > 0.25f)
        {
            _lastLabelScanAt = now;
            ScanCoordinateLabel(_active._context);
        }
        if (!IsRightButtonReleasedThisFrame())
        {
            return;
        }
        var last = _lastConverted;
        if (last is not null && NowSeconds() - last.Value.At <= 0.6f)
        {
            _lastConverted = null;
            _active._onWorldClick.Invoke(last.Value.X, last.Value.Z);
        }
    }

    private static float _lastLabelScanAt;
    private static bool _labelScanFailed;

    // 场景里能匹配 "整数:整数" 的 NGUI 标签就是地图悬停坐标显示。
    private static void ScanCoordinateLabel(IModContext context)
    {
        if (_labelScanFailed)
        {
            return;
        }
        try
        {
            var interop = context.Interop;
            var labels = interop.FindObjects("UILabel");
            foreach (var label in labels)
            {
                if (interop.TryGetMember(label, "text", out var textObject) &&
                    textObject is string text)
                {
                    var match = Regex.Match(text, @"^\s*(-?\d+)\s*[:：]\s*(-?\d+)\s*$");
                    if (match.Success)
                    {
                        _lastConverted = (
                            double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture),
                            double.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture),
                            NowSeconds());
                        if (_debugLog && NowSeconds() - _lastDebugAt > 2f)
                        {
                            _lastDebugAt = NowSeconds();
                            context.Logger.Info(
                                $"[debug] 标签坐标: ({match.Groups[1].Value}, {match.Groups[2].Value})");
                        }
                        return;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _labelScanFailed = true;
            context.Logger.Warn($"[debug] 坐标标签扫描不可用（公式兜底）: {ex.Message}");
        }
    }

    // 反编译公式（RUIPaperMapWidget.Update）：
    //   local  = RUIRoot.giaimnofkod(鼠标屏幕位置, m_texture)
    //   worldX = (local.x - offset.x) / scale / 5
    //   worldZ = (local.y - offset.y) / scale / 5
    // 屏幕位置改用 UnityEngine.Input.mousePosition（NGUI 的 lastEventPosition
    // 在本构建恒为 0）；全部用纯反射在 interop 代理对象上取值。
    private static (double X, double Z)? ComputeHoverMapPosition(object widget)
    {
        var widgetType = widget.GetType();
        var texture = widgetType.GetProperty("m_texture")?.GetValue(widget);
        var asset = widgetType.GetProperty("asset")?.GetValue(widget);
        if (texture is null || asset is null)
        {
            return null;
        }
        var mousePosition = AccessTools.TypeByName("UnityEngine.Input")?.InvokeMember(
            "mousePosition",
            BindingFlags.GetProperty | BindingFlags.Static | BindingFlags.Public,
            binder: null, target: null, args: null);
        if (mousePosition is null)
        {
            return null;
        }
        var mouseX = (float)Il2CppMemberReader.ReadNumber(mousePosition, "x");
        var mouseY = (float)Il2CppMemberReader.ReadNumber(mousePosition, "y");
        var ruiRoot = AccessTools.TypeByName("RF4.Client.UI.RUIRoot");
        if (ruiRoot is null)
        {
            return null;
        }
        var local = ruiRoot.InvokeMember(
            "giaimnofkod",
            BindingFlags.InvokeMethod | BindingFlags.Static | BindingFlags.Public,
            binder: null, target: null,
            args: new[] { NewVector(AccessTools.TypeByName("UnityEngine.Vector2"), mouseX, mouseY), texture });
        if (local is null)
        {
            return null;
        }
        var offset = asset.GetType().GetProperty("texturePapermapOffset")?.GetValue(asset);
        var scaleObj = asset.GetType().GetProperty("texturePapermapScale")?.GetValue(asset);
        if (offset is null || scaleObj is null)
        {
            return null;
        }
        var localX = Il2CppMemberReader.ReadNumber(local, "x");
        var localY = Il2CppMemberReader.ReadNumber(local, "y");
        var offsetX = Il2CppMemberReader.ReadNumber(offset, "x");
        var offsetY = Il2CppMemberReader.ReadNumber(offset, "y");
        var scale = Convert.ToDouble(scaleObj);
        if (scale <= 0)
        {
            return null;
        }
        if (_debugLog && NowSeconds() - _lastDebugAt > 2f)
        {
            _lastDebugAt = NowSeconds();
            _active!._context.Logger.Info(
                $"[debug] 输入: screen=({mouseX:F0},{mouseY:F0}) " +
                $"local=({localX:F1},{localY:F1}) offset=({offsetX:F1},{offsetY:F1}) scale={scale:F2}");
        }
        return (
            (localX - offsetX) / scale / 5.0,
            (localY - offsetY) / scale / 5.0);
    }

    private static object NewVector(Type vectorType, float x, float y)
    {
        var ctor = vectorType.GetConstructor(new[] { typeof(float), typeof(float) });
        if (ctor is not null)
        {
            return ctor.Invoke(new object[] { x, y });
        }
        var vector = Activator.CreateInstance(vectorType) ?? throw new InvalidOperationException($"无法创建 {vectorType.Name}");
        foreach (var (name, value) in new[] { ("x", x), ("y", y) })
        {
            vectorType.GetField(name)?.SetValue(vector, value);
        }
        return vector;
    }

    private static bool IsRightButtonReleasedThisFrame()
    {
        try
        {
            return AccessTools.TypeByName("UnityEngine.Input")?.InvokeMember(
                "GetMouseButtonUp",
                BindingFlags.InvokeMethod | BindingFlags.Static | BindingFlags.Public,
                binder: null, target: null, args: new object[] { 1 }) is true;
        }
        catch
        {
            return false;
        }
    }

    private static float NowSeconds()
    {
        try
        {
            return Convert.ToSingle(AccessTools.TypeByName("UnityEngine.Time")?.InvokeMember(
                "realtimeSinceStartup",
                BindingFlags.GetProperty | BindingFlags.Static | BindingFlags.Public,
                binder: null, target: null, args: null) ?? 0f);
        }
        catch
        {
            return 0f;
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
                if (fullName.StartsWith("RF4.Client.UI.", StringComparison.Ordinal) &&
                    fullName.Contains("Map", StringComparison.Ordinal) &&
                    seen.Add(fullName))
                {
                    yield return fullName;
                }
            }
        }
    }

    // !tp-probe：把候选地图类型与其位置换算原料 dump 到日志，供钉名与公式校准。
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
            foreach (var typeName in CollectCandidateTypeNames(interop).Take(10))
            {
                output.AppendLine($"TYPE {typeName}");
                var managedType = AccessTools.TypeByName(typeName);
                if (managedType is null)
                {
                    continue;
                }
                const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic |
                                           BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
                foreach (var property in managedType.GetProperties(flags))
                {
                    if (property.PropertyType.Name.Contains("Vector"))
                    {
                        output.AppendLine($"    P {property.PropertyType.Name} {property.Name}");
                    }
                }
            }
            output.AppendLine("把地图 widget 类型名填进 mod.json settings.clickTypeName 后重启游戏。");
        }
        context.Logger.Info($"!tp-probe dump:\n{output}");
        context.Ui.Notify("探测完成，日志已输出候选类型与位置属性", 6);
    }
}
