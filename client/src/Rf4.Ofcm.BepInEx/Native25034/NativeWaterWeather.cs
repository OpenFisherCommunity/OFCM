using Il2CppInterop.Runtime.InteropTypes.Arrays;
using RF4.Client.Weather;
using Rf4.Ofcm.Core;
using Object = UnityEngine.Object;

namespace Rf4.Ofcm.BepInEx;

// 25034: the selector consumes daily records (0xce4f70); the scene consumes
// hourly records (0xc279e0). Neither record is owned by the departure lake.
internal sealed class NativeWaterWeather : IDisposable
{
    private readonly WaterClimate _climate;
    private readonly Action<string> _log;
    private WeatherPlanUpdater? _updater;
    private dgmagbbnekf? _previous, _ours;
    private int _day = int.MinValue;
    private long _next;
    // The active RF4 weather rig already blends the forecast, local gusts,
    // and rain. Drive only opted-in materials, not global shader uniforms.
    private const string Daylight = "_OfcmDaylight", Rain = "_OfcmRain", Wind = "_OfcmWind";
    private const string WindVector = "_OfcmWindXZ";
    private readonly List<(UnityEngine.Material Surface, string Property, float Previous)> _surfaces = new();
    private readonly List<(UnityEngine.Material Surface, UnityEngine.Vector4 Previous)> _gusts = new();
    private bool _lightReported;

    internal void BindSurfaces(UnityEngine.GameObject root)
    {
        var seen = new HashSet<int>();
        foreach (var renderer in root.GetComponentsInChildren<UnityEngine.Renderer>(true))
        foreach (var material in renderer.sharedMaterials)
        {
            if (!material || !seen.Add(material.GetInstanceID())) continue;
            foreach (string key in new[] { Daylight, Rain, Wind })
                if (material.HasProperty(key)) _surfaces.Add((material, key, material.GetFloat(key)));
            if (material.HasProperty(WindVector)) _gusts.Add((material, material.GetVector(WindVector)));
        }
    }

    private void UpdateSurfaces(WeatherPlanUpdater updater)
    {
        if (_surfaces.Count == 0 && _gusts.Count == 0) return;
        var director = updater.hknmmgplcna;
        var weather = director ? director.mgploimkaih : null;
        if (!weather || !weather!.isActiveAndEnabled) return;

        // WeatherLighting.jlgmkmdgnko (25034, 0xb68c70) normalizes actual
        // scene luminance between the two lamp thresholds. Time alone
        // doesn't include cloud cover, transitions or location.
        var lighting = weather.m_lighting;
        var rain = weather.m_RaintEffect;
        var wind = weather.m_Wind;
        var breeze = wind ? wind.ijokfiekpdh : UnityEngine.Vector3.zero;
        float light = Math.Clamp(lighting?.m_sceneLightFactor ?? 1f, 0, 1);
        float wet = Math.Clamp(rain?.m_intensity ?? 0f, 0, 1);
        float speed = Math.Clamp(breeze.magnitude, 0, 120);
        if (!float.IsFinite(light) || !float.IsFinite(wet) || !float.IsFinite(speed)) return;
        foreach (var (surface, key, _) in _surfaces)
            if (surface) surface.SetFloat(key, key == Daylight ? light : key == Rain ? wet : speed);
        var xz = new UnityEngine.Vector4(breeze.x, breeze.z, 0, 0);
        foreach (var (surface, _) in _gusts)
            if (surface) surface.SetVector(WindVector, xz);
        if (_lightReported) return;
        _lightReported = true;
        _log($"Water materials: {_surfaces.Count + _gusts.Count} inputs from {weather.name}, light={light:F2}, rain={wet:F2}, wind={speed:F2}.");
    }

    internal NativeWaterWeather(WaterClimate climate, Action<string> log)
    {
        _climate = climate;
        _log = log;
    }

    internal static int Today => nnfmkefpbdi.mkhalelhnak.beoopenpagb;

    internal static hanbgjacekb Forecast(WaterClimate? climate, int today)
    {
        var days = new Il2CppReferenceArray<lnamgnfdpod>(7);
        for (int i = 0; i < days.Length; i++)
        {
            // Match the neutral schedule in waterDob for maps with no authored
            // climate. The destination owns its preview even before first travel.
            var summary = climate?.Forecast(today + i)
                ?? (Sky: 1, AirC: 18f, WindKph: 7.2f, Water: 2);
            days[i] = new lnamgnfdpod
            {
                infjamehhje = today+i, fbmkojollkc = (oojcnabaegb)summary.Sky,
                bbhikbamime = summary.AirC, emhjgbohcij = summary.WindKph,
                fjokenmhgml = (fekbiohgola)summary.Water
            };
        }
        return new hanbgjacekb { mgbjgaebnne = days };
    }

    // Include both midnight edges for native interpolation. Only replace
    // the updater's working plan; leave the native place catalog intact.
    internal static dgmagbbnekf Plan(WaterClimate climate, int today)
    {
        var hours = new Il2CppReferenceArray<pbaadcaapog>(24*3+1);
        for (int i = 0; i < hours.Length; i++)
        {
            int day = today-1+i/24, hour = i%24;
            var h = climate.At(day,hour);
            hours[i] = new pbaadcaapog
            {
                beoopenpagb = day, haajpciicbp = hour, bbhikbamime = h.AirC,
                kbjjjifkhmk = h.Clouds, pmfdekaclke = h.Rain, cfejimakdcm = h.Thunder,
                damibkhkjlm = h.WindKph, dlaehohkmap = (nkhglmljhil)h.Direction,
                ickhcdmdhih = h.Fog, fjokenmhgml = (fekbiohgola)h.Water
            };
        }
        return new dgmagbbnekf { ppdeenelmnb = hours };
    }

    internal void Tick()
    {
        if (Environment.TickCount64 < _next) return;
        _next = Environment.TickCount64 + 125;
        if (!_updater) _updater = Object.FindObjectOfType<WeatherPlanUpdater>();
        if (!_updater) return;
        var updater = _updater!;
        UpdateSurfaces(updater);
        var current = updater.bikmdkjoeek;
        int day = Today;
        if (_ours != null && current?.Pointer == _ours.Pointer)
        {
            if (day == _day) return;
        }
        else _previous = current;
        _day = day;
        _ours = Plan(_climate, day);
        updater.bikmdkjoeek = _ours;
        if (updater.hknmmgplcna) updater.boceboknkfc(false,false);
        _log($"Water climate: applied game day {day}.");
    }

    public void Dispose()
    {
        foreach (var (surface, key, previous) in _surfaces)
            if (surface) surface.SetFloat(key, previous);
        _surfaces.Clear();
        foreach (var (surface, previous) in _gusts)
            if (surface) surface.SetVector(WindVector, previous);
        _gusts.Clear();
        if (!_updater || _ours == null || _updater!.bikmdkjoeek?.Pointer != _ours.Pointer) return;
        _updater.bikmdkjoeek = _previous!;
        if (_previous != null && _updater.hknmmgplcna) _updater.boceboknkfc(false,false);
        _log("Water climate: restored shore.");
    }
}
