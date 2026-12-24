using RF4.Client.FishingScene;
using UnityEngine;
using Object = UnityEngine.Object;
using V = System.Numerics.Vector3;
using Q = System.Numerics.Quaternion;

namespace Rf4.Ofcm.VisibleAnglers;

internal sealed class Headlamp
{
    private HeadTorch? _torch;
    private Light? _source;
    private long _next;

    public Beam? Capture(Fisher fisher, Vector3 origin, long now)
    {
        if ((!_torch || !_source) && now >= _next)
        {
            _next = now + 400;
            _torch = fisher.GetComponentInChildren<HeadTorch>(true) ??
                Camera.main?.GetComponentInChildren<HeadTorch>(true) ?? Object.FindObjectOfType<HeadTorch>();
            _source = _torch?.hoadenlnhpn ?? _torch?.GetComponentInChildren<Light>(true);
        }
        if (!_torch) return null;
        if (_torch!.hoadenlnhpn) _source = _torch.hoadenlnhpn;
        return Read(_source, origin);
    }

    internal static Beam? Read(Light? source, Vector3 origin)
    {
        if (!source || !source!.isActiveAndEnabled || source.intensity <= .001f || source.range <= 0) return null;
        var offset = source.transform.position - origin;
        var rotation = source.transform.rotation;
        Color32 color = source.color;
        uint rgba = (uint)(color.r | color.g << 8 | color.b << 16 | color.a << 24);
        var beam = new Beam(new V(offset.x, offset.y, offset.z),
            new Q(rotation.x, rotation.y, rotation.z, rotation.w), Math.Min(source.range, 120),
            Math.Clamp(source.spotAngle, 1, 150), Math.Min(source.intensity, 20), rgba);
        return beam.Valid ? beam : null;
    }
}

// Only the light is reproduced. No remote input, weather controller, audio or shadows.
internal sealed class HeadlampView
{
    private Light? _light;
    public bool Lit => _light && _light!.enabled;

    public void Draw(Transform parent, Beam? beam, float blend)
    {
        if (beam is not Beam data)
        {
            if (_light) _light!.enabled = false;
            return;
        }
        var weight = Lit ? blend : 1f;
        if (!_light)
        {
            var node = new GameObject("OFCM · 头灯");
            node.transform.SetParent(parent, false);
            _light = node.AddComponent<Light>();
            _light.type = LightType.Spot;
            _light.shadows = LightShadows.None;
        }
        var p = data.Offset;
        var q = data.Rotation;
        var t = _light!.transform;
        t.localPosition = Vector3.Lerp(t.localPosition, new Vector3(p.X, p.Y, p.Z), weight);
        t.rotation = Quaternion.Slerp(t.rotation, new Quaternion(q.X, q.Y, q.Z, q.W), weight);
        var c = data.Color;
        _light.color = new Color32((byte)c, (byte)(c >> 8), (byte)(c >> 16), 255);
        _light.range = data.Range;
        _light.spotAngle = data.Angle;
        _light.intensity = data.Intensity;
        _light.enabled = true;
    }
}
