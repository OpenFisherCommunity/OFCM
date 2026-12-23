using RF4.Client.Assets;
using Rf4.Ofcm.Api;
using RF4.Client.FishingScene;
using UnityEngine;
using V = System.Numerics.Vector3;
using Q = System.Numerics.Quaternion;
using Object = UnityEngine.Object;

namespace Rf4.Ofcm.VisibleAnglers;

// Follow only the local fisher's active item, his placed fishing sets and their
// own terminal rigs. Remote views never receive any GameAsset or RF4 script.
internal sealed class TackleReader
{
    private readonly List<(Transform Root, GearKind Kind, GearKey Key, string Label)> _parts = new();
    private readonly List<(LineRenderer Line, ulong Model, int Owner)> _lines = new();
    private readonly Dictionary<int, (RigNodes Rig, int Owner)> _nodes = new();
    private readonly Dictionary<int, RigNodes> _cache = new();
    private readonly MaterialPropertyBlock _properties = new();
    private readonly HashSet<int> _seen = new();
    private readonly HashSet<int> _sets = new();
    private long _next;
    private readonly List<FishingSet> _owned = new();
    private int _owner;
    public GearKey Held { get; private set; }
    public GearKey ReelKey { get; private set; }
    public Transform? Grip { get; private set; }
    public Transform? ReelRoot { get; private set; }
    public string Description { get; private set; } = "";
    private long _nextWarning;

    public void Report(IModContext context, Exception error, long now)
    {
        if (now < _nextWarning) return;
        _nextWarning = now + 10000;
        context.Logger.Warn("多人可见 · 部分钓组暂时不可用，保留人物同步。", error.GetBaseException());
    }

    private static GearKey Key(Transform? root, jjpjbijlcgl? config) =>
        GearKey.From(root ? root!.name : null, config?.icjbboidfga, config?.mnaoppceedb, config?.lleaklpfafc);

    // RF4 renames some instances (notably lure hooks) to inventory GUIDs.
    // Resolve the component's own item configuration and mesh, never the GUID.
    private void AddPart(Transform root, GearKind kind, jjpjbijlcgl? config, string type)
    {
        string? mesh = null;
        if (Guid.TryParse(root.name, out _))
        {
            mesh = root.GetComponentInChildren<MeshFilter>()?.sharedMesh?.name ??
                root.GetComponentInChildren<SkinnedMeshRenderer>()?.sharedMesh?.name;
            if (mesh?.EndsWith("_mesh", StringComparison.OrdinalIgnoreCase) == true) mesh = mesh[..^5];
        }
        var key = Key(root, config);
        if (key.Model == 0)
        {
            var candidates = new[] { config?.icjbboidfga, config?.mnaoppceedb, config?.chfafilgifj, mesh }
                .Select(GearKey.Id).Where(v => v != 0).Distinct().Take(3).ToArray();
            key = new GearKey(candidates.ElementAtOrDefault(0), candidates.ElementAtOrDefault(1),
                candidates.ElementAtOrDefault(2), key.Brand);
        }
        var label = Guid.TryParse(root.name, out _)
            ? $"{type}({config?.mnaoppceedb ?? config?.chfafilgifj ?? mesh ?? "?"})" : root.name;
        if (!key.Empty) _parts.Add((root, kind, key, label));
    }

    private static jjpjbijlcgl? ConfigFor(GameAsset asset)
    {
        if (asset.TryCast<RodAsset>()) return asset.GetComponentInParent<Rod>()?.meddlapeebi?.mkoabedhhdi;
        if (asset.TryCast<ReelAsset>()) return asset.GetComponentInParent<Reel>()?.meddlapeebi?.mkoabedhhdi;
        if (asset.TryCast<HookAsset>()) return (asset.GetComponentInParent<Hook>() ??
            asset.GetComponentInChildren<Hook>())?.meddlapeebi?.mkoabedhhdi;
        if (asset.TryCast<BaitAsset>()) return asset.GetComponentInParent<Bait>()?.cpildiogjph?.mkoabedhhdi;
        if (asset.TryCast<LureAsset>()) return asset.GetComponentInParent<LureSimple>()?.eakemhlolaa?.mkoabedhhdi
            ?? asset.GetComponentInParent<LureComplex>()?.eakemhlolaa?.mkoabedhhdi;
        if (asset.TryCast<BobberAsset>()) return asset.GetComponentInParent<Bobber>()?.meddlapeebi?.mkoabedhhdi;
        if (asset.TryCast<SinkerAsset>()) return asset.GetComponentInParent<Sinker>()?.meddlapeebi?.mkoabedhhdi;
        if (asset.TryCast<FeederAsset>()) return asset.GetComponentInParent<Feeder>()?.meddlapeebi?.mkoabedhhdi;
        if (asset.TryCast<BiteAlarmAsset>()) return asset.GetComponentInParent<BiteAlarmSimpleBell>()?.meddlapeebi?.mkoabedhhdi
            ?? asset.GetComponentInParent<BiteAlarmDoubleBell>()?.meddlapeebi?.mkoabedhhdi;
        return null;
    }

    private static V Vec(Vector3 p) => new(p.x, p.y, p.z);
    private static bool Active(Component? c) => c && c!.gameObject.activeInHierarchy;

    public void Refresh(Fisher fisher, FishingSet? set, HandTool? tool, Component? other, long now)
    {
        Component? held = tool ? tool : set ? set : other;
        int owner = held ? held!.GetInstanceID() : 0;
        if (_owner == owner && now < _next) return;
        _owner = owner;
        _next = now + 350;
        _nodes.Clear();
        _parts.Clear();
        _lines.Clear();
        _sets.Clear();
        _owned.Clear();
        _seen.Clear();
        Held = ReelKey = default;
        Grip = ReelRoot = null;
        if (set)
        {
            var rod = set!.GetComponentInChildren<Rod>();
            var reel = set.GetComponentInChildren<Reel>();
            var rodAsset = set.GetComponentInChildren<RodAsset>() ?? rod?.ojpccnjbebl;
            var reelAsset = set.GetComponentInChildren<ReelAsset>() ?? reel?.dmogepcjeph;
            Grip = Active(rodAsset) ? rodAsset!.transform : rod ? rod!.transform : null;
            ReelRoot = Active(reelAsset) ? reelAsset!.transform : reel ? reel!.transform : null;
            var rc = (rod?.meddlapeebi ?? set.pmdobgiinkm)?.mkoabedhhdi;
            Held = Key(Grip, rc);
            if (ReelRoot) ReelKey = Key(ReelRoot, reel?.meddlapeebi?.mkoabedhhdi);
        }
        if (tool)
        {
            Grip = tool!.GetComponentInChildren<HandToolAsset>()?.transform ?? tool.transform;
            Held = Key(Grip, tool.meddlapeebi?.mkoabedhhdi);
        }
        if (Grip) _seen.Add(Grip!.GetInstanceID());
        if (ReelRoot) _seen.Add(ReelRoot!.GetInstanceID());
        if (held && !set) Scan(held!);
        if (set) AddSet(set!, Grip, ReelRoot);
        var placed = fisher.ncjnbngjkmg;
        if (placed != null)
        {
            for (int i = 0; i < Math.Min(placed.Count, 16); i++)
            {
                var owned = placed[i]?.TryCast<FishingSet>();
                if (Active(owned)) AddSet(owned!);
            }
        }
        if (_sets.Count > 0)
        {
            foreach (var fish in Object.FindObjectsOfType<Fish>())
                AddFish(fish);
            foreach (var rig in Object.FindObjectsOfType<Rig>())
            {
                var parent = rig.peajodenegj?.TryCast<FishingSet>() ?? rig.maodcphblpk?.TryCast<FishingSet>();
                if (parent && _sets.Contains(parent!.GetInstanceID())) Scan(rig, parent);
            }
        }
        foreach (var id in _cache.Keys.Where(id => !_nodes.ContainsKey(id)).ToArray()) _cache.Remove(id);
        Description = $"手持 {Grip?.name ?? "-"} · 轮 {ReelRoot?.name ?? "-"} · 配件 {_parts.Count} · 线 {_lines.Count} · " +
            string.Join(",", _parts.Take(24).Select(p => p.Label));
    }

    private void AddFish(Fish fish)
    {
        if (!Active(fish) || _parts.Count >= Tackle.MaxItems) return;
        var set = fish.ajicpeokddo?.TryCast<FishingSet>();
        if (!set || !_sets.Contains(set!.GetInstanceID()))
        {
            // Reject tank fish, bait, previews and fish belonging to unknown sets.
            var model = fish.meddlapeebi;
            if (model == null || !_owned.Any(s => s.moabncmfjej?.Pointer == model.Pointer)) return;
        }
        var visual = fish.fkelgllngpj;
        var asset = fish.GetComponentInChildren<FishAsset>(true) ??
            (visual ? visual.GetComponentInChildren<FishAsset>(true) : null) ??
            fish.pjgknegpjpd?.GetComponentInParent<FishAsset>();
        var t = asset ? asset!.transform : visual ? visual.transform : fish.pjgknegpjpd?.transform;
        if (!t || !_seen.Add(t!.GetInstanceID())) return;
        var skin = t.GetComponentInChildren<SkinnedMeshRenderer>(true);
        var name = t.name;
        var key = GearKey.From(name, skin?.sharedMesh?.name, visual ? visual.name : null);
        if (key.Empty) return;
        _parts.Add((t, GearKind.Fish, key, "上钩鱼(" + (Guid.TryParse(name, out _) ? skin?.sharedMesh?.name : name) + ")"));
    }

    private void AddSet(FishingSet set, Transform? rod = null, Transform? reel = null)
    {
        var owner = set.GetInstanceID();
        if (!_sets.Add(owner)) return;
        _owned.Add(set);
        void Bind(Transform? root, bool isReel)
        {
            if (!Active(root)) return;
            int id = root!.GetInstanceID();
            if (!_cache.TryGetValue(id, out var rig) || rig.Root != root || rig.Bones.Any(t => !t))
                _cache[id] = rig = new RigNodes(root, isReel);
            _nodes[id] = (rig, owner);
        }
        Bind(rod ?? set.GetComponentInChildren<RodAsset>()?.transform, false);
        Bind(reel ?? set.GetComponentInChildren<ReelAsset>()?.transform, true);
        Scan(set, set);
        var connector = set.imdaclihign;
        if (connector)
        {
            Scan(connector, set);
            var rope = connector.hpcdhapdomc;
            if (rope)
            {
                Scan(rope, set);
                if (rope.bdnpimldlpn) Scan(rope.bdnpimldlpn, set);
            }
        }
        if (set.aoppalclnnc) Scan(set.aoppalclnnc, set);
    }

    private void Scan(Component root, FishingSet? source = null)
    {
        if (!Active(root) || !_seen.Add(root.gameObject.GetInstanceID())) return;
        foreach (var asset in root.GetComponentsInChildren<GameAsset>())
        {
            if (asset.TryCast<FishAsset>() || asset.TryCast<FishFamilyAsset>()) continue;
            var t = asset.transform;
            if (_parts.Count >= Tackle.MaxItems || !_seen.Add(t.GetInstanceID())) continue;
            var kind = asset.TryCast<RodAsset>() ? GearKind.Rod : asset.TryCast<ReelAsset>() ? GearKind.Reel :
                asset.TryCast<HandToolAsset>() ? GearKind.Tool : GearKind.Part;
            AddPart(t, kind, ConfigFor(asset), asset.GetIl2CppType().Name);
        }
        // Some assemblies keep the control script after detaching the GameAsset.
        // Use the item's original configuration only when that model was not found.
        foreach (var bell in root.GetComponentsInChildren<BiteAlarmSimpleBell>())
            AddAttachment<BiteAlarmAsset>(bell, bell.meddlapeebi?.mkoabedhhdi);
        foreach (var bell in root.GetComponentsInChildren<BiteAlarmDoubleBell>())
            AddAttachment<BiteAlarmAsset>(bell, bell.meddlapeebi?.mkoabedhhdi);
        foreach (var bait in root.GetComponentsInChildren<Bait>())
            AddAttachment<BaitAsset>(bait, bait.cpildiogjph?.mkoabedhhdi);
        foreach (var hook in root.GetComponentsInChildren<Hook>())
            AddAttachment<HookAsset>(hook, hook.meddlapeebi?.mkoabedhhdi);
        foreach (var bobber in root.GetComponentsInChildren<Bobber>())
            AddAttachment<BobberAsset>(bobber, bobber.meddlapeebi?.mkoabedhhdi);
        foreach (var sinker in root.GetComponentsInChildren<Sinker>())
            AddAttachment<SinkerAsset>(sinker, sinker.meddlapeebi?.mkoabedhhdi);
        foreach (var feeder in root.GetComponentsInChildren<Feeder>())
            AddAttachment<FeederAsset>(feeder, feeder.meddlapeebi?.mkoabedhhdi);
        foreach (var line in root.GetComponentsInChildren<LineRenderer>())
        {
            if (_lines.Count >= Tackle.MaxLines || !_seen.Add(line.GetInstanceID())) continue;
            var leader = line.GetComponentInParent<FishingLeaderRenderer>();
            var rope = line.GetComponentInParent<RopeRenderer>();
            var owner = line.GetComponentInParent<FishingSet>() ?? source;
            var model = leader?.ddedelchfbi?.mkoabedhhdi?.mnaoppceedb ??
                rope?.emhfnafbeon?.mkoabedhhdi?.mnaoppceedb ?? owner?.emhfnafbeon?.mkoabedhhdi?.mnaoppceedb;
            _lines.Add((line, GearKey.Id(model), leader || !owner ? 0 : owner!.GetInstanceID()));
        }
    }

    private void AddAttachment<T>(Component item, jjpjbijlcgl? config) where T : GameAsset
    {
        if (_parts.Count >= Tackle.MaxItems || !Active(item) || item.GetComponentInChildren<T>() ||
            item.GetComponentInParent<T>() || !_seen.Add(item.transform.GetInstanceID())) return;
        AddPart(item.transform, GearKind.Part, config, typeof(T).Name);
    }

    internal static ulong MaterialId(Material? material) =>
        material ? GearKey.Id(material!.name.Replace(" (Instance)", "")) : 0;

    public Tackle? Capture(Vector3 origin)
    {
        if (_parts.Count + _lines.Count + _nodes.Count == 0)
        {
            Appearance = "";
            return null;
        }
        var frames = new List<Flex>();
        var anchors = new List<(RigNodes Rig, int Owner)>();
        void Sample(Transform? t, int slot)
        {
            if (!Active(t) || frames.Count >= Tackle.MaxFrames || !_nodes.TryGetValue(t!.GetInstanceID(), out var pair)) return;
            if (pair.Rig.Sample((byte)slot) is not { } frame) return;
            frames.Add(frame);
            anchors.Add(pair);
        }
        Sample(Grip, 0);
        Sample(ReelRoot, 1);
        var items = new List<Part>(_parts.Count);
        foreach (var (t, kind, key, _) in _parts)
        {
            if (!Active(t)) continue;
            var q = t.rotation;
            var p = new Part(kind, key, Vec(t.position - origin), new Q(q.x, q.y, q.z, q.w), Vec(t.lossyScale));
            if (!p.Valid) continue;
            if (kind is GearKind.Rod or GearKind.Reel) Sample(t, items.Count + 2);
            items.Add(p);
        }
        var strands = new List<Strand>(_lines.Count);
        foreach (var (line, model, owner) in _lines)
        {
            var strand = CaptureLine(line, model, owner, origin, anchors);
            if (strand != null) strands.Add(strand);
        }
        Appearance = $"竿轮骨骼 {frames.Sum(f => f.Nodes.Length)} · 彩线 {(frames.Any(f => f.Spool is { } s && LineFinish.Rainbow(s)) ? "是" : "否")}";
        return new Tackle(items.ToArray(), strands.ToArray(), frames.ToArray());
    }

    public string Appearance { get; private set; } = "";

    internal Strand? CaptureLine(LineRenderer line, ulong model, int owner, Vector3 origin,
        List<(RigNodes Rig, int Owner)> anchors)
    {
        if (!Active(line) || !line.enabled) return null;
        var n = line.positionCount;
        if (n < 2) return null;
        var points = new V[Math.Min(n, 24)];
        var pins = new ushort[points.Length];
        var world = line.useWorldSpace;
        var matrix = line.transform.localToWorldMatrix;
        for (int i = 0; i < points.Length; i++)
        {
            var point = line.GetPosition((int)((long)i * (n - 1) / (points.Length - 1)));
            var pos = world ? point : matrix.MultiplyPoint3x4(point);
            points[i] = Vec(pos - origin);
            if (owner == 0) continue;
            var best = float.PositiveInfinity;
            for (int k = 0; k < anchors.Count; k++)
            {
                var pair = anchors[k];
                if (pair.Owner != owner) continue;
                int node = pair.Rig.Nearest(pos, ref best);
                if (node < 0) continue;
                var relative = Vec(pair.Rig.At(node).InverseTransformPoint(pos));
                if (relative.LengthSquared() > 1) continue;
                pins[i] = (ushort)(((k + 1) << 8) | node);
                points[i] = relative;
            }
        }
        var finish = LineFinish.Read(line, _properties);
        var strand = new Strand(finish?.Material ?? 0, model, Math.Clamp(line.startWidth, .0002f, .05f),
            LineFinish.Pack(line.startColor), points, pins.Any(x => x != 0) ? pins : null,
            finish, LineFinish.Pack(line.endColor));
        return strand.Valid ? strand : null;
    }
}
