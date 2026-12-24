using UnityEngine;

namespace Rf4.Ofcm.VisibleAnglers;

// Reel winding and outgoing line use different stock RF4 shaders. Only these
// known resource names may be loaded. Never tint a shared game material.
internal static class LineFinish
{
    private static readonly ulong RainbowId = GearKey.Id("mat_leska_ibl_multicolor");
    private static readonly ulong RainbowTex = GearKey.Id("leska_2_multicolor_diff");
    private static readonly ulong Plain = GearKey.Id("mat_leska");
    private static readonly ulong Multi = GearKey.Id("mat_leska_5s");
    private static readonly ulong Reverse = GearKey.Id("mat_leska_5s_f");
    private static readonly ulong MultiTex = GearKey.Id("leska_5s");
    private static readonly ulong ReverseTex = GearKey.Id("leska_5s_f");
    private static readonly Dictionary<string, Material> Stock = new();

    public static bool Rainbow(Finish f) => f.Material == RainbowId || f.Texture == RainbowTex;

    public static Material? Native(Finish? finish, bool spool)
    {
        if (finish is not { } f) return null;
        string? name = spool ? Rainbow(f) ? "mat_leska_ibl_multicolor" : null :
            f.Texture == ReverseTex ? "mat_leska_5s_f" : f.Texture == MultiTex ? "mat_leska_5s" :
            f.Material == Reverse ? "mat_leska_5s_f" : f.Material == Multi ? "mat_leska_5s" :
            f.Material == Plain ? "mat_leska" : null;
        if (name == null) return null;
        if (!Stock.TryGetValue(name, out var mat) || !mat)
            Stock[name] = mat = Resources.Load<Material>("materials/" + name);
        return mat ? mat : null;
    }

    public static uint Pack(Color32 c) => (uint)(c.r | c.g << 8 | c.b << 16 | c.a << 24);
    public static Color32 Unpack(uint c) => new((byte)c, (byte)(c >> 8), (byte)(c >> 16), (byte)(c >> 24));

    public static Finish? Read(Renderer renderer, MaterialPropertyBlock props)
    {
        var m = renderer.sharedMaterial;
        if (!m) return null;
        props.Clear();
        if (renderer.HasPropertyBlock()) renderer.GetPropertyBlock(props);
        var color = props.HasColor("_Color") ? props.GetColor("_Color") :
            m.HasProperty("_Color") ? m.GetColor("_Color") : Color.white;
        bool has = m.HasProperty("_MainTex");
        var tex = props.HasTexture("_MainTex") ? props.GetTexture("_MainTex") : has ? m.mainTexture : null;
        var uv = has ? m.mainTextureScale : Vector2.one;
        var xy = has ? m.mainTextureOffset : Vector2.zero;
        var st = props.HasVector("_MainTex_ST") ? props.GetVector("_MainTex_ST") : new Vector4(uv.x, uv.y, xy.x, xy.y);
        var line = renderer.TryCast<LineRenderer>();
        var tile = line ? line!.textureScale : Vector2.one;
        var value = new Finish(TackleReader.MaterialId(m), tex ? GearKey.Id(tex!.name.Replace(" (Instance)", "")) : 0,
            Pack(color), st.x, st.y, st.z, st.w, line ? (byte)line!.textureMode : (byte)0, tile.x, tile.y);
        return value.Valid ? value : null;
    }

    public static void Apply(Renderer renderer, Material fallback, Finish? finish, MaterialPropertyBlock props, bool spool)
    {
        var mat = spool ? Native(finish, true) ?? fallback : fallback;
        if (renderer.sharedMaterial != mat) renderer.sharedMaterial = mat;
        props.Clear();
        if (finish is { } f)
        {
            props.SetColor("_Color", Unpack(f.Tint));
            props.SetVector("_MainTex_ST", new Vector4(f.U, f.V, f.X, f.Y));
        }
        renderer.SetPropertyBlock(props);
        if (!spool && renderer.TryCast<LineRenderer>() is { } line)
        {
            line.textureMode = (LineTextureMode)(finish?.Mode ?? 0);
            line.textureScale = new Vector2(finish?.TileX ?? 1, finish?.TileY ?? 1);
        }
    }
}
