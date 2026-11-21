using System.Reflection;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

public sealed class ReflectionSceneReader
{
    private static readonly long RetryTicks = TimeSpan.FromSeconds(2).Ticks;

    private readonly object _discoveryGate = new();
    private readonly Action<Exception>? _onFailure;
    private SceneAccessor? _accessor;
    private long _nextDiscoveryAttemptTicks;
    private int _failureLogged;

    public ReflectionSceneReader(Action<Exception>? onFailure = null)
    {
        _onFailure = onFailure;
    }

    public bool IsAvailable => GetAccessor() is not null;

    public bool TryRead(out SceneSnapshot? snapshot)
    {
        var accessor = GetAccessor();
        if (accessor is null)
        {
            snapshot = null;
            return false;
        }

        try
        {
            snapshot = accessor.Read();
            return snapshot is not null;
        }
        catch (Exception exception)
        {
            if (Interlocked.Exchange(ref _failureLogged, 1) == 0)
            {
                _onFailure?.Invoke(exception);
            }

            snapshot = null;
            return false;
        }
    }

    private SceneAccessor? GetAccessor()
    {
        var existing = Volatile.Read(ref _accessor);
        if (existing is not null)
        {
            return existing;
        }

        lock (_discoveryGate)
        {
            existing = _accessor;
            if (existing is not null)
            {
                return existing;
            }

            var now = DateTime.UtcNow.Ticks;
            if (now < _nextDiscoveryAttemptTicks)
            {
                return null;
            }

            var discovered = SceneAccessor.Discover();
            if (discovered is null)
            {
                _nextDiscoveryAttemptTicks = now + RetryTicks;
                return null;
            }

            Volatile.Write(ref _accessor, discovered);
            return discovered;
        }
    }

    private sealed class SceneAccessor
    {
        private readonly MethodInfo _getActiveScene;
        private readonly PropertyInfo _name;
        private readonly PropertyInfo _path;
        private readonly PropertyInfo _buildIndex;

        private SceneAccessor(
            MethodInfo getActiveScene,
            PropertyInfo name,
            PropertyInfo path,
            PropertyInfo buildIndex)
        {
            _getActiveScene = getActiveScene;
            _name = name;
            _path = path;
            _buildIndex = buildIndex;
        }

        public static SceneAccessor? Discover()
        {
            try
            {
                var managerType = ReflectionTypeFinder.Find(
                    "UnityEngine.SceneManagement.SceneManager",
                    "UnityEngine.CoreModule");
                var getActiveScene = managerType?.GetMethod(
                    "GetActiveScene",
                    BindingFlags.Public | BindingFlags.Static,
                    binder: null,
                    types: Type.EmptyTypes,
                    modifiers: null);

                if (managerType is null || getActiveScene is null)
                {
                    return null;
                }

                var sceneType = getActiveScene.ReturnType;
                var name = sceneType.GetProperty("name", BindingFlags.Public | BindingFlags.Instance);
                var path = sceneType.GetProperty("path", BindingFlags.Public | BindingFlags.Instance);
                var buildIndex = sceneType.GetProperty("buildIndex", BindingFlags.Public | BindingFlags.Instance);
                if (name is null || path is null || buildIndex is null)
                {
                    return null;
                }

                return new SceneAccessor(getActiveScene, name, path, buildIndex);
            }
            catch
            {
                return null;
            }
        }

        public SceneSnapshot? Read()
        {
            var scene = _getActiveScene.Invoke(null, null);
            if (scene is null)
            {
                return null;
            }

            var name = _name.GetValue(scene) as string ?? string.Empty;
            var path = _path.GetValue(scene) as string ?? string.Empty;
            var buildIndex = _buildIndex.GetValue(scene) is int index ? index : -1;
            return new SceneSnapshot(name, path, buildIndex);
        }
    }
}
