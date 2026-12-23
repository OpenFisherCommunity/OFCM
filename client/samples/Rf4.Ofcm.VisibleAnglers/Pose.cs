using System.Numerics;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.VisibleAnglers;

internal enum Activity : byte
{
    Idle, Rod, Cast, Wait, Reel, Fight, Pull, Shovel, Dig, Leave
}

// Quantized world-space offsets from the fisher's feet. Each joint takes 15 bytes.
// Clients share a versioned name table. Neither geometry nor Unity objects travel.
internal readonly record struct Joint(byte Index, Vector3 Offset, Quaternion Rotation)
{
    public bool Valid => Index < 64 && Offset.LengthSquared() <= 16 &&
        Rotation.LengthSquared() is > .98f and < 1.02f;

    public void Write(BinaryWriter w)
    {
        w.Write(Index);
        static short Pack(float value, int scale) => (short)MathF.Round(value * scale);
        w.Write(Pack(Offset.X, 4096));
        w.Write(Pack(Offset.Y, 4096));
        w.Write(Pack(Offset.Z, 4096));
        w.Write(Pack(Rotation.X, 32000));
        w.Write(Pack(Rotation.Y, 32000));
        w.Write(Pack(Rotation.Z, 32000));
        w.Write(Pack(Rotation.W, 32000));
    }

    public static Joint Read(BinaryReader r) => new(r.ReadByte(),
        new Vector3(r.ReadInt16(), r.ReadInt16(), r.ReadInt16()) / 4096,
        new Quaternion(r.ReadInt16() / 32000f, r.ReadInt16() / 32000f,
            r.ReadInt16() / 32000f, r.ReadInt16() / 32000f));
}

internal readonly record struct Pose(string Scene, string Name, Vector3 Position, float Yaw,
    float Pitch, Activity Action, float Load, Joint[]? Bones = null, GearKey Held = default,
    GearKey Reel = default, Tackle? Rig = null, Beam? Torch = null, Ride? Vehicle = null, FishingNotice[]? Notices = null)
{
    public bool Valid => Scene is { Length: > 6 and <= 100 } && Scene.StartsWith("level_", StringComparison.Ordinal)
        && Scene.All(c => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' || c is '_' or '-')
        && Name is { Length: > 0 and <= 24 } && !Name.Any(c => char.IsControl(c) || c is '<' or '>' or '[' or ']')
        && Position.LengthSquared() <= 100000f * 100000f && MathF.Abs(Yaw) <= 360
        && (Bones == null || Bones.Length <= 64 && Bones.All(b => b.Valid))
        && FishingNotice.Ordered(Notices)
        && (Vehicle == null || Vehicle.Valid) && (Torch == null || Torch.Value.Valid) && (Rig == null || Rig.Valid) && MathF.Abs(Pitch) <= 90 && Load is >= 0 and <= 1 && Action <= Activity.Leave;

    // Match the action, not the rod family ("cast") or the waiting state ("thrown").
    public static bool DigClip(string name) => name.Contains("_shoveling_") || name.Contains("_scooping_");
    public static bool CastClip(string name) => name.Contains("_throw_start") || name.Contains("_throw_end")
        || name.Contains("_throw_accumulate") || name.Contains("_horizontal_throw")
        || name.Contains("_tele_thrown_part") || name.Contains("_ffish_zabros_") || name.Contains("_idle_trow_acccumulate_");

    public static Activity Classify(bool tool, bool digging, bool rod, bool casting, bool reeling, FishingPhase phase)
    {
        if (tool) return digging ? Activity.Dig : Activity.Shovel;
        if (!rod) return Activity.Idle;
        if (phase == FishingPhase.Fighting) return reeling ? Activity.Pull : Activity.Fight;
        if (casting) return Activity.Cast;
        if (reeling) return Activity.Reel;
        return phase == FishingPhase.Waiting ? Activity.Wait : Activity.Rod;
    }

    public static string Label(Activity action) => action switch
    {
        Activity.Rod => "持竿", Activity.Cast => "抛竿", Activity.Wait => "垂钓",
        Activity.Reel => "收线", Activity.Fight => "搏鱼", Activity.Pull => "拉鱼",
        Activity.Shovel => "持铲", Activity.Dig => "铲地", _ => "站立"
    };
}

internal sealed class Motion
{
    public Vector3 Position { get; private set; }
    public float Yaw { get; private set; }
    public float Speed { get; private set; }
    private bool _ready;

    public void Step(Pose pose, float dt)
    {
        dt = Math.Clamp(dt, .001f, .15f);
        var delta = pose.Position - Position;
        var snap = !_ready || delta.LengthSquared() > 64;
        var blend = snap ? 1f : 1 - MathF.Exp(-dt * 20);
        Position += delta * blend;
        Yaw += MathF.IEEERemainder(pose.Yaw - Yaw, 360) * blend;
        Speed = snap ? 0 : Speed + (new Vector2(delta.X, delta.Z).Length() * blend / dt - Speed) * blend;
        _ready = true;
    }
}
