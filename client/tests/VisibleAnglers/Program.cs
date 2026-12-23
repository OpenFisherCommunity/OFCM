using Ofcm.Water;
using System.Net;
using System.Numerics;
using Stopwatch = System.Diagnostics.Stopwatch;
using Rf4.Ofcm.Api;
using Rf4.Ofcm.VisibleAnglers;

static void Check(bool ok, string what)
{
    if (!ok) throw new Exception(what);
}

const string level = "level_004_torfyanoe_ozero";
var a = new Pose(level, "钓友A", new(10, 1, 2), 359, 0, Activity.Wait, .1f);
var b = a with { Name = "B", Position = new(11, 1, 3), Action = Activity.Dig };
var c = a with { Name = "C", Action = Activity.Fight };
Check(Pose.Classify(true, true, true, true, true, FishingPhase.Fighting) == Activity.Dig, "tool priority");
Check(Pose.Classify(false, false, false, false, false, FishingPhase.Waiting) == Activity.Idle, "empty hands");
Check(Pose.Classify(false, false, true, false, false, FishingPhase.Idle) == Activity.Rod, "rod");
Check(Pose.Classify(false, false, true, true, false, FishingPhase.Prepared) == Activity.Cast, "cast");
Check(Pose.Classify(false, false, true, false, true, FishingPhase.Waiting) == Activity.Reel, "retrieve");
Check(Pose.Classify(false, false, true, false, true, FishingPhase.Fighting) == Activity.Pull, "pull");
Check(Pose.Classify(false, false, true, false, false, FishingPhase.Fighting) == Activity.Fight, "fight");
Check(Pose.DigClip("first_m1_stuff_shoveling_in_stage_FIVE") && Pose.DigClip("first_m1_stuff_shoveling_end_stage_FIVE")
    && Pose.DigClip("first_m1_stuff_scooping_stage_FOUR") && !Pose.DigClip("first_m1_stuff_idle_stage_FIVE"), "tool clips");
Check(Pose.CastClip("first_m1_throw_start") && Pose.CastClip("first_m1_cast_throw_end")
    && Pose.CastClip("first_m1_cast_throw_accumulate_stage_FIVE") && Pose.CastClip("fisher_shteker_horizontal_throw_stage_FOUR")
    && !Pose.CastClip("first_m1_spin_idle_thrown_stage_FIVE") && !Pose.CastClip("first_m1_cast_idle"), "cast clips");
var motion = new Motion();
motion.Step(a, .016f);
motion.Step(b with { Yaw = 1 }, .016f);
Check(motion.Position.X is > 10 and < 11 && Math.Abs(motion.Yaw) < 1, "smoothing and angle wrap");
motion.Step(b with { Position = Vector3.Zero }, .016f);
Check(motion.Position == Vector3.Zero && motion.Speed == 0, "teleport snap");
Check(!Room.Local(IPAddress.Parse("8.8.8.8")) && Room.Local(IPAddress.Parse("192.168.1.34")), "LAN only");

Check(Room.CanProbe(true, null) && Room.CanProbe(true, true), "0.8 private launch without profile");
Check(!Room.CanProbe(true, false) && !Room.CanProbe(false, null) && !Room.CanProbe(false, true),
    "explicit non-private or unacknowledged launch");
var loop = IPAddress.Loopback;
Check(Room.ResolveServer(_ => new[] { loop }).Equals(loop), "local mappings");
foreach (var wrong in new[] { Array.Empty<IPAddress>(), new[] { IPAddress.Parse("192.168.0.3") },
    new[] { loop, IPAddress.Parse("8.8.8.8") }, new[] { IPAddress.Parse("26.1.2.3") } })
{
    try
    {
        Room.ResolveServer(s => s == "ru" ? new[] { loop } : wrong);
        throw new Exception("invalid region mapping accepted");
    }
    catch (InvalidOperationException) { }
}
var port = Random.Shared.Next(44000, 50000);
Room Open(string scene = level, string server = "127.0.0.1") => new(scene, IPAddress.Parse(server), new[] { loop }, port);
using var first = Open();
using var second = Open();
using var third = Open();
using var other = Open("level_else");
using var another = Open(level, "192.168.3.3");
var watch = Stopwatch.StartNew();
void Until(Func<bool> done, Action tick)
{
    var deadline = watch.ElapsedMilliseconds + 1500;
    while (!done() && watch.ElapsedMilliseconds < deadline)
    {
        tick();
        Thread.Sleep(2);
    }
    Check(done(), "loopback discovery / delivery");
}
Until(() => first.Peers.Count == 2 && second.Peers.Count == 2 && third.Peers.Count == 2, () =>
{
    var ms = watch.ElapsedMilliseconds;
    first.Tick(a, ms);
    second.Tick(b, ms);
    third.Tick(c, ms);
    other.Tick(a with { Scene = "level_else" }, ms);
    another.Tick(a, ms);
});
Check(first.Peers.Values.Any(x => x.Pose == b) && first.Peers.Values.Any(x => x.Pose == c), "remote actions");
Check(other.Peers.Count == 0 && another.Peers.Count == 0, "map / server isolation");
Console.WriteLine($"Three independent loopback sockets discovered one another in {watch.ElapsedMilliseconds} ms.");
first.Dispose();
var latencies = new List<double>();
for (int i = 0; i < 20; i++)
{
    var next = b with { Action = i % 2 == 0 ? Activity.Pull : Activity.Fight };
    var start = watch.Elapsed.TotalMilliseconds;
    Until(() => third.Peers.Count == 1 && third.Peers.Values.Single().Pose == next, () =>
    {
        second.Tick(next, watch.ElapsedMilliseconds);
        third.Tick(c, watch.ElapsedMilliseconds);
    });
    latencies.Add(watch.Elapsed.TotalMilliseconds - start);
}
Console.WriteLine($"After first left, 20 action changes delivered, median {latencies.Order().ElementAt(10):F1} ms (loopback only).");
var now = watch.ElapsedMilliseconds;
third.Tick(c, now + 3000);
Check(third.Peers.Count == 0, "silent timeout");
var id = Guid.NewGuid();
var scope = BitConverter.ToUInt64(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(loop + "/" + level)));
var raw = Room.Encode(id, 9, scope, a);
Check(third.Accept(raw, raw.Length, now) && !third.Accept(raw, raw.Length, now), "duplicates");
Check(!third.Accept(Room.Encode(id, 8, scope, a), raw.Length, now), "late packet");
foreach (var bad in new[] { a with { Yaw = float.NaN }, a with { Load = 2 }, a with { Name = "<size>" },
    a with { Position = new(float.PositiveInfinity) }, a with { Action = (Activity)250 } })
{
    var bytes = Room.Encode(id, 10, scope, bad);
    Check(!third.Accept(bytes, bytes.Length, now), "bad pose");
}
for (int i = 0; i < 62; i++) Check(!third.Accept(raw, i, now), "truncated packet");
var joints = Enumerable.Range(0, 64).Select(i => new Joint((byte)i, new Vector3(.2f, 1.6f, -.23f),
    Quaternion.CreateFromAxisAngle(Vector3.UnitY, .48f))).ToArray();
var frame = Room.Encode(id, 10, scope, a with { Bones = joints, Name = new string('鱼', 24) });
Check(frame.Length < 1200 && third.Accept(frame, frame.Length, now), "full pose packet");
var decoded = third.Peers[id].Pose.Bones!;
Check(decoded.Length == 64 && decoded[63].Index == 63 &&
    Vector3.Distance(decoded[0].Offset, joints[0].Offset) < .001f &&
    Quaternion.Dot(decoded[0].Rotation, joints[0].Rotation) > .999f, "joint round trip");
var invalid = Room.Encode(id, 11, scope, a with { Bones = new[] { joints[0], joints[0] } });
Check(!third.Accept(invalid, invalid.Length, now), "duplicate joint");
invalid[61] = 64;
Check(!third.Accept(invalid, invalid.Length, now), "truncated joint payload");
var leave = Room.Encode(id, 11, scope, a with { Action = Activity.Leave });
Check(third.Accept(leave, leave.Length, now) && third.Peers.Count == 0, "explicit departure");
Check(!third.Accept(raw, raw.Length, now + 1), "delayed packet after departure");
var catalog = new GearCatalog();
catalog.Add("rods_zeiman", "assets/gfx/rods/zeiman/spin_10001/Spin_10001_M70.prefab");
catalog.Add("reels_sat", "assets/gfx/reels/sat/spin_5319/spin_5319.prefab");
catalog.Add("reels_sputnik", "assets/gfx/reels/sputnik/spin_5319/spin_5319.prefab");
catalog.Add("props", "assets/gfx/bite_alarms/feeder_bell_ro/feeder_bell_ro.prefab");
Check(GearKey.Id(Guid.NewGuid().ToString()) == 0, "never use instance GUIDs as asset keys");
catalog.Add("hooks", "assets/gfx/hooks/berserk_hooks/triple_20569_20577/triple_20569.prefab");
Check(catalog.Find(GearKind.Part, GearKey.From(Guid.NewGuid().ToString(), "triple_20569"))?.Bundle == "hooks",
    "renamed hook uses its original configuration");
var pole = GearKey.From("Spin_10001_M70(Clone)");
var spool = GearKey.From("spin_5319", brand: "Sputnik");
Check(catalog.Find(GearKind.Rod, pole)?.Bundle == "rods_zeiman", "stock name lookup");
Check(catalog.Find(GearKind.Rod, GearKey.From("rod", "SPIN_10001_M70")) != null, "configuration fallback");
Check(catalog.Find(GearKind.Reel, spool)?.Bundle == "reels_sputnik", "disambiguate brand");
Check(catalog.Find(GearKind.Reel, GearKey.From("spin_5319")) == null &&
    catalog.Find(GearKind.Reel, default) == null && catalog.Find(GearKind.Reel, pole) == null, "no substitute reel");
Check(catalog.Find(GearKind.Part, GearKey.From("feeder_bell_ro"))?.Bundle == "props", "native bell");
var components = new[] { "bloodworm", "feeder_bell_ro", "c_hook_20789", "bob_25195", "leader", "sinker" }
    .Select((name,i) => new Part(GearKind.Part, GearKey.From(name), new Vector3(112.5f, -.3f, i),
        Quaternion.Identity, Vector3.One)).ToArray();
var path = new Strand(5, 12, .001f, 0xffaa7788, Enumerable.Range(0,24).Select(i => new Vector3(i*5,2-i*.2f,3)).ToArray());
var equipped = a with { Bones = joints, Held = pole, Reel = spool, Rig = new Tackle(components, new[] { path, path }) };
var equipId = Guid.NewGuid();
var packets = Room.Packets(Room.Encode(equipId, 20, scope, equipped)).ToArray();
Check(packets.Length >= 2 && packets.All(p => p.Length <= 1200), "bounded datagrams");
foreach (var packet in packets.Reverse()) third.Accept(packet, packet.Length, now);
var remote = third.Peers[equipId].Pose;
Check(remote.Held == pole && remote.Reel == spool && remote.Rig!.Items.SequenceEqual(components) &&
    remote.Rig.Lines[1].Points.SequenceEqual(path.Points) && remote.Rig.Lines[1].Color == path.Color,
    "reordered full gear and line reconstruction");
var nextFrame = Room.Packets(Room.Encode(equipId, 21, scope, equipped)).ToArray();
third.Accept(nextFrame[0], nextFrame[0].Length, now);
var withoutReel = Room.Encode(equipId, 22, scope, a with { Held = pole });
Check(third.Accept(withoutReel, withoutReel.Length, now), "detach reel and clear attachments");
foreach (var packet in nextFrame.Skip(1)) third.Accept(packet, packet.Length, now);
Check(third.Peers[equipId].Pose.Reel.Empty && third.Peers[equipId].Pose.Rig == null, "no stale equipment");
var maxRig = equipped with { Rig = new Tackle(Enumerable.Repeat(components[0],64).ToArray(),
    Enumerable.Repeat(path,16).ToArray()), Name = new string('鱼',24) };
var full = Room.Packets(Room.Encode(equipId, 23, scope, maxRig)).ToArray();
Check(full.Length is > 1 and <= 10, "full tackle bounds");
foreach (var packet in full) third.Accept(packet, packet.Length, now);
Check(third.Peers[equipId].Pose.Rig!.Items.Length == 64 && third.Peers[equipId].Pose.Rig!.Lines.Length == 16, "max tackle");
var malformed = Room.Encode(equipId, 24, scope, a with { Rig = new Tackle(components, new[] { path with { Width = float.NaN } }) });
Check(!third.Accept(malformed, malformed.Length, now) && !third.Accept(malformed, malformed.Length-30, now), "invalid line");
Console.WriteLine($"Equipment checks passed ({packets.Length} datagrams with bait, bell, hook, float, leader, sinker and two lines).");
catalog.Add("fishes", "assets/gfx/fish/b_carp/prefabs/b_carp_m.prefab");
catalog.Add("fishes", "assets/gfx/fish/b_carp/b_carp.prefab");
Check(catalog.Find(GearKind.Fish, GearKey.From("b_carp_m(Clone)"))?.Bundle == "fishes" &&
    catalog.Find(GearKind.Fish, GearKey.From("b_carp")) == null, "fish model, not family metadata");
var light = new Beam(new Vector3(.1f,1.7f,.2f),Quaternion.CreateFromAxisAngle(Vector3.UnitY,1.2f),31,43,2,0xffddeeaa);
var fish = new Part(GearKind.Fish,GearKey.From("b_carp_m"),new Vector3(65,-2,4),Quaternion.Identity,new Vector3(.75f));
var fishing = equipped with { Torch = light, Rig = new Tackle(new[]{fish},new[]{path}) };
foreach(var packet in Room.Packets(Room.Encode(equipId, 25, scope, fishing))) third.Accept(packet, packet.Length, now);
Check(third.Peers[equipId].Pose.Torch == light && third.Peers[equipId].Pose.Rig!.Items.Single() == fish,
    "torch direction, range, color, fish size and position");
foreach (var badLight in new[] {light with { Range = float.NaN },light with { Intensity = 500 },
    light with { Offset = new Vector3(6,0,0) },light with { Angle = 200 }})
{
    var badBytes = Room.Encode(equipId, 26, scope, a with { Torch = badLight });
    Check(!third.Accept(badBytes,badBytes.Length,now),"invalid light");
}
var off = Room.Encode(equipId, 27, scope, a);
Check(third.Accept(off,off.Length,now) && third.Peers[equipId].Pose.Torch == null &&
    third.Peers[equipId].Pose.Rig == null, "torch off and fish cleared");
Console.WriteLine("Torch and fish checks passed.");
var wound = new Finish(GearKey.Id("mat_leska_ibl_multicolor"),GearKey.Id("leska_2_multicolor_diff"),
    0xffffffff,1,1,0,0);
var finish = new Finish(GearKey.Id("mat_leska_5s"),GearKey.Id("leska_5s"),0xff007aff,1.8f,1,.43f,0,1,.5f,1);
var guide = new Flex(0,42,joints[..32]);
var winding = new Flex(1,43,joints[..5],wound);
var line = path with { Surface=finish, EndColor=0x80776655, Points=new[]{new Vector3(.001f,.004f,0),new Vector3(20,2,3)},
    Anchors=new ushort[]{0x120,0} };
var setup = new Tackle(components,new[]{line},new[]{guide,winding});
var casting = equipped with { Rig=setup };
var pieces = Room.Packets(Room.Encode(equipId,28,scope,casting)).Reverse().ToArray();
foreach(var piece in pieces) third.Accept(piece,piece.Length,now);
var tackle = third.Peers[equipId].Pose.Rig!;
Check(tackle.Frames[1].Spool==wound && tackle.Lines[0].Surface==finish && tackle.Lines[0].EndColor==line.EndColor &&
    tackle.Lines[0].Anchors!.SequenceEqual(line.Anchors!) && tackle.Frames[0].Nodes.Length==32, "winding, line and guides");
foreach(var broken in new[]{
    setup with { Bindings=new[]{guide,guide} },
    setup with { Bindings=new[]{guide with { Slot=64 }} },
    setup with { Bindings=new[]{guide with { Nodes=new[]{joints[1]} }} },
    setup with { Lines=new[]{line with { Anchors=new ushort[]{0x121,0} }} },
    setup with { Lines=new[]{line with { Anchors=new ushort[]{0x300,0} }} },
    setup with { Lines=new[]{line with { Surface=finish with { U=float.NaN } }} },
    setup with { Lines=new[]{line with { Surface=finish with { Mode=255 } }} }})
{
    var badBytes=Room.Encode(equipId,29,scope,a with { Rig=broken });
    foreach(var part in Room.Packets(badBytes)) Check(!third.Accept(part,part.Length,now),"reject bad frame");
}
var maxFrames=Enumerable.Range(0,8).Select(i=>new Flex((byte)i,99,joints,i==0?null:wound)).ToArray();
var maxPath=path with { Surface=finish, Anchors=new ushort[24] };
var allGear=new Tackle(Enumerable.Repeat(components[0] with { Kind=GearKind.Reel },64).ToArray(),
    Enumerable.Repeat(maxPath,16).ToArray(),maxFrames);
var large=Room.Packets(Room.Encode(equipId,30,scope,maxRig with { Rig=allGear,Torch=light })).ToArray();
Check(large.Length is > 10 and <= 20, "bounded full rod payload");
foreach(var piece in large.Reverse()) third.Accept(piece,piece.Length,now);
Check(third.Peers[equipId].Pose.Rig!.Frames.Length==8,"maximum frame received");
var cleared=Room.Encode(equipId,31,scope,a);
Check(third.Accept(cleared,cleared.Length,now) && third.Peers[equipId].Pose.Rig==null,"clear spool and rod");
Console.WriteLine($"Rod, guide and multicolor line checks passed ({large.Length} worst-case packets).");
var hull = new Ride(2, Riding.Helm, new Vector3(.44f,-.18f,.43f),
    Quaternion.CreateFromYawPitchRoll(.94f,.1f,.08f), new [] {
        new Joint(0,new Vector3(.36f,.54f,-3.11f),Quaternion.CreateFromAxisAngle(Vector3.UnitY,.41f)),
        new Joint(2,new Vector3(-.46f,.86f,.06f),Quaternion.CreateFromAxisAngle(Vector3.UnitZ,-1.2f)) });
var motor = new Ride(6,Riding.Bike,new Vector3(0,.575f,.292f),Quaternion.Identity,
    new[]{new Joint(0,new Vector3(0,.385f,.435f),Quaternion.CreateFromAxisAngle(Vector3.UnitY,.44f)),
        new Joint(1,new Vector3(.15f,-.245f,.86f),Quaternion.CreateFromAxisAngle(Vector3.UnitX,1.8f)),
        new Joint(2,new Vector3(0,-.245f,-.79f),Quaternion.CreateFromAxisAngle(Vector3.UnitX,2.5f))});
var serial=32;
foreach(var ride in new[]{hull,hull with { Mode=Riding.Deck,Offset=new Vector3(0,-.38f,-3.18f) },motor})
{
    var packet=Room.Encode(equipId,serial++,scope,equipped with {Vehicle=ride});
    foreach(var piece in Room.Packets(packet).Reverse()) third.Accept(piece,piece.Length,now);
    var got=third.Peers[equipId].Pose.Vehicle!;
    Check(got.Station==ride.Station && got.Mode==ride.Mode && got.Offset==ride.Offset &&
        got.Rotation==ride.Rotation && got.Parts.Length==ride.Parts.Length,"vehicle transform");
    for(int i=0;i<got.Parts.Length;i++)
        Check(got.Parts[i].Index==ride.Parts[i].Index &&
            Vector3.Distance(got.Parts[i].Offset,ride.Parts[i].Offset)<.001f &&
            Quaternion.Dot(got.Parts[i].Rotation,ride.Parts[i].Rotation)>.999f,"steering and hub poses");
}
foreach(var badRide in new[]{hull with{Station=255},motor with{Mode=Riding.Deck},
    hull with{Offset=new Vector3(float.NaN)},hull with{Rotation=default},hull with{Mode=(Riding)99},
    motor with{Parts=new[]{motor.Parts[0],motor.Parts[0]}},motor with{Parts=new[]{motor.Parts[0] with {Index=6}}}})
{
    var packet=Room.Encode(equipId,serial++,scope,a with{Vehicle=badRide});
    Check(!third.Accept(packet,packet.Length,now),"reject invalid vehicle data");
}
var oldFrame=Room.Encode(equipId,serial++,scope,a);
oldFrame[3]=(byte)'5';
Check(!third.Accept(oldFrame,oldFrame.Length,now),"ignore old OVA5");
var clearRide=Room.Encode(equipId,serial++,scope,a);
Check(third.Accept(clearRide,clearRide.Length,now) && third.Peers[equipId].Pose.Vehicle == null,"dismount clears rig");
var extreme=Room.Packets(Room.Encode(equipId,serial++,scope,maxRig with{Rig=allGear,Torch=light,Vehicle=motor})).ToArray();
Check(extreme.Length is > 10 and <= 20,"bounded vehicle payload");
foreach(var piece in extreme.Reverse())third.Accept(piece,piece.Length,now);
Check(third.Peers[equipId].Pose.Vehicle?.Mode==Riding.Bike,"maximal gear and vehicle frame");
foreach(float sign in new[]{-1f,1f})
foreach(float turn in new[]{-.46f,0f,.46f})
{
    var shoulder=new Vector3(.2f*sign,.84f,-.23f);
    var elbow=shoulder+new Vector3(.12f*sign,-.23f,.24f);
    var hand=elbow+new Vector3(.02f,-.08f,.35f);
    var grip=new Vector3(0,.53f,.435f)+Vector3.Transform(new Vector3(.375f*sign,0,-.292f),Quaternion.CreateFromAxisAngle(Vector3.UnitY,turn));
    Check(RiderIK.Bend(shoulder,elbow,hand,grip,new Vector3(sign*.58f,-1,0),out var bend,out var end),"bike reach");
    Check(Vector3.Distance(end,grip)<.0001f && MathF.Abs(Vector3.Distance(shoulder,bend)-Vector3.Distance(shoulder,elbow))<.0001f &&
        MathF.Abs(Vector3.Distance(bend,end)-Vector3.Distance(elbow,hand))<.0001f,"hand stays on turning grip, both lengths preserved");
}
Console.WriteLine($"OVA7 helm/deck/bike, clearing, invalid inputs, both arms and three steering angles passed ({extreme.Length} packets).");

// Mesh survey: cushion y=.592, cockpit floor y=.176, console starts at z=.05.
var seat = new Vector3(-.464f,.592f,-.432f);
var hipCenter = HelmPose.Hips(seat);
var wheelAt = new Vector3(-.464f,.864f,.064f);
Check(MathF.Abs(hipCenter.Y-.690f)<.001f && MathF.Abs(hipCenter.Z+.44f)<.001f,"hip centre seated on cushion");
foreach(float sign in new[]{-1f,1f})
{
    var hip=hipCenter+new Vector3(sign*.085f,0,0);
    var ankle=HelmPose.Ankle(seat,sign);
    Check(RiderIK.Bend(hip,hip-Vector3.UnitY*.422f,hip-Vector3.UnitY*.851f,ankle,
        new Vector3(sign*.14f,0,1),out var knee,out var foot),"standing to helm legs");
    Check(Vector3.Distance(foot,ankle)<.001f && knee.Z > hip.Z+.35f && knee.Z<.05f && knee.Y>foot.Y+.30f &&
        MathF.Abs(foot.Y-.260f)<.001f,"knee bent forward, clear of console, ankle above floor");
    var shoulder=hipCenter+new Vector3(sign*.191f,.493f,.052f);
    foreach(float degrees in new[]{-110f,-65f,-20f,0f,20f,65f,110f})
    {
        var turn=Quaternion.CreateFromAxisAngle(Vector3.UnitZ,degrees*MathF.PI/180);
        var grip=HelmPose.Grip(sign,turn);
        Check(grip.Point.X*sign>.09f && MathF.Abs(grip.Point.Length()-.155f)<.0001f &&
            MathF.Abs(Vector3.Dot(grip.Point,grip.Up))<.0001f,"hand on same side of tilted rim at full lock");
        var palm=wheelAt+grip.Point;
        var wrist=palm-Vector3.Normalize(new Vector3(-sign*.12f,-.08f,1))*.085f;
        Check(RiderIK.Bend(shoulder,shoulder-Vector3.UnitY*.298f,shoulder-Vector3.UnitY*.556f,wrist,
            new Vector3(sign*.6f,-1,0),out var elbow,out var hand) && Vector3.Distance(hand,wrist)<.001f &&
            elbow.Y < shoulder.Y && MathF.Abs(Vector3.Distance(elbow,hand)-.258f)<.0001f,"helm hand reaches moving rim");
    }
}
foreach(float yaw in new[]{0f, .5f, 1.4f, 3.1f})
{
    var rot=Quaternion.CreateFromYawPitchRoll(yaw,.16f,-.10f);
    var across=Vector3.Transform(Vector3.UnitX,rot);
    var above=Vector3.Transform(Vector3.UnitY,rot);
    Check(HelmPose.Torso(-across*.1f,across*.1f,above*.48f,out var upright,out var front) &&
        Vector3.Dot(front,Vector3.Transform(Vector3.UnitZ,rot))>.9999f &&
        Vector3.Dot(above,upright)>.9999f,"seated alignment independent of sender yaw and lean");
}
Console.WriteLine("Helm cushion, standing to bent knees, wrist/heel contacts, hull attitude and seven wheel angles passed.");
var feed = new FishingFeed();
feed.Native(42, 13, 5, null, 501);
feed.Native(42, 42, 0, "你的 鱼，跑掉了，真可惜！ (断竿)", 502);
feed.Native(42, 42, 3, "n.pike", 503);
feed.Native(42, 42, 25, "n.pike", 504);
feed.Native(42, 42, 26, "n.pike", 505);
Check(feed.Sent == 0, "never forward peers, ordinary chat or native catch");
feed.Native(42, 42, 3, "你的 常见狗鱼，跑掉了，真可惜！ (断竿)", 510);
feed.Native(42, 42, 7, null, 520);
feed.Native(42, 42, 6, null, 530);
feed.Native(42, 42, 30, null, 540);
var notices = feed.Current(550)!;
Check(notices is [{Kind:FishingKind.Rod}, {Kind:FishingKind.Escape}, {Kind:FishingKind.Line}, {Kind:FishingKind.Leader}] &&
    notices.All(x=>x.Grams==0 && x.Species==0) && feed.Current(1940) == null, "loss-only codes and expiry");
foreach(var pair in new[]{(7,FishingKind.Escape),(6,FishingKind.Line),(30,FishingKind.Leader),(4,FishingKind.Reel),(5,FishingKind.Rod),(10,FishingKind.Component)})
    Check(FishingNotice.Loss(pair.Item1, null)==pair.Item2, "native escape code");
Check(FishingNotice.Loss(3,"Fish lost: perch. Oh! (main line broke)")==FishingKind.Line &&
    FishingNotice.Loss(3,"Ушла рыба: карась. Ох! (обрыв поводка)")==FishingKind.Leader &&
    FishingNotice.Loss(3,"fish (断竿)")==null && FishingNotice.Loss(3,"你的 鱼，跑掉了，！ (未知)")==null, "allowlisted translations only");
var notifyFrame=Room.Encode(equipId,serial++,scope,maxRig with{Rig=allGear,Torch=light,Vehicle=motor,Notices=notices});
var noticeParts=Room.Packets(notifyFrame).ToArray();
Check(noticeParts.Length is >10 and <=20 && noticeParts.All(x=>x.Length<1200),"maximum OVA7 packet bound");
foreach(var piece in noticeParts.Reverse()) third.Accept(piece,piece.Length,now);
var incoming = third.Peers[equipId].Pose.Notices!;
Check(incoming.SequenceEqual(notices), "notice wire round trip");
var inbox = new FishingFeed();
var shown = new List<FishingNotice>();
inbox.Receive(equipId, incoming, 9, 100);
inbox.Receive(equipId, incoming, 9, 200);
inbox.Flush(300, shown.Add);
Check(shown.Count==4 && shown[0].Kind==FishingKind.Rod && inbox.Sent==0,"no replay or echo");
inbox.Receive(equipId,new[]{new FishingNotice(5,42,FishingKind.Line)},9,1500);
inbox.Flush(1500,shown.Add);
Check(shown.Count==4,"per player rate");
inbox.Receive(Guid.NewGuid(),incoming,42,3500);
inbox.Receive(equipId,incoming,9,3500);
inbox.Flush(5000,shown.Add);
Check(shown.Count==4,"self and old IDs ignored");
var legacy=new[]{new FishingNotice(6,42,FishingKind.Hook),new FishingNotice(7,42,FishingKind.Land,420,GearKey.Id("n.pike")),new FishingNotice(8,42,FishingKind.Reel)};
var mixed=Room.Encode(equipId,serial++,scope,a with{Notices=legacy});
Check(third.Accept(mixed,mixed.Length,now), "retain 0.5.1 wire compatibility");
inbox.Receive(equipId,third.Peers[equipId].Pose.Notices,9,5200);
inbox.Flush(6600,shown.Add);
Check(shown.Count==5 && shown[4].Kind==FishingKind.Reel,"ignore legacy hook and landed but keep breakage");
foreach(var invalidNotices in new[]{ new[]{notices[0],notices[0]},new[]{notices[1],notices[0]},new[]{notices[0] with {Actor=0}},
    new[]{notices[0] with {Kind=(FishingKind)77}},new[]{notices[0] with {Grams=1}},new[]{legacy[1] with {Grams=0}},
    new[]{notices[0],notices[1] with {Actor=123}},notices.Append(notices[0]).ToArray()})
{
    var packet = Room.Encode(equipId,serial++,scope,a with { Notices=invalidNotices });
    Check(!third.Accept(packet,packet.Length,now), "reject invalid notice batch");
}
var checkFrame=Room.Encode(equipId,serial++,scope,a with{Notices=notices});
Check(!other.Accept(checkFrame,checkFrame.Length,now) && !another.Accept(checkFrame,checkFrame.Length,now),"cross-map and cross-server notices discarded");
checkFrame[3]=(byte)'6';
Check(!third.Accept(checkFrame,checkFrame.Length,now),"old OVA6 ignored");
Console.WriteLine($"OVA7 loss events, legacy hook and catch suppression, throttling, scope and replay checks passed ({noticeParts.Length} packets).");
Console.WriteLine("Visible Anglers checks passed.");
