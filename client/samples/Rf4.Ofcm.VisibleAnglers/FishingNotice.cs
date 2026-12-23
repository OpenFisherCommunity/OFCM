namespace Rf4.Ofcm.VisibleAnglers;

internal enum FishingKind : byte { Hook = 1, Land, Escape, Line, Leader, Rod, Reel, Component, Teeth, Drag, Cut }

// Retain the OVA7 layout to read 0.5.1 peers. Hook and Land belong exclusively
// to native chat now. Never originate, replay or display those legacy notices.
internal readonly record struct FishingNotice(uint Number, int Actor, FishingKind Kind, int Grams = 0, ulong Species = 0)
{
    internal bool Valid => Number > 0 && Actor > 0 && Kind is >= FishingKind.Hook and <= FishingKind.Cut &&
        (Kind == FishingKind.Land ? Grams is > 0 and <= 20_000_000 : Grams == 0 && Species == 0);

    internal string Text => "〔同图〕" + (Kind switch
    {
        FishingKind.Escape => "鱼脱钩了", FishingKind.Line => "断主线了", FishingKind.Leader => "断子线了",
        FishingKind.Rod => "断竿了", FishingKind.Reel => "渔线轮超载", FishingKind.Component => "钓组组件断裂",
        FishingKind.Teeth => "鱼咬断了钓组", FishingKind.Drag => "泄力异常跑鱼", FishingKind.Cut => "剪线跑鱼",
        _ => throw new InvalidDataException()
    });

    internal static bool Ordered(FishingNotice[]? items)
    {
        if (items == null) return true;
        if (items.Length is < 1 or > 4) return false;
        uint last = 0;
        foreach (var item in items)
        {
            if (!item.Valid || item.Number <= last || item.Actor != items[0].Actor) return false;
            last = item.Number;
        }
        return true;
    }

    internal static void Write(BinaryWriter w, FishingNotice[]? items)
    {
        w.Write((byte)(items?.Length ?? 0));
        if (items == null) return;
        foreach (var n in items)
        {
            w.Write(n.Number); w.Write(n.Actor); w.Write((byte)n.Kind); w.Write(n.Grams); w.Write(n.Species);
        }
    }

    internal static FishingNotice[]? Read(BinaryReader r)
    {
        int count = r.ReadByte();
        if (count == 0) return null;
        if (count > 4) throw new InvalidDataException();
        var items = new FishingNotice[count];
        for (int i = 0; i < count; i++)
            items[i] = new(r.ReadUInt32(), r.ReadInt32(), (FishingKind)r.ReadByte(), r.ReadInt32(), r.ReadUInt64());
        if (!Ordered(items)) throw new InvalidDataException();
        return items;
    }

    internal static FishingKind? Loss(int kind, string? key1)
    {
        if (kind != 3) return kind switch
        {
            7 => FishingKind.Escape, 6 => FishingKind.Line, 30 => FishingKind.Leader,
            5 => FishingKind.Rod, 4 => FishingKind.Reel, 10 => FishingKind.Component, _ => null
        };
        if (key1 is not { Length: > 4 and <= 256 } || !key1.EndsWith(')') ||
            !(key1.StartsWith("你的 ", StringComparison.Ordinal) && key1.Contains("，跑掉了，") ||
              key1.StartsWith("Fish lost: ", StringComparison.Ordinal) ||
              key1.StartsWith("Ушла рыба: ", StringComparison.Ordinal))) return null;
        int p = key1.LastIndexOf(" (", StringComparison.Ordinal);
        if (p < 1) return null;
        return key1[(p + 2)..^1] switch
        {
            "脱钩离开" or "unhooked" or "сход с крючка" => FishingKind.Escape,
            "断主线" or "main line broke" or "обрыв основной лески" => FishingKind.Line,
            "断子线" or "leader broke" or "обрыв поводка" => FishingKind.Leader,
            "断竿" or "rod broke" or "поломка удилища" => FishingKind.Rod,
            "渔线轮超载" or "reel overload" or "перегрузка катушки" => FishingKind.Reel,
            "钓组组件断裂" or "rig component broke" or "поломка компонента снасти" => FishingKind.Component,
            "牙齿咬断钓组" or "fish bit through the rig" or "рыба перекусила снасть" => FishingKind.Teeth,
            "泄力失效" or "泄力打滑" or "drag failed" or "drag slipped" or "отказ фрикциона" or "проскальзывание фрикциона" => FishingKind.Drag,
            "剪线跑鱼" or "line cut" or "леска обрезана" => FishingKind.Cut,
            _ => null
        };
    }
}

internal sealed class FishingFeed
{
    private readonly List<(long Until, FishingNotice Event)> _out = new();
    private readonly List<(long Due, FishingNotice Event)> _pending = new();
    private readonly Dictionary<Guid, (uint Number, long Seen)> _seen = new();
    private readonly Queue<(int Actor, long Time)> _rate = new();
    private uint _number;
    private FishingNotice[]? _snapshot;
    private long _nextClean;
    internal int Sent { get; private set; }
    internal int Shown { get; private set; }

    private void Add(int actor, FishingKind kind, long now)
    {
        var item = new FishingNotice(++_number, actor, kind);
        if (!item.Valid || item.Kind is FishingKind.Hook or FishingKind.Land) return;
        if (_out.Count > 0 && _out[0].Event.Actor != actor) _out.Clear();
        if (_out.Count == 4) _out.RemoveAt(0);
        _out.Add((now + 1400, item));
        Sent++;
        _snapshot = null;
    }

    internal FishingNotice[]? Current(long now)
    {
        while (_out.Count > 0 && now >= _out[0].Until) { _out.RemoveAt(0); _snapshot = null; }
        return _out.Count == 0 ? null : _snapshot ??= _out.Select(x => x.Event).ToArray();
    }

    internal void Native(int self, int actor, int kind, string? key1, long now)
    {
        if (self > 0 && actor == self && FishingNotice.Loss(kind, key1) is { } loss)
            Add(self, loss, now);
    }

    internal void Receive(Guid peer, FishingNotice[]? items, int self, long now)
    {
        if (items == null || self <= 0 || !FishingNotice.Ordered(items)) return;
        if (!_seen.TryGetValue(peer, out var last) && _seen.Count >= 128) return;
        foreach (var n in items)
        {
            if (n.Number <= last.Number || n.Actor == self) continue;
            _seen[peer] = last = (n.Number, now);
            if (n.Kind is FishingKind.Hook or FishingKind.Land) continue;
            while (_rate.Count > 0 && now - _rate.Peek().Time >= 3000) _rate.Dequeue();
            if (_rate.Count >= 12 || _rate.Count(x => x.Actor == n.Actor) >= 4 || _pending.Count >= 24) continue;
            _rate.Enqueue((n.Actor, now));
            _pending.Add((now, n));
        }
    }

    internal void Flush(long now, Action<FishingNotice> show)
    {
        if (now >= _nextClean)
        {
            _nextClean = now + 2000;
            foreach (var id in _seen.Where(x => now - x.Value.Seen >= 30000).Select(x => x.Key).ToArray()) _seen.Remove(id);
        }
        for (int i = 0; i < _pending.Count;)
        {
            var (due, n) = _pending[i];
            if (due > now) { i++; continue; }
            _pending.RemoveAt(i);
            if (now - due > 4500) continue;
            show(n);
            Shown++;
        }
    }
}
