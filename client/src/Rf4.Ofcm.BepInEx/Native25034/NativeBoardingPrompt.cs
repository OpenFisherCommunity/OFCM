using RF4.Client.UI.HUD;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Rf4.Ofcm.BepInEx;

// 25034 hides the interaction widget (including its parent UIWidget) when
// no InteractiveObject owns it. A fleet station isn't a shop or a rental.
// Mount the stock presentation children beside the native controllers;
// they keep the HUD's panel, font, scaling and day/night colours.
internal sealed class NativeBoardingPrompt : IDisposable
{
    private readonly Action<string> _log;
    private RHUDInteractionWidget? _hud;
    private Transform? _panel;
    private GameObject? _prompt, _dash;
    private UISprite? _icon;
    private UILabel? _name, _legend, _speed, _gear, _action;
    private const string Segments = "_ProgressValueMask";
    private Material? _gauge;
    private UITexture? _face;
    private UIRoot? _ui;
    private long _nextLookup;
    private bool _reported;

    internal NativeBoardingPrompt(Action<string> log) => _log = log;

    private bool Bind()
    {
        if (_hud && _panel && _panel!.gameObject.activeInHierarchy) return true;
        if (_panel) Release();
        var now = Environment.TickCount64;
        if (now < _nextLookup) return false;
        _nextLookup = now + 500;
        // FindObjectOfType() skips an inactive widget. Ignore resource
        // templates and hidden HUDs belonging to unloaded scenes.
        var hud = Object.FindObjectsOfType<RHUDInteractionWidget>(true).FirstOrDefault(h =>
            h && h.transform.parent && h.transform.parent.gameObject.activeInHierarchy &&
            h._icon && h._description && h._legend);
        if (!hud) return false;
        _hud = hud;
        _panel = hud!.transform.parent;
        _ui = _panel.GetComponentInParent<UIRoot>();
        return true;
    }

    private GameObject Container(string name)
    {
        var go = new GameObject(name) { layer = _panel!.gameObject.layer };
        go.SetActive(false);
        go.transform.SetParent(_panel, false);
        return go;
    }

    private static T Slot<T>(T source, GameObject host) where T : Component
    {
        var node = Object.Instantiate(source.gameObject, host.transform, false);
        node.name = source.gameObject.name;
        node.SetActive(true);
        var slot = node.GetComponent<T>();
        var widget = node.GetComponent<UIWidget>();
        // A copied NGUI anchor still targets the hidden boat panel,
        // which the stock controller moves far outside the viewport.
        widget.leftAnchor.target = widget.rightAnchor.target = null;
        widget.topAnchor.target = widget.bottomAnchor.target = null;
        widget.ResetAnchors();
        node.transform.localPosition = source.transform.localPosition;
        widget.enabled = true;
        widget.alpha = 1;
        // The inactive template may have inherited an uninitialized
        // night colour. Let subsequent day/night updates run normally.
        var receiver = node.GetComponent<RHUDDayNightColorReceiver>();
        if (receiver && !Object.FindObjectOfType<RHUDDayNightColors>()) receiver.enabled = false;
        widget.color = Color.white;
        return slot;
    }

    internal bool Show(string name, bool boat, string? action = null, string? iconOverride = null)
    {
        try
        {
            if (!Bind()) return true;
            var hud = _hud!;
            if (hud.nnghlepcnlf && hud.nnghlepcnlf.gameObject.activeInHierarchy && hud.gameObject.activeInHierarchy)
            {
                Hide();
                return false;
            }
            if (!_prompt)
            {
                _prompt = Container("OFCM boarding");
                _icon = Slot(hud._icon, _prompt);
                _name = Slot(hud._description, _prompt);
                _legend = Slot(hud._legend, _prompt);
            }
            var text = action ?? (boat ? "E - 上船" : "E - 上车");
            if (_prompt!.activeSelf && _legend!.text == text && _name!.text == name) return true;
            var sprite = iconOverride ?? (boat ? "icon_boat" : "icon_car");
            _icon!.spriteName = _icon.GetSprite(sprite) != null
                ? sprite
                : (_icon.GetSprite("icon_door") != null ? "icon_door" : "icon_car");
            _name!.text = name;
            _legend!.text = text;
            _prompt.SetActive(true);
            _log($"Water boarding: {text}, {_icon.spriteName}, active={_legend.gameObject.activeInHierarchy}.");
        }
        catch (Exception ex) { Report(ex); }
        return true;
    }

    internal void Hide()
    {
        if (_prompt && _prompt!.activeSelf) _prompt.SetActive(false);
        if (_dash && _dash!.activeSelf) _dash.SetActive(false);
    }

    private void CreateDash()
    {
        var source = _panel!.GetComponentInChildren<RHUDBoatWidget>(true);
        if (!source || !source.m_gearText || !source.m_speedValue || !source.m_RPM)
            throw new InvalidDataException("无法取得驾驶仪表");
        _dash = Container("OFCM driving");
        // Fuel and rental remaining are not defined by free water vehicles.
        // Only display the instruments for which the simulation has data.
        var face = Slot(source.m_RPM, _dash);
        _face = face;
        _gauge = new Material(face.material) { name = "OFCM water dial" };
        face.material = _gauge;
        face.depth = 26;
        _speed = Slot(source.m_speedValue, _dash);
        _gear = Slot(source.m_gearText, _dash);
        _speed.depth = _gear.depth = 28;
        _speed.transform.localPosition = new Vector3(-115, -41, 0);
        _gear.transform.localPosition = new Vector3(-154, -36, 0);
        var unitSource = source.m_panel.transform.Find("labelIzm");
        if (unitSource)
        {
            var unit = Slot(unitSource.GetComponent<UILabel>(), _dash);
            unit.depth = 28;
            unit.transform.localPosition = new Vector3(-10, 14, 0);
        }
        _action = Slot(_hud!._legend, _dash);
        _action.transform.localPosition = new Vector3(-105, -63, 0);
        var controls = Slot(_hud._legend, _dash);
        controls.transform.localPosition = new Vector3(-105, -41, 0);
        controls.text = "W/S 进退   A/D 转向";
        _log("Water driving: bound stock speed, direction and controls.");
    }

    internal void Drive(WaterRig rig, float throttle)
    {
        try
        {
            if (!Bind()) return;
            if (!_dash) CreateDash();
            var height = _ui ? _ui!.activeHeight : Screen.height;
            // Right edge, above the minimap, in logical NGUI coordinates.
            _dash!.transform.localPosition = new Vector3(
                Mathf.Round(height * .5f * Screen.width / Math.Max(1, Screen.height)) - 20,
                Mathf.Min(0, 395 - height / 2), 0);
            var v = rig.Body.velocity;
            var kmh = Mathf.Sqrt(v.x*v.x + v.z*v.z) * 3.6f;
            var along = Vector3.Dot(v, rig.Pose.forward);
            var gear = Mathf.Abs(along) > .28f ? along : throttle;
            var reading = Mathf.RoundToInt(kmh).ToString();
            if (_speed!.text != reading) _speed.text = reading;
            _gear!.text = gear < -.1f ? "R" : gear > .1f ? "D" : "N";
            var stop=rig.Speed>WaterFleet.ExitSpeed;
            _action!.text=rig.Spec.IsBoat
                ? (rig.Trolling ? "J 结束拖钓" : "J 慢速拖钓")+(stop ? "   空格 减速" : "   E 起身")
                : stop ? "空格 - 减速" : "E - 下车";
            // NGUI copies the material when building a draw call. Keep the
            // source current for rebuilds and update only our own live copy.
            var amount = 42f * Mathf.Clamp01(kmh / 60f);
            _gauge!.SetFloat(Segments, amount);
            var draw = _face!.drawCall;
            if (draw && draw.baseMaterial == _gauge && draw.dynamicMaterial is { } live && live)
                live.SetFloat(Segments, amount);
            if (!_dash.activeSelf) _dash.SetActive(true);
        }
        catch (Exception ex) { Report(ex); }
    }

    private void Release()
    {
        if (_prompt) Object.Destroy(_prompt);
        if (_dash) Object.Destroy(_dash);
        if (_gauge) Object.Destroy(_gauge);
        _prompt = _dash = null;
        _panel = null;
        _face = null;
        _gauge = null;
        _hud = null;
        _ui = null;
    }

    public void Dispose() { Hide(); Release(); }

    private void Report(Exception ex)
    {
        Release();
        _nextLookup = Environment.TickCount64 + 2000;
        if (!_reported) _log("Water HUD: " + ex.GetBaseException().Message);
        _reported = true;
    }
}
