// Compile-time signatures only. Never included in OFCM packages.

namespace UnityEngine.EventSystems
{
    public class BaseInputModule : UnityEngine.EventSystems.UIBehaviour { }
    public class BaseRaycaster : UnityEngine.EventSystems.UIBehaviour { }
    public class EventSystem : UnityEngine.EventSystems.UIBehaviour
    {
        public static UnityEngine.EventSystems.EventSystem current { get => throw null; set => throw null; }
    }
    public class PointerInputModule : UnityEngine.EventSystems.BaseInputModule { }
    public class StandaloneInputModule : UnityEngine.EventSystems.PointerInputModule { }
    public class UIBehaviour : UnityEngine.MonoBehaviour { }
}

namespace UnityEngine.UI
{
    public class Button : UnityEngine.UI.Selectable
    {
        public UnityEngine.UI.Button.ButtonClickedEvent onClick { get => throw null; set => throw null; }
        public class ButtonClickedEvent : UnityEngine.Events.UnityEvent { }
    }
    public class CanvasScaler : UnityEngine.EventSystems.UIBehaviour
    {
        public UnityEngine.Vector2 referenceResolution { get => throw null; set => throw null; }
        public UnityEngine.UI.CanvasScaler.ScaleMode uiScaleMode { get => throw null; set => throw null; }
        public enum ScaleMode { }
    }
    public class Graphic : UnityEngine.EventSystems.UIBehaviour
    {
        public UnityEngine.Color color { get => throw null; set => throw null; }
        public bool raycastTarget { get => throw null; set => throw null; }
        public UnityEngine.RectTransform rectTransform { get => throw null; }
    }
    public class GraphicRaycaster : UnityEngine.EventSystems.BaseRaycaster { }
    public class Image : UnityEngine.UI.MaskableGraphic
    {
        public bool preserveAspect { get => throw null; set => throw null; }
        public UnityEngine.Sprite sprite { get => throw null; set => throw null; }
    }
    public class MaskableGraphic : UnityEngine.UI.Graphic { }
    public class RawImage : UnityEngine.UI.MaskableGraphic
    {
        public UnityEngine.Texture texture { get => throw null; set => throw null; }
    }
    public class Selectable : UnityEngine.EventSystems.UIBehaviour
    {
        public UnityEngine.UI.Graphic targetGraphic { get => throw null; set => throw null; }
    }
    public class Text : UnityEngine.UI.MaskableGraphic
    {
        public UnityEngine.TextAnchor alignment { get => throw null; set => throw null; }
        public UnityEngine.Font font { get => throw null; set => throw null; }
        public int fontSize { get => throw null; set => throw null; }
        public UnityEngine.HorizontalWrapMode horizontalOverflow { get => throw null; set => throw null; }
        public bool supportRichText { get => throw null; set => throw null; }
        public string text { get => throw null; set => throw null; }
        public UnityEngine.VerticalWrapMode verticalOverflow { get => throw null; set => throw null; }
    }
}
