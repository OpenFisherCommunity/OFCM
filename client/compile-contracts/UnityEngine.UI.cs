namespace UnityEngine.EventSystems
{
    public class EventSystem : MonoBehaviour
    {
        public static EventSystem current => throw null;
    }
    public class StandaloneInputModule : MonoBehaviour { }
}

namespace UnityEngine.UI
{
    public class CanvasScaler : MonoBehaviour
    {
        public enum ScaleMode { ScaleWithScreenSize = 1 }
        public ScaleMode uiScaleMode { get; set; }
        public Vector2 referenceResolution { get; set; }
    }

    public class GraphicRaycaster : MonoBehaviour { }
    public class Graphic : MonoBehaviour
    {
        public RectTransform rectTransform => throw null;
        public Color color { get; set; }
        public bool raycastTarget { get; set; }
    }
    public class Image : Graphic
    {
        public Sprite sprite { get; set; }
        public bool preserveAspect { get; set; }
    }
    public class RawImage : Graphic { public Texture texture { get; set; } }
    public class Text : Graphic
    {
        public TextAnchor alignment { get; set; }
        public Font font { get; set; }
        public int fontSize { get; set; }
        public bool supportRichText { get; set; }
        public string text { get; set; }
        public HorizontalWrapMode horizontalOverflow { get; set; }
        public VerticalWrapMode verticalOverflow { get; set; }
    }

    public class Selectable : MonoBehaviour { public Graphic targetGraphic { get; set; } }
    public class Button : Selectable
    {
        public class ButtonClickedEvent : Events.UnityEvent { }
        public ButtonClickedEvent onClick => throw null;
    }
}
