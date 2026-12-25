using System.Linq.Expressions;
using System.Reflection;
using Il2CppInterop.Runtime.InteropTypes;
using Rf4.Ofcm.Api;
using Rf4.Ofcm.Core;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Rf4.Ofcm.BepInEx;

internal sealed partial class BepInExContentRuntime
{
    private readonly Stack<Action> _mediaCleanup = new();

    private void ApplySceneMedia(Scene scene, MapContentDefinition map)
    {
        var bindings = MapSceneMedia.ForMap(map);
        if (bindings.Count == 0) return;
        var roots = scene.GetRootGameObjects().Select(root => root.transform).ToArray();
        foreach (var binding in bindings)
        {
            var before = _mediaCleanup.Count;
            try
            {
                var anchor = TransformPath.Resolve(binding.Id, binding.AnchorPath, roots, t => t.name, Children);
                if (_assetService.LoadAsset(binding.AssetId) is not Il2CppObjectBase value)
                    throw new InvalidDataException($"Missing asset '{binding.AssetId}'.");
                if (SceneHandleCompat.Get(SceneManager.GetActiveScene()) != SceneHandleCompat.Get(scene)) return;
                switch (binding.Target)
                {
                    case "image":
                        var image = Unique<Image>(anchor);
                        var sprite = Require<Sprite>(value);
                        var oldSprite = image.sprite;
                        _mediaCleanup.Push(() => { if (image && image.sprite == sprite) image.sprite = oldSprite; });
                        image.sprite = sprite;
                        break;
                    case "rawImage":
                        var raw = Unique<RawImage>(anchor);
                        var texture = Require<Texture2D>(value);
                        var oldTexture = raw.texture;
                        _mediaCleanup.Push(() => { if (raw && raw.texture == texture) raw.texture = oldTexture; });
                        raw.texture = texture;
                        break;
                    case "audioSource":
                        BindAudio(Unique<AudioSource>(anchor), Require<AudioClip>(value), binding, SceneHandleCompat.Get(scene));
                        break;
                }
            }
            catch (Exception ex)
            {
                ClearSceneMedia(before);
                _log.LogWarning($"OFCM media '{map.Id}/{binding.Id}' at '{binding.AnchorPath}' " +
                    $"({binding.AssetId}): {ex.GetBaseException().Message}");
            }
        }

        static T Unique<T>(Transform anchor) where T : Component
        {
            var components = anchor.GetComponents<T>();
            if (components.Length != 1)
                throw new InvalidDataException($"Expected one {typeof(T).Name}, found {components.Length}.");
            return components[0];
        }
        static T Require<T>(Il2CppObjectBase value) where T : UnityEngine.Object =>
            value.TryCast<T>() ?? throw new InvalidDataException($"Expected {typeof(T).Name}.");
    }

    private void BindAudio(AudioSource source, AudioClip clip, MapSceneMedia binding, int handle)
    {
        var oldClip = source.clip;
        var wasPlaying = source.isPlaying;
        var oldLoop = source.loop;
        _mediaCleanup.Push(() =>
        {
            if (!source || source.clip != clip) return;
            source.Stop();
            source.clip = oldClip;
            if (binding.Loop == source.loop) source.loop = oldLoop;
            if (wasPlaying && oldClip && source.isActiveAndEnabled &&
                SceneHandleCompat.Get(SceneManager.GetActiveScene()) == handle) source.Play();
        });
        source.clip = clip;
        if (wasPlaying) source.Stop();
        if (binding.Loop.HasValue) source.loop = binding.Loop.Value;
        if ((binding.PlayOnEnter || wasPlaying) && source.isActiveAndEnabled) source.Play();
    }

    private void ClearSceneMedia(int keep = 0)
    {
        while (_mediaCleanup.Count > keep)
        {
            try { _mediaCleanup.Pop()(); }
            catch (Exception ex) { _log.LogWarning($"OFCM media cleanup: {ex.GetBaseException().Message}"); }
        }
    }
}


/// <summary>
/// Reads Scene.handle as an int across Unity 2022 (int handle) and Unity 6 (SceneHandle.m_Value.m_Data)
/// without referencing version-specific handle structs at compile time.
/// </summary>
internal static class SceneHandleCompat
{
    private static readonly Func<Scene, int> Getter = BuildGetter();

    internal static int Get(Scene scene) => Getter(scene);

    private static Func<Scene, int> BuildGetter()
    {
        var property = typeof(Scene).GetProperty("handle", BindingFlags.Public | BindingFlags.Instance)
            ?? throw new MissingMemberException(typeof(Scene).FullName, "handle");
        var sceneParam = Expression.Parameter(typeof(Scene), "scene");
        var handleExpr = Expression.Property(sceneParam, property);
        if (property.PropertyType == typeof(int))
            return Expression.Lambda<Func<Scene, int>>(handleExpr, sceneParam).Compile();

        var entityField = property.PropertyType.GetField("m_Value", BindingFlags.Public | BindingFlags.Instance)
            ?? throw new MissingMemberException(property.PropertyType.FullName, "m_Value");
        var dataField = entityField.FieldType.GetField("m_Data", BindingFlags.Public | BindingFlags.Instance)
            ?? throw new MissingMemberException(entityField.FieldType.FullName, "m_Data");
        return Expression.Lambda<Func<Scene, int>>(
            Expression.Field(Expression.Field(handleExpr, entityField), dataField), sceneParam).Compile();
    }
}
