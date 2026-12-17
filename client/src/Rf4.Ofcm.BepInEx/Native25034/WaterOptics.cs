using System.Text.Json;

namespace Rf4.Ofcm.BepInEx;

// Author-facing values only. No shader IDs, keywords or executable callbacks
// are accepted from a content pack. Omitted optics keep the host's water.
internal sealed record WaterOptics(WaterOptics.Rgb Deep, WaterOptics.Rgb Grazing,
    WaterOptics.Rgb Scatter, WaterOptics.Rgb Attenuation, float Subsurface,
    float SunScatter, float SunFalloff, float Fresnel, float Roughness)
{
    internal readonly record struct Rgb(float Red, float Green, float Blue);

    internal static WaterOptics? Read(string data)
    {
        using var doc = JsonDocument.Parse(data);
        if (!doc.RootElement.TryGetProperty("waterRuntime", out var runtime) ||
            !runtime.TryGetProperty("optics", out var spec)) return null;
        if (spec.GetProperty("version").GetInt32() != 1)
            throw new InvalidDataException("水面参数版本不兼容");
        float Number(string key, float min, float max, int index = -1)
        {
            var token = spec.GetProperty(key);
            float value = (index < 0 ? token : token[index]).GetSingle();
            if (!float.IsFinite(value) || value < min || value > max)
                throw new InvalidDataException("水面参数超出范围：" + key);
            return value;
        }
        Rgb Triple(string key, float min = 0, float max = 1)
        {
            if (spec.GetProperty(key).GetArrayLength() != 3)
                throw new InvalidDataException("水面参数需要三个分量：" + key);
            return new(Number(key, min, max, 0), Number(key, min, max, 1), Number(key, min, max, 2));
        }
        return new(Triple("deep"), Triple("grazing"), Triple("scatter"), Triple("attenuation", .01f, 64),
            Number("subsurface", 0, 2), Number("sunScatter", 0, 4), Number("sunFalloff", 1, 32),
            Number("fresnel", 1, 10), Number("roughness", 0, 1));
    }
}
