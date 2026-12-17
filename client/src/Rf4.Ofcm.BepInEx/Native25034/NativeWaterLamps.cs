using RF4.Client.Weather;
using global::Ofcm.Water;
using UnityEngine;
using UnityEngine.Events;

namespace Rf4.Ofcm.BepInEx;

internal sealed partial class IslandWorld
{
    // Opt-in pack convention: an inactive group of ordinary, childless
    // Unity point lights. No serialized game scripts, global lights or
    // additional weather managers. The engine registers the lamps itself.
    private void BindLamps()
    {
        var group = _root.transform.Find(WaterFixtures.Quay);
        if (!group) return;
        ConfigureLamps(group, false);
        _undo.Add(() => SwitchOff(group));
        group.gameObject.SetActive(true);
        _log($"Water lamps: {group.childCount} native fixtures.");
    }

    internal static void SwitchOff(Transform group)
    {
        if (!group || !group.gameObject.activeSelf) return;
        // Disabling a parent hides the fixtures, but in 25034 does not
        // remove them from WeatherLamplight.activeLights until destruction.
        try
        {
            foreach (var lamp in group.GetComponentsInChildren<WeatherLamplight>(true))
                if (lamp)
                {
                    // The weather manager may keep a callback even after
                    // the parent has been disabled. Park in manual OFF.
                    lamp.manualMode = true;
                    lamp.manualOn = false;
                    lamp.jenpfnoabic(0f, true);
                }
        }
        finally { group.gameObject.SetActive(false); }
    }

    internal static void ConfigureLamps(Transform group, bool mobile)
    {
        WaterFixtures.Check(group, mobile);
        for (int i = 0; i < group.childCount; i++)
        {
            var fixture = group.GetChild(i);
            var node = fixture.gameObject;
            var source = fixture.GetComponent<Light>();

            // WeatherLamplight.jenpfnoabic (25034, 0x7c3d90) interpolates
            // range/intensity and maintains activeLights. Configure while
            // inactive; OnEnable must see an initialized object.
            source.shadows = (LightShadows)0;
            var lamp = node.AddComponent<WeatherLamplight>();
            lamp.controlChildren = false;
            lamp.manualMode = false;
            lamp.bSwithOffAtDay = true;
            lamp.bDisableShadows = true;
            lamp.broken = 0;
            lamp.ColorRGB = source.color;
            lamp.minRange = source.range * .3f;
            lamp.maxRange = source.range;
            lamp.minIntensity = 0;
            lamp.maxIntensity = source.intensity;
            lamp.lightOnEvent = new UnityEvent();
            lamp.lightOffEvent = new UnityEvent();
        }
    }
}
