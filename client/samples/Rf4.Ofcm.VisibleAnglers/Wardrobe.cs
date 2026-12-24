using RF4.Client.FishingScene;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Rf4.Ofcm.VisibleAnglers;

// Reference native assets in memory. Never instantiate an RF4 behaviour, copy
// a mesh buffer, modify the source prefab or unload an RF4-owned bundle.
internal sealed class Wardrobe : IDisposable
{
    public readonly GameObject Body = Resources.Load<GameObject>("characters/pers_m_1")
        ?? throw new InvalidOperationException("未找到原版钓手。");
    public readonly Font? Font;
    private readonly bool _ownFont;
    private readonly Dictionary<string, GameObject> _assets = new();

    public Wardrobe()
    {
        try
        {
            Font = UnityEngine.Font.CreateDynamicFontFromOSFont("Microsoft YaHei", 42);
            _ownFont = Font;
        }
        catch { /* Dynamic fonts are optional on some Unity runtimes. */ }
        if (Font) return;
        try { Font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); }
        catch { /* A missing font must not suppress the avatar. */ }
    }

    private readonly GearCatalog _catalog = new();
    private readonly Queue<string> _pending = new(Directory.GetFiles(Path.Combine(Application.dataPath, "Data"))
        .Select(f => Path.GetFileName(f)).Where(GearCatalog.AllowedBundle)
        .OrderBy(n => n.StartsWith("rods") || n.StartsWith("reels") ? 0 : n.StartsWith("lures") ? 2 : 1));
    private readonly Dictionary<ulong, Material> _materials = new();
    private Material? _line, _defaultLine;
    private bool _ownLine;
    private readonly Dictionary<ulong, Material?> _wire = new();
    private long _nextMaterial;
    private int _loads;
    public bool Indexed => _pending.Count == 0;

    private static AssetBundle? Open(string name, out bool own)
    {
        var bundle = Resources.FindObjectsOfTypeAll<AssetBundle>().FirstOrDefault(b => b && b.name == name);
        own = !bundle;
        return own ? AssetBundle.LoadFromFile(Path.Combine(Application.dataPath, "Data", name)) : bundle;
    }

    // Index one bundle per frame, then load only matched prefabs, never the whole bundle.
    public void Step()
    {
        _loads = 0;
        if (!_pending.TryDequeue(out var name)) return;
        var bundle = Open(name, out var own);
        if (!bundle) return;
        try
        {
            foreach (var path in bundle!.GetAllAssetNames()) _catalog.Add(name, path);
        }
        finally { if (own) bundle!.Unload(false); }
    }

    public GameObject? Gear(GearKind kind, GearKey key)
    {
        if (key.Empty || !Indexed || _catalog.Find(kind, key) is not { } entry) return null;
        if (_assets.TryGetValue(entry.Asset, out var prefab) && prefab) return prefab;
        if (_loads >= 2) return null;
        _loads++;
        var bundle = Open(entry.Bundle, out var own);
        if (!bundle) return null;
        try
        {
            prefab = bundle!.LoadAsset<GameObject>(entry.Asset);
            if (!prefab) return null;
            if (_assets.Count >= 128) _assets.Remove(_assets.Keys.First());
            _assets[entry.Asset] = prefab;
            return prefab;
        }
        finally { if (own) bundle!.Unload(false); }
    }

    public Material? LineMaterial(ulong id, ulong model)
    {
        if (model != 0 && Indexed)
        {
            if (!_wire.TryGetValue(model, out var wire) && _loads < 2)
            {
                var key = new GearKey(model, 0, 0, 0);
                var path = _catalog.Find(GearKind.Part, key);
                if (path?.Bundle is "leaders" or "lines")
                    wire = Gear(GearKind.Part, key)?.GetComponentInChildren<RF4.Client.Assets.WireLineAsset>(true)?.material;
                if (_wire.Count < 128) _wire[model] = wire;
            }
            if (wire) return wire;
        }
        if (_materials.TryGetValue(id, out var found) && found) return found;
        if (Environment.TickCount64 >= _nextMaterial)
        {
            _nextMaterial = Environment.TickCount64 + 2500;
            foreach (var line in Object.FindObjectsOfType<LineRenderer>())
            {
                if (!line.sharedMaterial || !(line.GetComponentInParent<FishingSet>() ||
                    line.GetComponentInParent<RopeRenderer>() || line.GetComponentInParent<FishingLeaderRenderer>())) continue;
                _materials[TackleReader.MaterialId(line.sharedMaterial)] = line.sharedMaterial;
                if (!_line) _line = line.sharedMaterial;
            }
            if (_materials.TryGetValue(id, out found) && found) return found;
        }
        if (_line) return _line;
        if (!_defaultLine)
        {
            // With empty hands there may be no native line renderer in this scene.
            // Render the received points using the local Unity line shader.
            _defaultLine = Resources.GetBuiltinResource<Material>("Default-Line.mat");
            if (!_defaultLine && Shader.Find("Sprites/Default") is { } shader && shader)
            {
                _defaultLine = new Material(shader);
                _ownLine = true;
            }
        }
        return _defaultLine;
    }

    public static Transform Visual(GameObject source, Transform parent, bool character = false, GearKind? kind = null)
    {
        var root = new GameObject(source.name).transform;
        root.SetParent(parent, false);
        var map = new Dictionary<int, Transform> { [source.transform.GetInstanceID()] = root };
        Transform Copy(Transform t)
        {
            if (map.TryGetValue(t.GetInstanceID(), out var known)) return known;
            var node = new GameObject(t.name).transform;
            node.SetParent(t.parent ? Copy(t.parent) : root, false);
            node.localPosition = t.localPosition;
            node.localRotation = t.localRotation;
            node.localScale = t.localScale;
            map[t.GetInstanceID()] = node;
            return node;
        }

        foreach (var skin in source.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            var part = skin.GetComponent<FisherMesh>();
            if (!skin.sharedMesh || !skin.gameObject.activeSelf || (character && (!part || !part.visibleInThirdPerson)))
                continue;
            var original = skin.bones;
            var remapped = new Transform[original.Length];
            for (int i = 0; i < original.Length; i++)
                if (original[i]) remapped[i] = Copy(original[i]);
            var dst = Copy(skin.transform).gameObject.AddComponent<SkinnedMeshRenderer>();
            dst.sharedMesh = skin.sharedMesh;
            dst.sharedMaterials = skin.sharedMaterials;
            dst.bones = remapped;
            if (skin.rootBone) dst.rootBone = Copy(skin.rootBone);
            dst.localBounds = skin.localBounds;
            dst.updateWhenOffscreen = true;
        }
        if (!character)
        {
            if (kind is GearKind.Rod or GearKind.Reel)
                foreach (var t in source.GetComponentsInChildren<Transform>(true))
                    if (RigNodes.Keep(t.name, kind == GearKind.Reel)) Copy(t);
            foreach (var renderer in source.GetComponentsInChildren<MeshRenderer>(true))
            {
                var filter = renderer.GetComponent<MeshFilter>();
                if (!filter || !filter.sharedMesh || !renderer.gameObject.activeSelf || !renderer.enabled) continue;
                var target = Copy(renderer.transform).gameObject;
                target.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
                target.AddComponent<MeshRenderer>().sharedMaterials = renderer.sharedMaterials;
            }
        }
        return root;
    }

    public void Dispose()
    {
        _assets.Clear();
        if (_ownLine && _defaultLine) Object.Destroy(_defaultLine);
        if (Font && _ownFont) Object.Destroy(Font);
    }
}
