// Compile-time signatures only. Never included in OFCM packages.

namespace UnityEngine.InputSystem
{
    public class InputControl : Il2CppSystem.Object { }
    public class InputControl<TValue> : UnityEngine.InputSystem.InputControl where TValue : new() { }
    public class InputDevice : UnityEngine.InputSystem.InputControl
    {
        public int deviceId { get => throw null; }
    }
    public static class InputSystem
    {
        public static LowLevel.InputEventListener onEvent { get => throw null; set => throw null; }
    }
    public static class InputControlExtensions
    {
        public static bool HasValueChangeInEvent(InputControl control, LowLevel.InputEventPtr evt) => throw null;
    }
    public class Mouse : UnityEngine.InputSystem.InputDevice
    {
        public static Mouse current { get => throw null; }
        public UnityEngine.InputSystem.Controls.ButtonControl leftButton { get => throw null; }
    }
    public class Keyboard : UnityEngine.InputSystem.InputDevice
    {
        public UnityEngine.InputSystem.Controls.KeyControl digit0Key { get => throw null; }
        public UnityEngine.InputSystem.Controls.KeyControl numpad0Key { get => throw null; }
        public UnityEngine.InputSystem.Controls.KeyControl jKey { get => throw null; }
        public UnityEngine.InputSystem.Controls.KeyControl aKey { get => throw null; }
        public static UnityEngine.InputSystem.Keyboard current { get => throw null; set => throw null; }
        public UnityEngine.InputSystem.Controls.KeyControl dKey { get => throw null; }
        public UnityEngine.InputSystem.Controls.KeyControl eKey { get => throw null; }
        public UnityEngine.InputSystem.Controls.KeyControl fKey { get => throw null; }
        public UnityEngine.InputSystem.Controls.KeyControl escapeKey { get => throw null; }
        public UnityEngine.InputSystem.Controls.KeyControl rKey { get => throw null; }
        public UnityEngine.InputSystem.Controls.KeyControl sKey { get => throw null; }
        public UnityEngine.InputSystem.Controls.KeyControl spaceKey { get => throw null; }
        public UnityEngine.InputSystem.Controls.KeyControl wKey { get => throw null; }
    }
}

namespace UnityEngine.InputSystem.Controls
{
    public class AxisControl : UnityEngine.InputSystem.InputControl<float> { }
    public class ButtonControl : UnityEngine.InputSystem.Controls.AxisControl
    {
        public bool isPressed { get => throw null; }
        public bool wasPressedThisFrame { get => throw null; }
    }
    public class KeyControl : UnityEngine.InputSystem.Controls.ButtonControl { }
}

namespace UnityEngine.InputSystem.Utilities
{
    public struct FourCC
    {
        public static implicit operator int(FourCC value) => throw null;
    }
}
namespace UnityEngine.InputSystem.LowLevel
{
    public struct StateEvent { public static int Type { get => throw null; } }
    public struct DeltaStateEvent { public static int Type { get => throw null; } }
    public struct InputEventPtr
    {
        public bool handled { get => throw null; set => throw null; }
        public UnityEngine.InputSystem.Utilities.FourCC type { get => throw null; }
    }
    public struct InputEventListener
    {
        public static InputEventListener operator +(InputEventListener source, Il2CppSystem.Action<InputEventPtr,InputDevice> handler) => throw null;
        public static InputEventListener operator -(InputEventListener source, Il2CppSystem.Action<InputEventPtr,InputDevice> handler) => throw null;
    }
}
