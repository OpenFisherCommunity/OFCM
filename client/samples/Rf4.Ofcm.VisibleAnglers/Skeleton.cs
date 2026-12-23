using RF4.Client.FishingScene;
using UnityEngine;
using V = System.Numerics.Vector3;
using Q = System.Numerics.Quaternion;

namespace Rf4.Ofcm.VisibleAnglers;

// Parent first. Capture world rotation after RF4 has applied animation and IK.
// The hips and equipment use offsets from the fisher, never camera coordinates.
internal static class Skeleton
{
    internal const byte Gear = 62, Reel = 63;
    internal static readonly string[] Names = NamesFor25034();
    private static string[] NamesFor25034()
    {
        var names = new List<string>
        {
            "Hips", "Pelvis", "compLeftLeg", "LeftUpLeg", "LeftLeg", "compLeftFoot", "LeftFoot", "LeftToeBase",
            "compRightLeg", "RightUpLeg", "RightLeg", "compRightFoot", "RightFoot", "RightToeBase",
            "Spine", "Spine1", "Spine2", "Spine3", "Neck", "Head",
            "compLeftShoulder", "LeftShoulder", "LeftArm", "LeftForeArm", "LeftForeArmRoll", "LeftHand",
            "compRightShoulder", "RightShoulder", "RightArm", "RightForeArm", "RightForeArmRoll", "RightHand"
        };
        foreach (var side in new[] { "Left", "Right" })
        foreach (var finger in new[] { "Thumb", "Index", "Middle", "Ring", "Pinky" })
        for (var i = 1; i <= 3; i++) names.Add(side + "Hand" + finger + i);
        return names.Select(n => "ex_" + n).ToArray();
    }

    public static Transform?[] Bind(Transform root)
    {
        var result = new Transform?[64];
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
        {
            var i = Array.IndexOf(Names, t.name);
            if (i >= 0 && !result[i]) result[i] = t;
        }
        return result;
    }

    public static Joint[] Capture(Transform?[] bones, Vector3 origin)
    {
        var result = new List<Joint>(64);
        for (byte i = 0; i < bones.Length; i++)
        {
            var t = bones[i];
            if (!t) continue;
            var p = t!.position - origin;
            var q = t.rotation;
            var joint = new Joint(i, new V(p.x, p.y, p.z), new Q(q.x, q.y, q.z, q.w));
            if (joint.Valid) result.Add(joint);
        }
        return result.ToArray();
    }
}
