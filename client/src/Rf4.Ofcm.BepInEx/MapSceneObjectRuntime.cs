using Il2CppInterop.Runtime.InteropTypes;
using Rf4.Ofcm.Api;
using Rf4.Ofcm.Core;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Rf4.Ofcm.BepInEx;

internal sealed partial class BepInExContentRuntime
{
    private readonly bool _hasSceneBindings;
    private readonly List<GameObject> _sceneInstances = new();
    private int? _objectSceneHandle;
    private long _nextSceneCheck;

    private void TickSceneObjects()
    {
        if (!_hasSceneBindings || Environment.TickCount64 < _nextSceneCheck) return;
        _nextSceneCheck = Environment.TickCount64 + 500;
        try
        {
            var scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || !scene.isLoaded || SceneHandleCompat.Get(scene) == _objectSceneHandle) return;
            // Unity stores RenderSettings per scene. Never write the previous
            // scene's values into the newly active scene.
            _restoreEnvironment = null;
            ClearSceneMedia();
            ClearSceneObjects();
            _objectSceneHandle = SceneHandleCompat.Get(scene);
            if (scene.buildIndex >= 0) return;
            var map = CurrentMap(scene);
            if (map == null) return;
            ApplyEnvironment(SceneHandleCompat.Get(scene), map);
            ApplySceneMedia(scene, map);
            if (MapSceneObject.ForMap(map).Count == 0) return;
            MountSceneObjects(scene, map);
        }
        catch (Exception ex)
        {
            ClearSceneObjects();
            _log.LogWarning($"OFCM scene objects unavailable: {ex.GetBaseException().Message}");
        }
    }

    private MapContentDefinition? CurrentMap(Scene scene)
    {
        if (!scene.IsValid() || !scene.isLoaded || scene.buildIndex >= 0) return null;
        var maps = _host.Content.Maps;
        // Prefer the complete scene path. Some versions expose only a short name.
        var map = maps.SingleOrDefault(m => !string.IsNullOrWhiteSpace(m.SceneAssetPath) &&
            SceneManager.GetSceneByName(MapRoutes.Normalize(m.SceneAssetPath)) is var target &&
            target.IsValid() && SceneHandleCompat.Get(target) == SceneHandleCompat.Get(scene));
        map ??= MapRoutes.ForScene(maps, new SceneSnapshot(scene.name, "", scene.buildIndex));
        return map;
    }

    private void MountSceneObjects(Scene scene, MapContentDefinition map)
    {
        // Resolve every anchor before instantiating anything. A clone cannot
        // become an accidental parent for another declaration in the same batch.
        var roots = scene.GetRootGameObjects().Select(root => root.transform).ToArray();
        var mounts = MapSceneObject.ForMap(map).Select(row =>
        {
            var anchor = row.Resolve(roots, t => t.name, Children);
            if (_assetService.LoadAsset(row.AssetId) is not Il2CppObjectBase asset ||
                asset.TryCast<GameObject>() is not { } source)
                throw new InvalidDataException($"Map '{map.Id}' object '{row.Id}' cannot load prefab '{row.AssetId}'.");
            return (row, anchor, source);
        }).ToArray();
        foreach (var (row, anchor, source) in mounts)
        {
            var instance = Object.Instantiate(source, anchor, false);
            _sceneInstances.Add(instance);
            instance.name = $"{map.Id}.{row.Id}";
        }
        _log.LogInfo($"OFCM mounted {mounts.Length} scene objects for '{map.Id}' in scene {SceneHandleCompat.Get(scene)}.");
    }

    private static IEnumerable<Transform> Children(Transform parent)
    {
        var count = parent.childCount;
        for (var i = 0; i < count; i++) yield return parent.GetChild(i);
    }

    private void ClearSceneObjects()
    {
        foreach (var instance in _sceneInstances)
            if (instance) Object.Destroy(instance);
        _sceneInstances.Clear();
    }
}
