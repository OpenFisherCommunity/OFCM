// Compile-time signatures only. Never included in OFCM packages.

namespace UnityEngine.InputSystem
{
    public class InputControl : Il2CppSystem.Object { }
    public class InputControl<TValue> : UnityEngine.InputSystem.InputControl where TValue : new() { }
    public class InputDevice : UnityEngine.InputSystem.InputControl { }
    public class Keyboard : UnityEngine.InputSystem.InputDevice
    {
        public UnityEngine.InputSystem.Controls.KeyControl digit0Key { get => throw null; }
        public UnityEngine.InputSystem.Controls.KeyControl numpad0Key { get => throw null; }
        public UnityEngine.InputSystem.Controls.KeyControl jKey { get => throw null; }
        public UnityEngine.InputSystem.Controls.KeyControl aKey { get => throw null; }
        public static UnityEngine.InputSystem.Keyboard current { get => throw null; set => throw null; }
        public UnityEngine.InputSystem.Controls.KeyControl dKey { get => throw null; }
        public UnityEngine.InputSystem.Controls.KeyControl eKey { get => throw null; }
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
