using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace Rf4.Ofcm.VisibleAnglers;

// No server, elected leader or invitation. Each process joins the same link-local
// multicast group. The scope is a routing hint, not a credential or proof of identity.
internal sealed class Room : IDisposable
{
    private static readonly IPAddress Group = IPAddress.Parse("239.255.42.74");
    private const int Magic = 0x3741564F; // OVA7
    private readonly Socket _socket = new(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
    private readonly Guid _id = Guid.NewGuid();
    private readonly IPEndPoint _destination;
    private readonly List<(IPAddress Nic, ulong Scope)> _links = new();
    private readonly Dictionary<Guid, Peer> _peers = new();
    private readonly List<Guid> _expired = new();
    private readonly Dictionary<Guid, long> _departed = new();
    private readonly byte[] _buffer = new byte[1200];
    private long _sequence, _nextSend;
    private Pose? _last;
    private readonly string _scene;
    public IReadOnlyDictionary<Guid, Peer> Peers => _peers;
    internal sealed record Peer(long Seq, long Seen, Pose Pose);

    internal static bool CanProbe(bool privateLaunch, bool? privateSession) =>
        privateLaunch && privateSession != false;

    internal static bool Local(IPAddress ip)
    {
        var a = ip.GetAddressBytes();
        return a.Length == 4 && (a[0] is 10 or 127 || a[0] == 192 && a[1] == 168 ||
            a[0] == 172 && a[1] is >= 16 and <= 31 || a[0] == 100 && a[1] is >= 64 and <= 127);
    }

    // Resolve once off the Unity thread. A local simulator can be reached by
    // other PCs via its adapter address, even if its own player uses loopback.
    public static (IPAddress Server, IPAddress[] Links) Discover()
    {
        var server = ResolveServer(suffix => Dns.GetHostAddresses($"api.rf4game.{suffix}"));
        var links = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.SupportsMulticast)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Where(u => Local(u.Address) && !IPAddress.IsLoopback(u.Address) &&
                (IPAddress.IsLoopback(server) || u.Address.Equals(server) ||
                 server.GetAddressBytes().Zip(u.Address.GetAddressBytes(), (a,b) => a ^ b)
                    .Zip(u.IPv4Mask.GetAddressBytes(), (delta, mask) => (delta & mask) == 0).All(ok => ok)))
            .Select(u => u.Address).Distinct().ToList();
        links.Add(IPAddress.Loopback);
        return (server, links.ToArray());
    }

    // OFCM exposes a diagnostic session label, not a reliable server address.
    // Require every regional API mapping to agree before sending any player data.
    internal static IPAddress ResolveServer(Func<string, IPAddress[]> lookup)
    {
        IPAddress? server = null;
        foreach (var suffix in new[] { "ru", "com" })
        {
            var addresses = lookup(suffix).Distinct().ToArray();
            if (addresses.Length != 1 || !Local(addresses[0]) || server != null && !server.Equals(addresses[0]))
                throw new InvalidOperationException("请检查两个 RF4 API 域名是否指向同一台局域网模拟器。");
            server = addresses[0];
        }
        return server!;
    }

    internal Room(string scene, IPAddress server, IEnumerable<IPAddress> links, int port = 42741)
    {
        _scene = scene;
        _destination = new IPEndPoint(Group, port);
        try
        {
            _socket.ExclusiveAddressUse = false;
            _socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            _socket.Bind(new IPEndPoint(IPAddress.Any, port));
            _socket.MulticastLoopback = true;
            _socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 1);
            _socket.Blocking = false;
            foreach (var nic in links)
            {
                try
                {
                    _socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership,
                        new MulticastOption(Group, nic));
                    var target = IPAddress.IsLoopback(server) ? nic : server;
                    _links.Add((nic, Scope(target, scene)));
                }
                catch (SocketException) { /* Some virtual adapters cannot join multicast groups. */ }
            }
            if (_links.Count == 0) throw new InvalidOperationException("没有可用的 IPv4 组播网卡。");
        }
        catch { _socket.Dispose(); throw; }
    }

    private static ulong Scope(IPAddress server, string scene) =>
        BitConverter.ToUInt64(SHA256.HashData(Encoding.UTF8.GetBytes(server + "/" + scene)));

    // Fixed-size header, bounded UTF-8 name, complete snapshots. Never deserialize
    // executable types or trust a remote timestamp. Sequence and lifetime are local.
    internal static byte[] Encode(Guid id, long sequence, ulong scope, Pose p)
    {
        using var stream = new MemoryStream(1152);
        using var w = new BinaryWriter(stream);
        w.Write(Magic);
        w.Write(scope);
        w.Write(id.ToByteArray());
        w.Write(sequence);
        w.Write(p.Position.X);
        w.Write(p.Position.Y);
        w.Write(p.Position.Z);
        w.Write(p.Yaw);
        w.Write(p.Pitch);
        w.Write((byte)p.Action);
        w.Write(p.Load);
        w.Write((byte)(p.Bones?.Length ?? 0));
        if (p.Bones != null) foreach (var bone in p.Bones) bone.Write(w);
        p.Held.Write(w);
        p.Reel.Write(w);
        if (p.Rig != null) p.Rig.Write(w);
        else { w.Write((ushort)0); w.Write((byte)0); }
        w.Write(p.Torch.HasValue);
        p.Torch?.Write(w);
        if (p.Vehicle == null) w.Write((byte)0); else p.Vehicle.Write(w);
        FishingNotice.Write(w, p.Notices);
        w.Write(Encoding.UTF8.GetBytes(p.Name));
        return stream.ToArray();
    }

    // Each datagram is below 1200 bytes. Keep at most one partial frame per sender,
    // accept reordered chunks, and never mix gear or line points across snapshots.
    private const int ChunkMagic = 0x3743564F;
    private const int ChunkSize = 1120, Header = 40, MaxSize = 22400;
    private sealed class Pending(long sequence, int size, long now)
    {
        public readonly long Sequence = sequence, Created = now;
        public readonly byte[] Bytes = new byte[size];
        public int Mask;
    }
    private readonly Dictionary<Guid, Pending> _partial = new();

    internal static IEnumerable<byte[]> Packets(byte[] data)
    {
        if (data.Length <= 1190) { yield return data; yield break; }
        if (data.Length > MaxSize) yield break;
        for (int at = 0; at < data.Length; at += ChunkSize)
        {
            int length = Math.Min(ChunkSize, data.Length - at);
            var packet = new byte[Header + length];
            Buffer.BlockCopy(data, 0, packet, 0, 36);
            BitConverter.TryWriteBytes(packet.AsSpan(0, 4), ChunkMagic);
            BitConverter.TryWriteBytes(packet.AsSpan(36, 2), (ushort)data.Length);
            BitConverter.TryWriteBytes(packet.AsSpan(38, 2), (ushort)at);
            Buffer.BlockCopy(data, at, packet, Header, length);
            yield return packet;
        }
    }

    internal bool Accept(byte[] buffer, int size, long ms)
    {
        if (size is < Header or > 1200 || size > buffer.Length) return false;
        if (BitConverter.ToInt32(buffer, 0) != ChunkMagic) return Decode(buffer, size, ms);
        var scope = BitConverter.ToUInt64(buffer, 4);
        var id = new Guid(buffer.AsSpan(12, 16));
        var seq = BitConverter.ToInt64(buffer, 28);
        int total = BitConverter.ToUInt16(buffer, 36), at = BitConverter.ToUInt16(buffer, 38);
        if (total is <= 1190 or > MaxSize || at >= total || at % ChunkSize != 0 ||
            size - Header != Math.Min(ChunkSize, total - at) || id == _id || id == Guid.Empty ||
            seq <= 0 || !_links.Any(l => l.Scope == scope) || _departed.ContainsKey(id) ||
            _peers.TryGetValue(id, out var peer) && seq <= peer.Seq) return false;
        if (!_partial.TryGetValue(id, out var partial) || partial.Sequence < seq)
        {
            if (partial == null && _partial.Count >= 32) return false;
            _partial[id] = partial = new Pending(seq, total, ms);
        }
        var bit = 1 << (at / ChunkSize);
        if (partial.Sequence != seq || partial.Bytes.Length != total || (partial.Mask & bit) != 0) return false;
        Buffer.BlockCopy(buffer, Header, partial.Bytes, at, size - Header);
        partial.Mask |= bit;
        if (partial.Mask != (1 << ((total + ChunkSize - 1) / ChunkSize)) - 1) return false;
        _partial.Remove(id);
        if (!partial.Bytes.AsSpan(4, 32).SequenceEqual(buffer.AsSpan(4, 32))) return false;
        return Decode(partial.Bytes, total, ms);
    }

    private bool Decode(byte[] buffer, int size, long ms)
    {
        if (size is < 131 or > MaxSize || size > buffer.Length) return false;
        using var r = new BinaryReader(new MemoryStream(buffer, 0, size, false));
        if (r.ReadInt32() != Magic) return false;
        var scope = r.ReadUInt64();
        if (!_links.Any(l => l.Scope == scope)) return false;
        var id = new Guid(r.ReadBytes(16));
        var seq = r.ReadInt64();
        if (id == Guid.Empty || id == _id || seq <= 0 || _departed.ContainsKey(id)) return false;
        if (_peers.TryGetValue(id, out var prev) ? seq <= prev.Seq : _peers.Count >= 32) return false;
        var position = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        var yaw = r.ReadSingle();
        var pitch = r.ReadSingle();
        var action = (Activity)r.ReadByte();
        var load = r.ReadSingle();
        var count = r.ReadByte();
        if (count > 64 || size < 131 + 15 * count) return false;
        Joint[]? bones = count == 0 ? null : new Joint[count];
        ulong seen = 0;
        for (int i = 0; i < count; i++)
        {
            var bone = Joint.Read(r);
            if (!bone.Valid || (seen & (1UL << bone.Index)) != 0) return false;
            seen |= 1UL << bone.Index;
            bones![i] = bone;
        }
        var held = GearKey.Read(r);
        var reel = GearKey.Read(r);
        Tackle? rig;
        Beam? torch;
        Ride? vehicle;
        FishingNotice[]? notices;
        try
        {
            rig = Tackle.Read(r);
            var flag = r.ReadByte();
            if (flag > 1) return false;
            torch = flag == 1 ? Beam.Read(r) : null;
            vehicle = Ride.Read(r);
            notices = FishingNotice.Read(r);
        }
        catch (EndOfStreamException) { return false; }
        catch (InvalidDataException) { return false; }
        int nameOffset = (int)r.BaseStream.Position;
        if (size <= nameOffset || size - nameOffset > 96) return false;
        var pose = new Pose(_scene, Encoding.UTF8.GetString(buffer, nameOffset, size - nameOffset),
            position, yaw, pitch, action, load, bones, held, reel, rig, torch, vehicle, notices);
        if (!pose.Valid) return false;
        if (action == Activity.Leave)
        {
            if (!_peers.Remove(id)) return false;
            if (_departed.Count < 64) _departed[id] = ms;
        }
        else _peers[id] = new Peer(seq, ms, pose);
        return true;
    }

    public void Tick(Pose local, long ms)
    {
        if (!local.Valid || local.Scene != _scene) return;
        _expired.Clear();
        foreach (var pair in _peers)
            if (ms - pair.Value.Seen >= 2000) _expired.Add(pair.Key);
        foreach (var id in _expired) _peers.Remove(id);
        _expired.Clear();
        foreach (var pair in _departed)
            if (ms - pair.Value >= 2000) _expired.Add(pair.Key);
        foreach (var id in _expired) _departed.Remove(id);
        _expired.Clear();
        foreach (var pair in _partial)
            if (ms - pair.Value.Created >= 500) _expired.Add(pair.Key);
        foreach (var id in _expired) _partial.Remove(id);
        // Poll never waits. Cap receive work even on a noisy network.
        for (var i = 0; i < 64 && _socket.Poll(0, SelectMode.SelectRead); i++)
        {
            EndPoint sender = new IPEndPoint(IPAddress.Any, 0);
            int size;
            try { size = _socket.ReceiveFrom(_buffer, ref sender); }
            catch (SocketException) { break; }
            if (Local(((IPEndPoint)sender).Address)) Accept(_buffer, size, ms);
        }
        if (ms < _nextSend && local.Action == _last?.Action && ReferenceEquals(local.Bones, _last?.Bones)) return;
        _nextSend = ms + 50;
        _last = local;
        Publish(local);
    }

    private void Publish(Pose pose)
    {
        ++_sequence;
        foreach (var link in _links)
        {
            try
            {
                var data = Encode(_id, _sequence, link.Scope, pose);
                _socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, link.Nic.GetAddressBytes());
                foreach (var packet in Packets(data)) _socket.SendTo(packet, _destination);
            }
            catch (SocketException) { /* Loss is repaired by the next full sample. */ }
        }
    }

    public void Dispose()
    {
        if (_last is Pose p) Publish(p with { Action = Activity.Leave });
        _last = null;
        _socket.Dispose();
        _peers.Clear();
        _partial.Clear();
    }
}
