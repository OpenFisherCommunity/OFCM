using UnityEngine;

namespace Rf4.Ofcm.BepInEx;

// SetActiveScene changes which RenderSettings the game weather system drives.
// Capture the live environment, not baked probes or lightmaps from another terrain.
// The original scene keeps its own settings; switching back restores that scene.
internal static class NativeWaterLighting
{
    internal static Action Capture(Action<string> log)
    {
        var sky = RenderSettings.skybox;
        var sun = RenderSettings.sun;
        var fog = RenderSettings.fog;
        var mode = RenderSettings.fogMode;
        var density = RenderSettings.fogDensity;
        var colour = RenderSettings.fogColor;
        var near = RenderSettings.fogStartDistance;
        var far = RenderSettings.fogEndDistance;
        var ambient = RenderSettings.ambientMode;
        var upper = RenderSettings.ambientSkyColor;
        var mid = RenderSettings.ambientEquatorColor;
        var lower = RenderSettings.ambientGroundColor;
        var intensity = RenderSettings.ambientIntensity;
        var probe = RenderSettings.ambientProbe;
        var reflections = RenderSettings.defaultReflectionMode;
        var strength = RenderSettings.reflectionIntensity;
        var bounces = RenderSettings.reflectionBounces;
        var cube = RenderSettings.customReflectionTexture;
        return () =>
        {
            RenderSettings.skybox = sky;
            RenderSettings.sun = sun;
            RenderSettings.fog = fog;
            RenderSettings.fogMode = mode;
            RenderSettings.fogDensity = density;
            RenderSettings.fogColor = colour;
            RenderSettings.fogStartDistance = near;
            RenderSettings.fogEndDistance = far;
            RenderSettings.ambientMode = ambient;
            RenderSettings.ambientSkyColor = upper;
            RenderSettings.ambientEquatorColor = mid;
            RenderSettings.ambientGroundColor = lower;
            RenderSettings.ambientIntensity = intensity;
            // Unity 2022.3: Skybox / Custom. Interop enum constants may be null.
            if ((int)ambient is 0 or 4)
                RenderSettings.ambientProbe = probe;
            RenderSettings.defaultReflectionMode = reflections;
            RenderSettings.reflectionIntensity = strength;
            RenderSettings.reflectionBounces = bounces;
            if (cube) RenderSettings.customReflectionTexture = cube;
            log($"Native water lighting: sky={(sky ? sky.name : "-")}, sun={(sun ? sun.name : "-")}, ambient={ambient}, fog={fog}, reflections={reflections}.");
        };
    }
}
