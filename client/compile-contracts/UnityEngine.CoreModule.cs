using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace UnityEngine
{
    public class Object : Il2CppSystem.Object
    {
        public string name { get; set; }
        public static implicit operator bool(Object value) => throw null;
        public static bool operator ==(Object left, Object right) => throw null;
        public static bool operator !=(Object left, Object right) => throw null;
        public override bool Equals(object value) => throw null;
        public override int GetHashCode() => throw null;
        public static T Instantiate<T>(T original, Transform parent, bool worldPositionStays) where T : Object => throw null;
        public static Object FindObjectOfType(Il2CppSystem.Type type, bool includeInactive) => throw null;
        public static Il2CppReferenceArray<Object> FindObjectsOfType(Il2CppSystem.Type type, bool includeInactive) => throw null;
        public static void Destroy(Object obj) => throw null;
        public static void DontDestroyOnLoad(Object obj) => throw null;
    }

    public class Component : Object
    {
        public T GetComponent<T>() => throw null;
        public Il2CppArrayBase<T> GetComponents<T>() => throw null;
    }
    public class Texture : Object { public int width => throw null; public int height => throw null; }
    public class Texture2D : Texture { }
    public class Sprite : Object { public Texture2D texture => throw null; }
    public class Material : Object
    {
        public Material(Material source) { }
        public bool HasProperty(string name) => throw null;
        public void SetTexture(string name, Texture value) { }
    }
    public class Renderer : Component
    {
        public Il2CppReferenceArray<Material> sharedMaterials { get; set; }
    }
    public class Behaviour : Component { public bool isActiveAndEnabled => throw null; }
    public class MonoBehaviour : Behaviour { }
    public class GameObject : Object
    {
        public GameObject(string name) { }
        public SceneManagement.Scene scene => throw null;
        public Transform transform => throw null;
        public T AddComponent<T>() where T : Component => throw null;
        public void SetActive(bool active) => throw null;
    }

    public class Transform : Component
    {
        public Transform Find(string path) => throw null;
        public int childCount => throw null;
        public Transform GetChild(int index) => throw null;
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

    public class AsyncOperation : Il2CppSystem.Object { }
    public struct Vector3 { public Vector3(float x, float y, float z) { } }

    public struct Vector2
    {
        public Vector2(float x, float y) { }
        public static Vector2 one => throw null;
        public static Vector2 zero => throw null;
    }

    public static class RenderSettings
    {
        public static bool fog { get; set; }
        public static float fogDensity { get; set; }
        public static float ambientIntensity { get; set; }
        public static float reflectionIntensity { get; set; }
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

namespace UnityEngine.SceneManagement
{
    public enum LoadSceneMode { Single = 0 }
    public struct Scene
    {
        public int handle => throw null;
        public string name => throw null;
        public bool isLoaded => throw null;
        public int buildIndex => throw null;
        public bool IsValid() => throw null;
        public Il2CppReferenceArray<GameObject> GetRootGameObjects() => throw null;
    }
    public static class SceneManager
    {
        public static Scene GetActiveScene() => throw null;
        public static Scene GetSceneByName(string name) => throw null;
        public static AsyncOperation LoadSceneAsync(string sceneName, LoadSceneMode mode) => throw null;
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
