namespace UnityEngine;

public enum RenderMode { ScreenSpaceOverlay = 0 }
public class CanvasRenderer : Component { }
public class Canvas : Behaviour
{
    public RenderMode renderMode { get; set; }
    public int sortingOrder { get; set; }
}
