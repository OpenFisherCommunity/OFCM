using Rf4.Ofcm.Api;
using Rf4.Ofcm.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Rf4.Ofcm.BepInEx;

internal sealed partial class BepInExContentRuntime
{
    private Action? _restoreEnvironment;

    private void ApplyEnvironment(int handle, MapContentDefinition map)
    {
        var settings = MapEnvironment.ForMap(map);
        if (!settings.HasOverrides) return;
        var restore = new Stack<Action>();
        _restoreEnvironment = () =>
        {
            if (SceneHandleCompat.Get(SceneManager.GetActiveScene()) != handle) return;
            while (restore.TryPop(out var undo))
            {
                try { undo(); }
                catch (Exception ex) { _log.LogWarning($"OFCM environment restore: {ex.GetBaseException().Message}"); }
            }
        };
        try
        {
            // Some Unity 6 player builds expose RenderSettings.fog as get-only; only write when a setter exists.
            var fogProperty = typeof(RenderSettings).GetProperty("fog");
            if (fogProperty?.CanWrite == true)
                Set(settings.Fog, () => RenderSettings.fog, value => fogProperty.SetValue(null, value));
            Set(settings.FogDensity, () => RenderSettings.fogDensity, value => RenderSettings.fogDensity = value);
            Set(settings.AmbientIntensity, () => RenderSettings.ambientIntensity, value => RenderSettings.ambientIntensity = value);
            Set(settings.ReflectionIntensity, () => RenderSettings.reflectionIntensity, value => RenderSettings.reflectionIntensity = value);
            _log.LogInfo($"OFCM applied scene environment for '{map.Id}' in scene {handle}.");
        }
        catch (Exception ex)
        {
            RestoreEnvironment();
            _log.LogWarning($"OFCM environment unavailable for '{map.Id}': {ex.GetBaseException().Message}");
        }

        void Set<T>(T? requested, Func<T> read, Action<T> write) where T : struct
        {
            if (requested is not T value) return;
            var before = read();
            restore.Push(() => { if (read().Equals(value)) write(before); });
            write(value);
        }
    }

    private void RestoreEnvironment()
    {
        try { _restoreEnvironment?.Invoke(); }
        catch (Exception ex) { _log.LogWarning($"OFCM environment cleanup: {ex.GetBaseException().Message}"); }
        finally { _restoreEnvironment = null; }
    }
}
