using Il2CppInterop.Runtime;
using RF4.Client.FishingScene;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Object = UnityEngine.Object;
using EventListener = Il2CppSystem.Action<UnityEngine.InputSystem.LowLevel.InputEventPtr, UnityEngine.InputSystem.InputDevice>;

[assembly: System.Reflection.AssemblyMetadata("OFCM.WaterFeature", "waterStopMarkers")]

namespace Rf4.Ofcm.BepInEx;

public sealed partial class OfcmOverlayUi
{
    // The stop list uses uGUI. The scene, first-person look and the underlying
    // NGUI layer must not consume the same click/cancel as the list.
    private readonly List<Behaviour> _stopSuspended = new();
    private readonly List<(global::UICamera Hud, bool Mouse, bool Keys, bool Pad)> _stopHud = new();
    private EventListener? _stopListener;
    private bool _stopCancel, _stopReleasing, _stopEventFailed;
    internal bool StopCancelled => _stopCancel;
    private bool _stopResuming;
    internal bool StopInputReady => Application.isFocused && !_stopResuming;

    // Unity can suspend Update entirely while the player switches windows.
    // Preserve the live list and input capture, even when no background frame runs.
    private void OnApplicationFocus(bool focused)
    {
        if (_stopOwner == null) return;
        _stopCancel = false;
        _stopResuming = true;
        if (focused) KeepStopCursor();
    }

    private void CaptureStopInput(Fisher walker)
    {
        RestoreStopInput();
        try
        {
            var camera=walker.m_cameraController;
            if (!camera) camera=Object.FindObjectOfType<FisherCameraController>();
            if (!camera) throw new InvalidOperationException("第一人称视角未就绪");
            SuspendForStop(camera);
            foreach (var input in Object.FindObjectsOfType<FishingSceneInputController>(false))
                SuspendForStop(input);
            foreach (var hud in Object.FindObjectsOfType<global::UICamera>(false))
            {
                // Keep NGUI cameras registered for HUD rendering and lookups.
                if (!hud || !hud.isActiveAndEnabled) continue;
                _stopHud.Add((hud,hud.useMouse,hud.useKeyboard,hud.useController));
                hud.useMouse=hud.useKeyboard=hud.useController=false;
            }
            // Intercept the Escape press before InputActions/Update. Mouse
            // positions and buttons still flow to the overlay's EventSystem.
            try
            {
                var handler = DelegateSupport.ConvertDelegate<EventListener>(
                    new Action<InputEventPtr, InputDevice>(FilterStopCancel));
                InputSystem.onEvent += handler;
                _stopListener = handler;
            }
            catch (Exception ex)
            {
                // The native dispatchers are already suspended. TickStops
                // can still handle Escape on players without an event bridge.
                Debug.LogWarning("OFCM stop key fallback: "+ex.GetBaseException().Message);
            }
            Debug.Log($"OFCM stop input: suspended={_stopSuspended.Count}, cancelBridge={_stopListener!=null}");
        }
        catch { RestoreStopInput(); throw; }
    }

    private void SuspendForStop(Behaviour input)
    {
        if (!input || !input.isActiveAndEnabled) return;
        _stopSuspended.Add(input);
        input.enabled = false;
    }

    private void FilterStopCancel(InputEventPtr evt, InputDevice device)
    {
        if (_stopOwner == null || _stopEventFailed || !Application.isFocused) return;
        try
        {
            if (evt.handled || Keyboard.current is not { } keys || device.deviceId != keys.deviceId) return;
            if ((int)evt.type != StateEvent.Type && (int)evt.type != DeltaStateEvent.Type) return;
            if (keys.escapeKey.isPressed || !InputControlExtensions.HasValueChangeInEvent(keys.escapeKey,evt)) return;
            evt.handled = true;
            if (!_stopResuming) _stopCancel = true;
        }
        catch (Exception ex)
        {
            _stopEventFailed = true;
            Debug.LogWarning("OFCM stop cancel fallback: "+ex.GetBaseException().Message);
        }
    }

    private void ReleaseStopInput() => _stopReleasing = true;

    private void LateUpdate()
    {
        if (_stopOwner != null)
        {
            if (!Application.isFocused)
            {
                _stopResuming = true;
                _stopCancel = false;
            }
            else if (_stopResuming)
            {
                KeepStopCursor();
                // uGUI sends onClick on release. Re-arm after that Update,
                // including when the window was activated by a held click.
                var keys = Keyboard.current;
                if (Mouse.current?.leftButton.isPressed != true &&
                    keys?.escapeKey.isPressed != true && keys?.fKey.isPressed != true)
                    _stopResuming = false;
            }
            else if (_stopCancel) ClosePanel();
            else KeepStopCursor();
        }
        // Even if the overlay updates first, the scene stays suspended until
        // its whole Update pass has finished. Do not eat a later Escape.
        if (_stopReleasing) RestoreStopInput();
    }

    private void OnDisable()
    {
        if (_stopOwner != null) ClosePanel();
        RestoreStopInput();
    }

    private void RestoreStopInput()
    {
        _stopReleasing = _stopCancel = _stopEventFailed = _stopResuming = false;
        if (_stopListener != null)
        {
            try { InputSystem.onEvent -= _stopListener; }
            catch (Exception ex) { Debug.LogWarning("OFCM stop input cleanup: "+ex.Message); }
            _stopListener = null;
        }
        foreach (var entry in _stopHud)
        {
            if (!entry.Hud) continue;
            try
            {
                entry.Hud.useMouse=entry.Mouse;
                entry.Hud.useKeyboard=entry.Keys;
                entry.Hud.useController=entry.Pad;
            }
            catch(Exception ex) { Debug.LogWarning("OFCM stop HUD resume: "+ex.Message); }
        }
        _stopHud.Clear();
        for (int i=_stopSuspended.Count-1; i>=0; i--)
        {
            var input=_stopSuspended[i];
            try { if (input) input.enabled=true; }
            catch(Exception ex) { Debug.LogWarning("OFCM stop resume: "+ex.Message); }
        }
        _stopSuspended.Clear();
    }
}