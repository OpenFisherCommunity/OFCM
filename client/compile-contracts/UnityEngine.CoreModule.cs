using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace UnityEngine
{
    public class Object : Il2CppSystem.Object
    {
        public string name => throw null;
        public static Object FindObjectOfType(Il2CppSystem.Type type, bool includeInactive) => throw null;
        public static Il2CppReferenceArray<Object> FindObjectsOfType(Il2CppSystem.Type type, bool includeInactive) => throw null;
        public static void Destroy(Object obj) => throw null;
        public static void DontDestroyOnLoad(Object obj) => throw null;
    }

    public class Component : Object { }
    public class Behaviour : Component { }
    public class MonoBehaviour : Behaviour { }
    public class GameObject : Object
    {
        public GameObject(string name) { }
        public Transform transform => throw null;
        public T AddComponent<T>() where T : Component => throw null;
        public void SetActive(bool active) => throw null;
    }

    public class Transform : Component
    {
        public void SetParent(Transform parent, bool worldPositionStays) => throw null;
    }

    public class RectTransform : Transform
    {
        public Vector2 anchorMin { get; set; }
        public Vector2 anchorMax { get; set; }
        public Vector2 anchoredPosition { get; set; }
        public Vector2 offsetMin { get; set; }
        public Vector2 offsetMax { get; set; }
        public Vector2 pivot { get; set; }
        public Vector2 sizeDelta { get; set; }
    }

    public struct Color
    {
        public Color(float r, float g, float b, float a) { }
        public static Color white => throw null;
    }

    public struct Vector2
    {
        public Vector2(float x, float y) { }
        public static Vector2 one => throw null;
        public static Vector2 zero => throw null;
    }

    public static class Resources
    {
        public static T GetBuiltinResource<T>(string name) where T : Object => throw null;
        public static Il2CppArrayBase<T> FindObjectsOfTypeAll<T>() where T : Object => throw null;
    }

    public static class Debug
    {
        public static void Log(Il2CppSystem.Object message) => throw null;
        public static void LogWarning(Il2CppSystem.Object message) => throw null;
    }

    public static class Mathf { public static float Max(float a, float b) => throw null; }
    public static class Time { public static float realtimeSinceStartup => throw null; }
    public enum CursorLockMode { None = 0 }
    public static class Cursor
    {
        public static CursorLockMode lockState { get; set; }
        public static bool visible { get; set; }
    }
}

namespace UnityEngine.Events
{
    public class UnityAction : Il2CppSystem.Object { }
    public class UnityEvent : Il2CppSystem.Object
    {
        public void AddListener(UnityAction action) => throw null;
    }
}
