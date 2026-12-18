using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.LanMultiInstance;

// The native manifest takes effect before Unity starts. The managed part only
// identifies each test client and keeps it ticking when a sibling has focus.
public sealed class LanMultiInstanceMod : Rf4ModBase
{
    private IDisposable? _scenes;
    private IOfcmLogger? _log;
    private PropertyInfo? _background;
    private IntPtr _window;
    private string _title = "";
    private string _originalTitle = "";

    public override void OnLoad(IModContext context)
    {
        _log = context.Logger;
        var slot = Environment.GetEnvironmentVariable("OFCM_LAN_SLOT");
        var label = int.TryParse(slot, out var number) && number > 0 ? $" #{number}" : "";
        _title = $"Steam版RF4多开{label} · PID {Environment.ProcessId}";
        _log.Info($"{_title} loaded");
        _scenes = context.Events.Subscribe<SceneChangedEvent>(change =>
        {
            _log.Info($"{_title} scene={change.Scene.Name}");
            UpdateTitle();
        });
    }

    public override void OnGameReady()
    {
        UpdateTitle();
        // Unity properties must be accessed on the game's main thread.
        try
        {
            var app = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(a => a.GetName().Name == "UnityEngine.CoreModule")
                ?.GetType("UnityEngine.Application");
            var property = app?.GetProperty("runInBackground", BindingFlags.Public | BindingFlags.Static);
            if (property?.CanWrite == true && property.GetValue(null) is false)
            {
                property.SetValue(null, true);
                _background = property;
            }
        }
        catch (Exception ex) { _log?.Warn($"Cannot enable background updates: {ex.Message}"); }
    }

    private void UpdateTitle()
    {
        if (!OperatingSystem.IsWindows()) return;
        EnumWindows((handle, _) =>
        {
            GetWindowThreadProcessId(handle, out var owner);
            if (owner != Environment.ProcessId) return true;
            var text = new StringBuilder(256);
            GetClassName(handle, text, text.Capacity);
            if (text.ToString() != "UnityWndClass") return true;
            if (_window != handle)
            {
                _window = handle;
                GetWindowText(handle, text, text.Capacity);
                _originalTitle = text.ToString();
            }
            SetWindowText(handle, _title);
            return false;
        }, IntPtr.Zero);
    }

    public override void OnShutdown()
    {
        _scenes?.Dispose();
        if (_window != IntPtr.Zero)
        {
            GetWindowThreadProcessId(_window, out var owner);
            var text = new StringBuilder(256);
            GetWindowText(_window, text, text.Capacity);
            if (owner == Environment.ProcessId && text.ToString() == _title)
                SetWindowText(_window, _originalTitle);
        }
        _background?.SetValue(null, false);
    }

    private delegate bool WindowVisitor(IntPtr window, IntPtr data);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowVisitor visit, IntPtr data);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder text, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, StringBuilder text, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool SetWindowText(IntPtr window, string text);
}
