// Exercise the actual binding and cleanup code without loading Unity.
using Rf4.Ofcm.Api;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Rf4.Ofcm.BepInEx
{
    internal sealed partial class BepInExContentRuntime
    {
        private readonly MediaAssets _assetService = new();
        private readonly MediaLog _log = new();
        public Dictionary<string, UnityEngine.Object> Assets => _assetService;
        public List<string> Warnings => _log;
        private static IEnumerable<Transform> Children(Transform _) => Array.Empty<Transform>();

        public void Enter(MapContentDefinition map, int handle, params GameObject[] roots)
        {
            SceneManager.Active = new Scene(handle, roots);
            ApplySceneMedia(SceneManager.Active, map);
        }

        public void Leave(int activeHandle)
        {
            SceneManager.Active = new Scene(activeHandle, Array.Empty<GameObject>());
            ClearSceneMedia();
        }

        private sealed class MediaAssets : Dictionary<string, UnityEngine.Object>
        {
            public object? LoadAsset(string id) => this.GetValueOrDefault(id);
        }

        private sealed class MediaLog : List<string>
        {
            public void LogWarning(string text) => Add(text);
        }
    }
}

namespace Il2CppInterop.Runtime.InteropTypes
{
    public class Il2CppObjectBase
    {
        public T? TryCast<T>() where T : class => this as T;
    }
}

namespace UnityEngine
{
    public class Component : Object { }
    public sealed class GameObject(string name, params Component[] components)
    {
        public Transform transform { get; } = new(name, components);
    }
    public sealed class Transform(string label, Component[] components)
    {
        public string name => label;
        public T[] GetComponents<T>() where T : Component => components.OfType<T>().ToArray();
    }
    public sealed class AudioClip : Object { }
    public sealed class Sprite : Object { }
    public sealed class Texture2D : Object { }
    public sealed class AudioSource : Component
    {
        public AudioClip? clip;
        public bool isPlaying, loop;
        public bool isActiveAndEnabled = true;
        public int Starts;
        public void Play() { isPlaying = true; Starts++; }
        public void Stop() => isPlaying = false;
    }
}

namespace UnityEngine.UI
{
    public sealed class Image : Component { public Sprite? sprite; }
    public sealed class RawImage : Component { public Texture2D? texture; }
}
