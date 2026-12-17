using CrestOldRF4;
using Rf4.Ofcm.Core;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Rf4.Ofcm.BepInEx;

internal sealed partial class IslandWorld
{
    private Vector3 WaterCentre => new((float)Bounds.X, 0, (float)Bounds.Z);

    private static Color Tint(WaterOptics.Rgb value) => new(value.Red, value.Green, value.Blue, 1f);

    private void BindOceanOptics(Transform system, WaterOptics spec)
    {
        var ocean = system.GetComponent<OceanRenderer>();
        var modern = system.GetComponent<Crest.OceanRenderer>();
        var original = ocean ? ocean.OceanMaterial : modern?.OceanMaterial;
        if (!original) throw new InvalidDataException("缺少原生水面材质");
        var visit = new Material(original!) { name = "OFCM visit water" };
        // Both renderers read OceanMaterial for new chunks. Cover existing
        // tiles too, without mutating the original asset or other renderers.
        void ReplaceTiles(Material from, Material to)
        {
            if (!system) return;
            foreach (var renderer in system.GetComponentsInChildren<Renderer>(true))
                if (renderer && renderer.sharedMaterial == from) renderer.sharedMaterial = to;
        }
        _undo.Add(() =>
        {
            if (ocean && ocean.OceanMaterial == visit) ocean.OceanMaterial = original!;
            if (modern && modern!.OceanMaterial == visit) modern.OceanMaterial = original!;
            ReplaceTiles(visit, original!);
            if (visit) Object.Destroy(visit);
        });
        visit.SetColor("_Diffuse", Tint(spec.Deep));
        visit.SetColor("_DiffuseGrazing", Tint(spec.Grazing));
        visit.SetColor("_SubSurfaceColour", Tint(spec.Scatter));
        visit.SetVector("_DepthFogDensity", Tint(spec.Attenuation));
        visit.SetFloat("_SubSurfaceBase", spec.Subsurface);
        visit.SetFloat("_SubSurfaceSun", spec.SunScatter);
        visit.SetFloat("_SubSurfaceSunFallOff", spec.SunFalloff);
        visit.SetFloat("_FresnelPower", spec.Fresnel);
        visit.SetFloat("_Roughness", spec.Roughness);
        if (ocean) ocean.OceanMaterial = visit;
        else modern!.OceanMaterial = visit;
        ReplaceTiles(original!, visit);
        _log($"Water optics: {visit.shader.name}, diffuse={visit.GetColor("_Diffuse")}, base={spec.Subsurface}.");
    }

    // WaterBounds controls reflections. Splash, the boat and tackle also
    // depend on a separate trigger which can be smaller than the new chart.
    private void BindWaterTrigger(Transform system, WaterDepthGrid? grid)
    {
        var trigger = system.GetComponent<BoxCollider>();
        if (!trigger || !trigger.isTrigger) throw new InvalidDataException("缺少入水触发区：" + system.name);
        var centre = trigger.center;
        var size = trigger.size;
        _undo.Add(() =>
        {
            if (!trigger) return;
            trigger.center = centre;
            trigger.size = size;
        });
        var depth = Mathf.Max(50, (float)(grid?.MaximumDepth ?? 0) + 2);
        trigger.center = system.InverseTransformPoint(WaterCentre - Vector3.up * (.5f * depth));
        var scale = system.lossyScale;
        trigger.size = new Vector3((float)Bounds.Width / Mathf.Abs(scale.x), depth / Mathf.Abs(scale.y),
            (float)Bounds.Height / Mathf.Abs(scale.z));
    }

    // Surface visibility is separate from travel, depth and splash bounds.
    // A camera at the perimeter must see water out to its far plane, even
    // when there is no more terrain behind it.
    private float Horizon => _view ? _view!.farClipPlane : 1200f;

    private float SurfaceWidth => (float)Bounds.Width + 2 * Horizon;
    private float SurfaceHeight => (float)Bounds.Height + 2 * Horizon;

    // The low-water-quality mesh is a statically batched polygon following
    // the host bank. Give Water2 a plain horizon quad, keeping its renderer,
    // reflection/interaction materials and quality selection under RF4.
    private void BindSimpleSurface(Transform system, WaterOptics? optics)
    {
        var source = system.GetComponentsInChildren<MeshRenderer>(true).FirstOrDefault(r =>
            r && r.sharedMaterial && r.sharedMaterial.shader.name == "RF4/Water2/WaterBRDF");
        if (!source) throw new InvalidDataException("缺少原生 Water2 材质");
        var old = source!.gameObject;
        // Water2 can start after the trip begins. Its material setup walks
        // active renderers and tracks runtime instances for reflections. Keep
        // the original mesh discoverable for a later return to the shore.
        bool hidden = source.forceRenderingOff;
        var node = new GameObject("OFCM Water2");
        node.SetActive(false);
        var mesh = new Mesh { name = "OFCM water extent" };
        _undo.Add(() =>
        {
            if (node) { node.SetActive(false); Object.Destroy(node); }
            if (mesh) Object.Destroy(mesh);
            if (source) source.forceRenderingOff = hidden;
        });
        node.layer = old.layer;
        node.transform.SetParent(system, false);
        node.transform.position = WaterCentre;
        node.transform.rotation = Quaternion.identity;
        var scale = node.transform.lossyScale;
        float x = SurfaceWidth / (2 * Mathf.Abs(scale.x));
        float z = SurfaceHeight / (2 * Mathf.Abs(scale.z));
        mesh.vertices = new Vector3[] { new(-x, 0, -z), new(-x, 0, z), new(x, 0, z), new(x, 0, -z) };
        mesh.uv = new Vector2[] { new(0, 0), new(0, 1), new(1, 1), new(1, 0) };
        mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
        mesh.RecalculateNormals();
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        node.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = node.AddComponent<MeshRenderer>();
        renderer.sharedMaterials = source.sharedMaterials;
        if (optics != null)
        {
            // Water2 owns its materials and registers them for reflections.
            // Only override the visit quad, never the source mesh or its shader.
            var block = new MaterialPropertyBlock();
            block.SetColor("_WaterColor", Tint(optics.Deep));
            renderer.SetPropertyBlock(block);
        }
        renderer.shadowCastingMode = source.shadowCastingMode;
        renderer.receiveShadows = source.receiveShadows;
        source.forceRenderingOff = true;
        node.SetActive(true);
    }

    // The baked depth input in 25034 is sampled as a post-processed
    // elevation (not metres). Use the client's own curve. Lookups at 1 cm
    // precision keep interop calls out of the per-pixel loop.
    private Texture2D CreateDepthTexture(OceanDepthCache cache, WaterDepthGrid grid)
    {
        int n = Mathf.Clamp(cache._resolution, 256, 1024);
        var curve = cache.depthPostProcess;
        if (!cache.postProcess || curve == null || curve.length == 0)
            throw new InvalidDataException("当前水面不支持深度转换");
        var min = Math.Clamp((int)Math.Floor(curve.keys[0].time * 100), -32768, 32767);
        var max = Math.Clamp((int)Math.Ceiling(curve.keys[curve.length - 1].time * 100), min, 32767);
        var lut = new float[max - min + 1];
        for (int i = min; i <= max; i++) lut[i - min] = curve.Evaluate(i * .01f);
        var field = new float[n * n];
        for (int y = 0; y < n; y++)
        {
            double z = Bounds.Z + ((y + .5) / n - .5) * Bounds.Height;
            for (int x = 0; x < n; x++)
            {
                double wx = Bounds.X + ((x + .5) / n - .5) * Bounds.Width;
                int h = (int)Math.Round(-100 * grid.Depth(wx, z));
                field[y * n + x] = lut[Math.Clamp(h, min, max) - min];
            }
        }
        var bytes = new byte[field.Length * sizeof(float)];
        Buffer.BlockCopy(field, 0, bytes, 0, bytes.Length);
        var texture = new Texture2D(n, n, (TextureFormat)18, false, true); // linear RFloat
        _undo.Add(() => { if (texture) Object.Destroy(texture); });
        texture.name = "OFCM seafloor";
        texture.wrapMode = (TextureWrapMode)1;
        texture.LoadRawTextureData(bytes);
        texture.Apply(false, true);
        return texture;
    }

    // Unity doesn't see references held only by a .NET restore callback.
    // Keep displaced assets alive through UnloadUnusedAssets until rebound.
    private void KeepForReturn(Texture? asset)
    {
        const HideFlags keep = (HideFlags)32; // DontUnloadUnusedAsset; enum constants stripped in 25034.
        if (!asset || (asset!.hideFlags & keep) != 0) return;
        asset.hideFlags |= keep;
        _undo.Add(() => { if (asset) asset.hideFlags &= ~keep; });
    }

    private void BindSeaFloor(Transform system, WaterDepthGrid grid)
    {
        var cache = system.GetComponentInChildren<OceanDepthCache>(true);
        if (!cache) throw new InvalidDataException("缺少原生水深输入");
        var texture = CreateDepthTexture(cache, grid);
        var saved = cache.SavedCache;
        KeepForReturn(saved);
        var anchor = cache.transform;
        var position = anchor.position;
        var scale = anchor.localScale;
        _undo.Add(() =>
        {
            if (!cache) return;
            cache._savedCache = saved;
            anchor.position = position;
            anchor.localScale = scale;
            // Crest can start for the first time during a low -> high
            // change, after the initial bind. Release its late-created
            // draw material before destroying this visit's depth texture.
            var late = cache._drawCacheQuad;
            if (late)
            {
                var registration = late.GetComponent<RegisterSeaFloorDepthInput>();
                var output = late.GetComponent<Renderer>().sharedMaterial;
                if (output && output.mainTexture?.Pointer == texture.Pointer) output.mainTexture = saved;
                var draw = registration ? registration._material : null;
                if (draw && draw!.mainTexture?.Pointer == texture.Pointer) draw.mainTexture = saved;
            }
        });
        cache._savedCache = texture;
        anchor.position = WaterCentre;
        var stretch = anchor.parent.lossyScale;
        anchor.localScale = new Vector3((float)Bounds.Width / Mathf.Abs(stretch.x), scale.y,
            (float)Bounds.Height / Mathf.Abs(stretch.z));

        // Already started: update both the draw input and the renderer.
        // If quality is set to Water2, Crest will read SavedCache on Start.
        var quad = cache._drawCacheQuad;
        if (quad)
        {
            var input = quad.GetComponent<RegisterSeaFloorDepthInput>();
            var material = quad.GetComponent<Renderer>().sharedMaterial;
            foreach (var m in new[] { material, input ? input._material : null })
            {
                if (!m || m!.mainTexture?.Pointer == texture.Pointer) continue;
                var orig = m.mainTexture;
                KeepForReturn(orig);
                _undo.Add(() => { if (m) m.mainTexture = orig; });
                m.mainTexture = texture;
            }
        }
        _log($"Water depth: {grid.Width}x{grid.Height}, cache={texture.width}, max={grid.MaximumDepth:F2} m.");
    }
}
