using System.Numerics;

namespace Rf4.Ofcm.VisibleAnglers;

// Stable identifiers for local model lookup. Zero means absent. The wire never
// supplies a filename, bundle, model data or an inventory instance identifier.
internal readonly record struct GearKey(ulong Model, ulong Config, ulong Alternate, ulong Brand)
{
    public bool Empty => Model == 0 && Config == 0 && Alternate == 0;

    public static ulong Id(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return 0;
        var key = value.Trim().Replace('\\', '/').ToLowerInvariant();
        key = key[(key.LastIndexOf('/') + 1)..];
        if (key.EndsWith("(clone)", StringComparison.Ordinal)) key = key[..^7].TrimEnd();
        if (key.EndsWith(".prefab", StringComparison.Ordinal)) key = key[..^7];
        if (key is "" or "." or ".." || Guid.TryParse(key, out _)) return 0;
        return BitConverter.ToUInt64(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(key)));
    }

    public static GearKey From(string? model, string? config = null, string? alternate = null, string? brand = null) =>
        new(Id(model), Id(config), Id(alternate), Id(brand));

    public void Write(BinaryWriter writer)
    {
        writer.Write(Model);
        writer.Write(Config);
        writer.Write(Alternate);
        writer.Write(Brand);
    }

    public static GearKey Read(BinaryReader reader) =>
        new(reader.ReadUInt64(), reader.ReadUInt64(), reader.ReadUInt64(), reader.ReadUInt64());
}

internal enum GearKind { Rod, Reel, Tool, Part, Fish }

internal readonly record struct GearPath(string Bundle, string Asset);

// Index only stock RF4 asset families. A duplicate name must match the brand.
internal sealed class GearCatalog
{
    private readonly Dictionary<(GearKind, ulong), List<(ulong Brand, GearPath Path)>> _items = new();

    public static bool AllowedBundle(string name) =>
        name is "fishes" or "rods" or "reels" or "props" or "baits" or "bobbers" or "feeders" or "hooks"
            or "leaders" or "lines" or "lures" or "rod_rings" or "sbirolino" or "sinkers"
        || name.StartsWith("rods_") || name.StartsWith("reels_") || name.StartsWith("lures_");

    public void Add(string bundle, string path)
    {
        if (!path.EndsWith(".prefab", StringComparison.Ordinal) || path.Contains("..")) return;
        GearKind kind;
        if ((bundle == "rods" || bundle.StartsWith("rods_")) && path.StartsWith("assets/gfx/rods/")) kind = GearKind.Rod;
        else if ((bundle == "reels" || bundle.StartsWith("reels_")) && path.StartsWith("assets/gfx/reels/")
            && !path.StartsWith("assets/gfx/reels/spools/")) kind = GearKind.Reel;
        else if (bundle == "props" && path.StartsWith("assets/gfx/craft_tools/")) kind = GearKind.Tool;
        else if (bundle == "fishes" && path.StartsWith("assets/gfx/fish/") &&
            (path.Contains("/prefab/") || path.Contains("/prefabs/"))) kind = GearKind.Fish;
        else if (AllowedBundle(bundle) && path.StartsWith("assets/gfx/") &&
            path.Split('/')[2] is "reels" or "rod_rings" or "hooks" or "baits" or "lures" or "feeders" or "feed"
                or "sinkers" or "bite_alarms" or "sbirolino" or "lines" or "leaders" or "bobbers" or "beads"
                or "pva" or "accessories" or "slingshots" or "cobras" or "rod_pods" or "misc" or "food") kind = GearKind.Part;
        else return;
        var id = GearKey.Id(path);
        if (id == 0) return;
        var brand = GearKey.Id(path.Split('/')[3]);
        if (!_items.TryGetValue((kind, id), out var entries)) _items[(kind, id)] = entries = new();
        entries.Add((brand, new GearPath(bundle, path)));
    }

    public GearPath? Find(GearKind kind, GearKey key)
    {
        foreach (var id in new[] { key.Model, key.Config, key.Alternate })
        {
            if (id == 0 || !_items.TryGetValue((kind, id), out var entries)) continue;
            if (entries.Count == 1) return entries[0].Path;
            GearPath? match = null;
            foreach (var entry in entries)
            {
                if (entry.Brand != key.Brand) continue;
                if (match != null) return null;
                match = entry.Path;
            }
            return match;
        }
        return null;
    }
}

internal readonly record struct Part(GearKind Kind, GearKey Key, Vector3 Offset, Quaternion Rotation, Vector3 Scale)
{
    public bool Valid => Kind <= GearKind.Fish && !Key.Empty && Offset.LengthSquared() < 1024 * 1024 &&
        Rotation.LengthSquared() is > .98f and < 1.02f && Scale.LengthSquared() is > 0 and < 100;
}

// A single snapshot contains both the guide poses and the line passing through them.
// Slot 0 is the held rod, 1 the held reel and 2+i refers to Items[i].
internal readonly record struct Finish(ulong Material, ulong Texture, uint Tint, float U, float V, float X, float Y,
    byte Mode = 0, float TileX = 1, float TileY = 1)
{
    public bool Valid => Math.Abs(U) <= 65536 && Math.Abs(V) <= 65536 &&
        Math.Abs(X) <= 65536 && Math.Abs(Y) <= 65536 && Mode <= 4 &&
        Math.Abs(TileX) <= 65536 && Math.Abs(TileY) <= 65536;
    public void Write(BinaryWriter w)
    {
        w.Write(Material); w.Write(Texture); w.Write(Tint);
        w.Write(U); w.Write(V); w.Write(X); w.Write(Y); w.Write(Mode); w.Write(TileX); w.Write(TileY);
    }
    public static Finish Read(BinaryReader r) => new(r.ReadUInt64(), r.ReadUInt64(), r.ReadUInt32(),
        r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadByte(), r.ReadSingle(), r.ReadSingle());
}

internal sealed record Flex(byte Slot, ulong Layout, Joint[] Nodes, Finish? Spool = null)
{
    public const int MaxNodes = 64;
    public bool Valid(Part[] items)
    {
        if (Slot >= 2 && (Slot - 2 >= items.Length || items[Slot - 2].Kind is not (GearKind.Rod or GearKind.Reel)))
            return false;
        if (Spool is { } s && (!s.Valid || Slot == 0 || Slot >= 2 && items[Slot - 2].Kind != GearKind.Reel)) return false;
        if (Layout == 0 || Nodes.Length > MaxNodes || Nodes.Length == 0 && !Spool.HasValue) return false;
        for (int i = 0; i < Nodes.Length; i++)
            if (Nodes[i].Index != i || !Nodes[i].Valid) return false;
        return true;
    }
}

internal sealed record Strand(ulong Material, ulong Model, float Width, uint Color, Vector3[] Points,
    ushort[]? Anchors = null, Finish? Surface = null, uint? EndColor = null)
{
    // Zero is an unbound point relative to the player. For a bound point the
    // high byte is the one-based frame and the low byte the one-based joint (0 = root).
    public bool Valid => Width is > 0 and <= .05f && Points.Length is >= 2 and <= 24 &&
        Points.All(v => v.LengthSquared() < 1024 * 1024) && (Surface?.Valid ?? true) &&
        (Anchors == null || Anchors.Length == Points.Length);
    public bool CheckAnchors(Flex[] frames)
    {
        if (Anchors == null) return true;
        for (int i = 0; i < Anchors.Length; i++)
        {
            var a = Anchors[i];
            if (a == 0) continue;
            int frame = (a >> 8) - 1;
            if (frame < 0 || frame >= frames.Length || (a & 255) > frames[frame].Nodes.Length ||
                Points[i].LengthSquared() > 1) return false;
        }
        return true;
    }
}

internal readonly record struct Beam(Vector3 Offset, Quaternion Rotation, float Range, float Angle,
    float Intensity, uint Color)
{
    public bool Valid => Offset.LengthSquared() <= 16 && Rotation.LengthSquared() is > .98f and < 1.02f &&
        Range is > 0 and <= 120 && Angle is >= 1 and <= 150 && Intensity is > 0 and <= 20;

    public void Write(BinaryWriter w)
    {
        w.Write(Offset.X); w.Write(Offset.Y); w.Write(Offset.Z);
        w.Write(Rotation.X); w.Write(Rotation.Y); w.Write(Rotation.Z); w.Write(Rotation.W);
        w.Write(Range); w.Write(Angle); w.Write(Intensity); w.Write(Color);
    }

    public static Beam Read(BinaryReader r) => new(new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()),
        new Quaternion(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle()),
        r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadUInt32());
}

// Short, bounded snapshots. Only model identifiers, placement and line paths
// cross the network. No prefab bytes, executable types or inventory GUIDs.
internal sealed record Tackle(Part[] Items, Strand[] Lines, Flex[]? Bindings = null)
{
    public const int MaxItems = 64, MaxLines = 16, MaxFrames = 8;
    public Flex[] Frames => Bindings ?? Array.Empty<Flex>();
    public bool Valid => Items.Length <= MaxItems && Lines.Length <= MaxLines &&
        Items.All(p => p.Valid) && Frames.Length <= MaxFrames && Frames.All(f => f.Valid(Items)) &&
        Frames.Select(f => f.Slot).Distinct().Count() == Frames.Length &&
        Lines.All(l => l.Valid && l.CheckAnchors(Frames));

    private static void Vec(BinaryWriter w, Vector3 p) { w.Write(p.X); w.Write(p.Y); w.Write(p.Z); }
    private static Vector3 Vec(BinaryReader r) => new(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());

    public void Write(BinaryWriter w)
    {
        w.Write((byte)Items.Length);
        w.Write((byte)Lines.Length);
        w.Write((byte)Frames.Length);
        foreach (var p in Items)
        {
            w.Write((byte)p.Kind);
            p.Key.Write(w);
            Vec(w, p.Offset);
            var q = p.Rotation;
            w.Write(q.X); w.Write(q.Y); w.Write(q.Z); w.Write(q.W);
            Vec(w, p.Scale);
        }
        foreach (var l in Lines)
        {
            w.Write(l.Material); w.Write(l.Model); w.Write(l.Width); w.Write(l.Color);
            w.Write((byte)l.Points.Length);
            foreach (var point in l.Points) Vec(w, point);
            w.Write(l.EndColor ?? l.Color);
            w.Write(l.Surface.HasValue);
            l.Surface?.Write(w);
            w.Write(l.Anchors != null);
            if (l.Anchors != null) foreach (var anchor in l.Anchors) w.Write(anchor);
        }
        foreach (var f in Frames)
        {
            w.Write(f.Slot); w.Write(f.Layout); w.Write((byte)f.Nodes.Length);
            foreach (var node in f.Nodes) node.Write(w);
            w.Write(f.Spool.HasValue);
            f.Spool?.Write(w);
        }
    }

    public static Tackle? Read(BinaryReader r)
    {
        static bool Flag(BinaryReader reader) => reader.ReadByte() switch
        {
            0 => false, 1 => true, _ => throw new InvalidDataException()
        };
        int count = r.ReadByte(), lines = r.ReadByte(), frames = r.ReadByte();
        if (count > MaxItems || lines > MaxLines || frames > MaxFrames) throw new InvalidDataException();
        if (count + lines + frames == 0) return null;
        var items = new Part[count];
        var strands = new Strand[lines];
        for (int i = 0; i < count; i++)
        {
            var kind = (GearKind)r.ReadByte();
            var key = GearKey.Read(r);
            var offset = Vec(r);
            var rotation = new Quaternion(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            items[i] = new Part(kind, key, offset, rotation, Vec(r));
        }
        for (int i = 0; i < lines; i++)
        {
            var material = r.ReadUInt64();
            var model = r.ReadUInt64();
            var width = r.ReadSingle();
            var color = r.ReadUInt32();
            int size = r.ReadByte();
            if (size is < 2 or > 24) throw new InvalidDataException();
            var points = new Vector3[size];
            for (int j = 0; j < size; j++) points[j] = Vec(r);
            var end = r.ReadUInt32();
            Finish? surface = Flag(r) ? Finish.Read(r) : null;
            var anchors = Flag(r) ? new ushort[size] : null;
            if (anchors != null) for (int j = 0; j < size; j++) anchors[j] = r.ReadUInt16();
            strands[i] = new Strand(material, model, width, color, points, anchors, surface, end);
        }
        var bindings = new Flex[frames];
        for (int i = 0; i < frames; i++)
        {
            var slot = r.ReadByte();
            var layout = r.ReadUInt64();
            int n = r.ReadByte();
            if (n > Flex.MaxNodes) throw new InvalidDataException();
            var nodes = new Joint[n];
            for (int j = 0; j < n; j++) nodes[j] = Joint.Read(r);
            bindings[i] = new Flex(slot, layout, nodes, Flag(r) ? Finish.Read(r) : null);
        }
        return new Tackle(items, strands, bindings);
    }
}
