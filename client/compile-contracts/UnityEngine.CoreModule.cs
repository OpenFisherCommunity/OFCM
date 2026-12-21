// Compile-time signatures only. Never included in OFCM packages.

namespace UnityEngine
{
    public class AnimationCurve : Il2CppSystem.Object
    {
        public float Evaluate(float time) => throw null;
        public Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<UnityEngine.Keyframe> keys { get => throw null; set => throw null; }
        public int length { get => throw null; }
    }
    public class Application : Il2CppSystem.Object
    {
        public static bool CanStreamedLevelBeLoaded(string levelName) => throw null;
        public static string dataPath { get => throw null; }
        public static bool isFocused { get => throw null; }
        public static string unityVersion { get => throw null; }
    }
    public class AsyncOperation : UnityEngine.YieldInstruction
    {
        public bool isDone { get => throw null; }
        public float progress { get => throw null; }
    }
    public class Behaviour : UnityEngine.Component
    {
        public bool enabled { get => throw null; set => throw null; }
        public bool isActiveAndEnabled { get => throw null; }
    }
    public struct Bounds
    {
        public UnityEngine.Vector3 size { get => throw null; set => throw null; }
    }
    public class Camera : UnityEngine.Behaviour
    {
        public float farClipPlane { get => throw null; set => throw null; }
        public static UnityEngine.Camera main { get => throw null; }
        public bool useOcclusionCulling { get => throw null; set => throw null; }
    }
    public struct Color
    {
        public Color(float r, float g, float b, float a) => throw null;
        public static implicit operator UnityEngine.Vector4(UnityEngine.Color c) => throw null;
        public static UnityEngine.Color white { get => throw null; }
    }
    public struct Color32
    {
        public Color32(byte r, byte g, byte b, byte a) => throw null;
        public static implicit operator UnityEngine.Color(UnityEngine.Color32 c) => throw null;
    }
    public class Component : UnityEngine.Object
    {
        public T GetComponent<T>() => throw null;
        public T GetComponentInChildren<T>(bool includeInactive) => throw null;
        public T GetComponentInParent<T>() => throw null;
        public T GetComponentInParent<T>(bool includeInactive) => throw null;
        public Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppArrayBase<T> GetComponents<T>() => throw null;
        public Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppArrayBase<T> GetComponentsInChildren<T>(bool includeInactive) => throw null;
        public UnityEngine.GameObject gameObject { get => throw null; }
        public UnityEngine.Transform transform { get => throw null; }
    }
    public class Cursor : Il2CppSystem.Object
    {
        public static UnityEngine.CursorLockMode lockState { get => throw null; set => throw null; }
        public static bool visible { get => throw null; set => throw null; }
    }
    public enum CursorLockMode
    {
    }
    public class Debug : Il2CppSystem.Object
    {
        public static void Log(Il2CppSystem.Object message) => throw null;
        public static void LogWarning(Il2CppSystem.Object message) => throw null;
    }
    public enum FogMode { }
    public class GameObject : UnityEngine.Object
    {
        protected GameObject() { }
        public GameObject(string name) => throw null;
        public T AddComponent<T>() where T : UnityEngine.Component => throw null;
        public T GetComponent<T>() => throw null;
        public T GetComponentInChildren<T>(bool includeInactive) => throw null;
        public Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppArrayBase<T> GetComponentsInChildren<T>(bool includeInactive) => throw null;
        public void SetActive(bool value) => throw null;
        public bool activeInHierarchy { get => throw null; }
        public bool activeSelf { get => throw null; }
        public int layer { get => throw null; set => throw null; }
        public UnityEngine.SceneManagement.Scene scene { get => throw null; }
        public UnityEngine.Transform transform { get => throw null; }
    }
    public class Graphics : Il2CppSystem.Object
    {
        public static void Blit(UnityEngine.Texture source, UnityEngine.RenderTexture dest) => throw null;
    }
    public enum HideFlags
    {
    }
    public struct Keyframe
    {
        public float time { get => throw null; set => throw null; }
    }
    public class Light : UnityEngine.Behaviour
    {
        public UnityEngine.Color color { get => throw null; set => throw null; }
        public UnityEngine.Texture cookie { get => throw null; set => throw null; }
        public float intensity { get => throw null; set => throw null; }
        public float range { get => throw null; set => throw null; }
        public UnityEngine.LightShadows shadows { get => throw null; set => throw null; }
        public float spotAngle { get => throw null; set => throw null; }
        public UnityEngine.LightType type { get => throw null; set => throw null; }
    }
    public enum LightShadows { }
    public enum LightType { }
    public class Material : UnityEngine.Object
    {
        public Material(UnityEngine.Shader shader) => throw null;
        protected Material() { }
        public Material(UnityEngine.Material source) => throw null;
        public UnityEngine.Color GetColor(string name) => throw null;
        public float GetFloat(string name) => throw null;
        public UnityEngine.Vector4 GetVector(string name) => throw null;
        public bool HasProperty(int nameID) => throw null;
        public bool HasProperty(string name) => throw null;
        public void SetColor(string name, UnityEngine.Color value) => throw null;
        public void SetFloat(string name, float value) => throw null;
        public void SetTexture(string name, UnityEngine.Texture value) => throw null;
        public void SetVector(string name, UnityEngine.Vector4 value) => throw null;
        public UnityEngine.Texture mainTexture { get => throw null; set => throw null; }
        public UnityEngine.Shader shader { get => throw null; set => throw null; }
    }
    public class MaterialPropertyBlock : Il2CppSystem.Object
    {
        public MaterialPropertyBlock() => throw null;
        public void SetColor(int nameID, UnityEngine.Color value) => throw null;
        public void SetColor(string name, UnityEngine.Color value) => throw null;
        public bool isEmpty { get => throw null; }
    }
    public struct Mathf
    {
        public static float Abs(float f) => throw null;
        public static int Abs(int value) => throw null;
        public static float Atan2(float y, float x) => throw null;
        public static float Clamp(float value, float min, float max) => throw null;
        public static int Clamp(int value, int min, int max) => throw null;
        public static float Clamp01(float value) => throw null;
        public static float Cos(float f) => throw null;
        public const float Deg2Rad = 0.017453292f;
        public static float DeltaAngle(float current, float target) => throw null;
        public static float Max(float a, float b) => throw null;
        public static float Min(float a, float b) => throw null;
        public static int Min(int a, int b) => throw null;
        public const float PI = 3.1415927f;
        public static float Round(float f) => throw null;
        public static int RoundToInt(float f) => throw null;
        public static float Sign(float f) => throw null;
        public static float Sin(float f) => throw null;
        public static float Sqrt(float f) => throw null;
    }
    public class Mesh : UnityEngine.Object
    {
        public Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<UnityEngine.Vector3> normals { get => throw null; set => throw null; }
        public Mesh() => throw null;
        public void RecalculateBounds() => throw null;
        public void RecalculateNormals() => throw null;
        public void RecalculateTangents() => throw null;
        public UnityEngine.Bounds bounds { get => throw null; set => throw null; }
        public Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<int> triangles { get => throw null; set => throw null; }
        public Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<UnityEngine.Vector2> uv { get => throw null; set => throw null; }
        public int vertexCount { get => throw null; }
        public Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<UnityEngine.Vector3> vertices { get => throw null; set => throw null; }
    }
    public class MeshFilter : UnityEngine.Component
    {
        public UnityEngine.Mesh sharedMesh { get => throw null; set => throw null; }
    }
    public class MeshRenderer : UnityEngine.Renderer { }
    public class LineRenderer : UnityEngine.Renderer
    {
        public bool useWorldSpace { get => throw null; }
        public int positionCount { get => throw null; }
        public UnityEngine.Vector3 GetPosition(int index) => throw null;
        public void SetPosition(int index, UnityEngine.Vector3 position) => throw null;
    }
    public class MonoBehaviour : UnityEngine.Behaviour { }
    public class Object : Il2CppSystem.Object
    {
        public static void Destroy(UnityEngine.Object obj) => throw null;
        public static void DontDestroyOnLoad(UnityEngine.Object target) => throw null;
        public static UnityEngine.Object FindObjectOfType(Il2CppSystem.Type type, bool includeInactive) => throw null;
        public static T FindObjectOfType<T>() where T : UnityEngine.Object => throw null;
        public static Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<UnityEngine.Object> FindObjectsOfType(Il2CppSystem.Type type, bool includeInactive) => throw null;
        public static Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppArrayBase<T> FindObjectsOfType<T>(bool includeInactive) where T : UnityEngine.Object => throw null;
        public int GetInstanceID() => throw null;
        public static T Instantiate<T>(T original) where T : UnityEngine.Object => throw null;
        public static T Instantiate<T>(T original, UnityEngine.Transform parent, bool worldPositionStays) where T : UnityEngine.Object => throw null;
        public UnityEngine.HideFlags hideFlags { get => throw null; set => throw null; }
        public string name { get => throw null; set => throw null; }
        public static bool operator ==(UnityEngine.Object x, UnityEngine.Object y) => throw null;
        public static implicit operator bool(UnityEngine.Object exists) => throw null;
        public static bool operator !=(UnityEngine.Object x, UnityEngine.Object y) => throw null;
    }
    public struct Quaternion
    {
        public static UnityEngine.Quaternion LookRotation(UnityEngine.Vector3 forward, UnityEngine.Vector3 upwards) => throw null;
        public static UnityEngine.Quaternion AngleAxis(float angle, UnityEngine.Vector3 axis) => throw null;
        public static UnityEngine.Quaternion Euler(float x, float y, float z) => throw null;
        public static UnityEngine.Quaternion identity { get => throw null; }
        public static UnityEngine.Quaternion operator *(UnityEngine.Quaternion lhs, UnityEngine.Quaternion rhs) => throw null;
        public static UnityEngine.Vector3 operator *(UnityEngine.Quaternion rotation, UnityEngine.Vector3 point) => throw null;
        public Quaternion(float x, float y, float z, float w) => throw null;
        public UnityEngine.Quaternion normalized { get => throw null; }
        public static UnityEngine.Quaternion Inverse(UnityEngine.Quaternion q) => throw null;
        public static UnityEngine.Quaternion FromToRotation(UnityEngine.Vector3 a, UnityEngine.Vector3 b) => throw null;
        public float x, y, z, w;
    }
    public struct Rect
    {
        public Rect(float x, float y, float width, float height) => throw null;
    }
    public class RectTransform : UnityEngine.Transform
    {
        public UnityEngine.Vector2 anchorMax { get => throw null; set => throw null; }
        public UnityEngine.Vector2 anchorMin { get => throw null; set => throw null; }
        public UnityEngine.Vector2 anchoredPosition { get => throw null; set => throw null; }
        public UnityEngine.Vector2 offsetMax { get => throw null; set => throw null; }
        public UnityEngine.Vector2 offsetMin { get => throw null; set => throw null; }
        public UnityEngine.Vector2 pivot { get => throw null; set => throw null; }
        public UnityEngine.Vector2 sizeDelta { get => throw null; set => throw null; }
    }
    public class RenderSettings : UnityEngine.Object
    {
        public static UnityEngine.Color ambientEquatorColor { get => throw null; set => throw null; }
        public static UnityEngine.Color ambientGroundColor { get => throw null; set => throw null; }
        public static float ambientIntensity { get => throw null; set => throw null; }
        public static UnityEngine.Rendering.AmbientMode ambientMode { get => throw null; set => throw null; }
        public static UnityEngine.Rendering.SphericalHarmonicsL2 ambientProbe { get => throw null; set => throw null; }
        public static UnityEngine.Color ambientSkyColor { get => throw null; set => throw null; }
        public static UnityEngine.Texture customReflectionTexture { get => throw null; set => throw null; }
        public static UnityEngine.Rendering.DefaultReflectionMode defaultReflectionMode { get => throw null; set => throw null; }
        public static bool fog { get => throw null; set => throw null; }
        public static UnityEngine.Color fogColor { get => throw null; set => throw null; }
        public static float fogDensity { get => throw null; set => throw null; }
        public static float fogEndDistance { get => throw null; set => throw null; }
        public static UnityEngine.FogMode fogMode { get => throw null; set => throw null; }
        public static float fogStartDistance { get => throw null; set => throw null; }
        public static int reflectionBounces { get => throw null; set => throw null; }
        public static float reflectionIntensity { get => throw null; set => throw null; }
        public static UnityEngine.Material skybox { get => throw null; set => throw null; }
        public static UnityEngine.Light sun { get => throw null; set => throw null; }
    }
    public class RenderTexture : UnityEngine.Texture
    {
        public static UnityEngine.RenderTexture GetTemporary(int width, int height, int depthBuffer, UnityEngine.RenderTextureFormat format) => throw null;
        public static void ReleaseTemporary(UnityEngine.RenderTexture temp) => throw null;
        public static UnityEngine.RenderTexture active { get => throw null; set => throw null; }
    }
    public enum RenderTextureFormat { }
    public class Renderer : UnityEngine.Component
    {
        public void GetPropertyBlock(UnityEngine.MaterialPropertyBlock properties) => throw null;
        public void GetPropertyBlock(UnityEngine.MaterialPropertyBlock properties, int materialIndex) => throw null;
        public void SetPropertyBlock(UnityEngine.MaterialPropertyBlock properties) => throw null;
        public void SetPropertyBlock(UnityEngine.MaterialPropertyBlock properties, int materialIndex) => throw null;
        public bool enabled { get => throw null; set => throw null; }
        public bool forceRenderingOff { get => throw null; set => throw null; }
        public bool receiveShadows { get => throw null; set => throw null; }
        public UnityEngine.Rendering.ShadowCastingMode shadowCastingMode { get => throw null; set => throw null; }
        public UnityEngine.Material sharedMaterial { get => throw null; set => throw null; }
        public Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<UnityEngine.Material> sharedMaterials { get => throw null; set => throw null; }
    }
    public class Resources : Il2CppSystem.Object
    {
        public static Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppArrayBase<T> FindObjectsOfTypeAll<T>() where T : UnityEngine.Object => throw null;
        public static T GetBuiltinResource<T>(string path) where T : UnityEngine.Object => throw null;
    }
    public class Screen : Il2CppSystem.Object
    {
        public static int height { get => throw null; }
        public static int width { get => throw null; }
    }
    public class Shader : UnityEngine.Object
    {
        public static UnityEngine.Shader Find(string name) => throw null;
        public static int PropertyToID(string name) => throw null;
        public bool isSupported { get => throw null; }
    }
    public class SkinnedMeshRenderer : UnityEngine.Renderer
    {
        public UnityEngine.Mesh sharedMesh { get => throw null; set => throw null; }
    }
    public class Sprite : UnityEngine.Object
    {
        public UnityEngine.Texture2D texture { get => throw null; }
    }
    public class Texture : UnityEngine.Object
    {
        public int height { get => throw null; set => throw null; }
        public int width { get => throw null; set => throw null; }
        public UnityEngine.TextureWrapMode wrapMode { get => throw null; set => throw null; }
    }
    public class Texture2D : UnityEngine.Texture
    {
        protected Texture2D() { }
        public Texture2D(int width, int height, UnityEngine.TextureFormat textureFormat, bool mipChain) => throw null;
        public Texture2D(int width, int height, UnityEngine.TextureFormat textureFormat, bool mipChain, bool linear) => throw null;
        public void Apply(bool updateMipmaps, bool makeNoLongerReadable) => throw null;
        public void LoadRawTextureData(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<byte> data) => throw null;
        public void ReadPixels(UnityEngine.Rect source, int destX, int destY, bool recalculateMipMaps) => throw null;
    }
    public enum TextureFormat { }
    public enum TextureWrapMode { }
    public class Time : Il2CppSystem.Object
    {
        public static float fixedDeltaTime { get => throw null; }
        public static int frameCount { get => throw null; }
        public static float realtimeSinceStartup { get => throw null; }
        public static float unscaledDeltaTime { get => throw null; }
    }
    public class Transform : UnityEngine.Component
    {
        public UnityEngine.Transform Find(string n) => throw null;
        public UnityEngine.Transform GetChild(int index) => throw null;
        public UnityEngine.Vector3 InverseTransformPoint(UnityEngine.Vector3 position) => throw null;
        public bool IsChildOf(UnityEngine.Transform parent) => throw null;
        public void SetParent(UnityEngine.Transform parent, bool worldPositionStays) => throw null;
        public void SetPositionAndRotation(UnityEngine.Vector3 position, UnityEngine.Quaternion rotation) => throw null;
        public UnityEngine.Vector3 TransformPoint(UnityEngine.Vector3 position) => throw null;
        public int childCount { get => throw null; }
        public UnityEngine.Vector3 eulerAngles { get => throw null; set => throw null; }
        public UnityEngine.Vector3 forward { get => throw null; set => throw null; }
        public UnityEngine.Vector3 localPosition { get => throw null; set => throw null; }
        public UnityEngine.Quaternion localRotation { get => throw null; set => throw null; }
        public UnityEngine.Vector3 localScale { get => throw null; set => throw null; }
        public UnityEngine.Vector3 lossyScale { get => throw null; }
        public UnityEngine.Transform parent { get => throw null; set => throw null; }
        public UnityEngine.Vector3 position { get => throw null; set => throw null; }
        public UnityEngine.Quaternion rotation { get => throw null; set => throw null; }
        public UnityEngine.Vector3 up { get => throw null; set => throw null; }
    }
    public struct Vector2
    {
        public Vector2(float x, float y) => throw null;
        public static UnityEngine.Vector2 MoveTowards(UnityEngine.Vector2 current, UnityEngine.Vector2 target, float maxDistanceDelta) => throw null;
        public static UnityEngine.Vector2 one { get => throw null; }
        public float x;
        public float y;
        public static UnityEngine.Vector2 zero { get => throw null; }
    }
    public struct Vector3
    {
        public Vector3(float x, float y, float z) => throw null;
        public static UnityEngine.Vector3 Cross(UnityEngine.Vector3 lhs, UnityEngine.Vector3 rhs) => throw null;
        public static float Dot(UnityEngine.Vector3 lhs, UnityEngine.Vector3 rhs) => throw null;
        public static UnityEngine.Vector3 down { get => throw null; }
        public static UnityEngine.Vector3 forward { get => throw null; }
        public float magnitude { get => throw null; }
        public UnityEngine.Vector3 normalized { get => throw null; }
        public static UnityEngine.Vector3 one { get => throw null; }
        public static UnityEngine.Vector3 operator +(UnityEngine.Vector3 a, UnityEngine.Vector3 b) => throw null;
        public static bool operator ==(UnityEngine.Vector3 lhs, UnityEngine.Vector3 rhs) => throw null;
        public static bool operator !=(UnityEngine.Vector3 lhs, UnityEngine.Vector3 rhs) => throw null;
        public static UnityEngine.Vector3 operator *(UnityEngine.Vector3 a, float d) => throw null;
        public static UnityEngine.Vector3 operator -(UnityEngine.Vector3 a, UnityEngine.Vector3 b) => throw null;
        public static UnityEngine.Vector3 operator -(UnityEngine.Vector3 a) => throw null;
        public static UnityEngine.Vector3 right { get => throw null; }
        public float sqrMagnitude { get => throw null; }
        public static UnityEngine.Vector3 up { get => throw null; }
        public float x;
        public float y;
        public float z;
        public static UnityEngine.Vector3 zero { get => throw null; }
    }
    public struct Vector4
    {
        public Vector4(float x, float y, float z, float w) => throw null;
    }
    public class YieldInstruction : Il2CppSystem.Object { }
}

namespace UnityEngine.Events
{
    public class UnityAction : Il2CppSystem.MulticastDelegate { }
    public class UnityEvent : UnityEngine.Events.UnityEventBase
    {
        public UnityEvent() => throw null;
        public void AddListener(UnityEngine.Events.UnityAction call) => throw null;
    }
    public class UnityEventBase : Il2CppSystem.Object { }
}

namespace UnityEngine.Rendering
{
    public enum AmbientMode { }
    public enum DefaultReflectionMode { }
    public enum ShadowCastingMode { }
    public struct SphericalHarmonicsL2 { }
}

namespace UnityEngine.SceneManagement
{
    public enum LoadSceneMode { }
    public struct Scene
    {
        public Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<UnityEngine.GameObject> GetRootGameObjects() => throw null;
        public bool IsValid() => throw null;
        public int buildIndex { get => throw null; }
        public int handle { get => throw null; }
        public bool isLoaded { get => throw null; }
        public string name { get => throw null; set => throw null; }
        public string path { get => throw null; }
    }
    public class SceneManager : Il2CppSystem.Object
    {
        public static UnityEngine.SceneManagement.Scene GetActiveScene() => throw null;
        public static UnityEngine.SceneManagement.Scene GetSceneByName(string name) => throw null;
        public static UnityEngine.AsyncOperation LoadSceneAsync(string sceneName, UnityEngine.SceneManagement.LoadSceneMode mode) => throw null;
        public static UnityEngine.AsyncOperation UnloadSceneAsync(UnityEngine.SceneManagement.Scene scene) => throw null;
    }
    public static class SceneUtility
    {
        public static int GetBuildIndexByScenePath(string scenePath) => throw null;
    }
}
