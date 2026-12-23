using System.Numerics;

namespace Rf4.Ofcm.VisibleAnglers;

// OVA7. The numeric station is an index into the receiver's own scene.
// No remote path, asset, script or rigid-body state is ever instantiated.
internal enum Riding : byte { Helm = 1, Deck, Bike }

internal sealed record Ride(byte Station, Riding Mode, Vector3 Offset, Quaternion Rotation, Joint[] Parts)
{
    internal static readonly string[] Docks =
        { "BoatLand", "BoatTangling", "BoatTingtao", "BoatHouhu", "BoatLuoyan", "BoatSakura", "QuadLand" };
    internal static readonly string[] BoatParts = { "MotorPort", "MotorStarboard", "HelmWheel" };
    internal static readonly string[] BikeParts = { "Bars", "FrontTyre", "RearTyre", "SideStand" };
    internal string[] Nodes => Mode == Riding.Bike ? BikeParts : BoatParts;
    internal string Label => Mode switch { Riding.Helm => "驾驶快艇", Riding.Deck => "船上", _ => "骑行" };

    internal bool Valid
    {
        get
        {
            if (Station >= Docks.Length || Mode is < Riding.Helm or > Riding.Bike ||
                (Mode == Riding.Bike) != (Station == Docks.Length - 1) ||
                !(Offset.LengthSquared() <= (Mode == Riding.Deck ? 25f : 6.25f)) ||
                Rotation.LengthSquared() is not (> .98f and < 1.02f) || Parts.Length > Nodes.Length)
                return false;
            int mask = 0;
            foreach (var part in Parts)
            {
                if (part.Index >= Nodes.Length || !part.Valid || (mask & (1 << part.Index)) != 0) return false;
                mask |= 1 << part.Index;
            }
            return true;
        }
    }

    internal void Write(BinaryWriter writer)
    {
        writer.Write((byte)Mode);
        writer.Write(Station);
        writer.Write(Offset.X); writer.Write(Offset.Y); writer.Write(Offset.Z);
        writer.Write(Rotation.X); writer.Write(Rotation.Y); writer.Write(Rotation.Z); writer.Write(Rotation.W);
        writer.Write((byte)Parts.Length);
        foreach (var part in Parts) part.Write(writer);
    }

    internal static Ride? Read(BinaryReader reader)
    {
        var mode = (Riding)reader.ReadByte();
        if (mode == 0) return null;
        if (mode is < Riding.Helm or > Riding.Bike) throw new InvalidDataException();
        byte station = reader.ReadByte();
        var at = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        var q = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        int count = reader.ReadByte();
        if (count > 4) throw new InvalidDataException();
        var parts = new Joint[count];
        for (int i = 0; i < count; i++) parts[i] = Joint.Read(reader);
        return new Ride(station, mode, at, q, parts);
    }
}
