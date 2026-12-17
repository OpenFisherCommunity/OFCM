using UnityEngine;

namespace Ofcm.Water
{
    // Shared by the editor dock survey and the 25034 player adapter. Keep
    // trigger volumes (e.g. water and shops) out of ground/clearance probes.
    internal static class WaterLanding
    {
        // 25034's generated interop marks the named enum constant as null.
        // Use the ABI value (Unity's Ignore) so the call emits ldc.i4.1.
        const QueryTriggerInteraction Ignore = (QueryTriggerInteraction)1;
        static readonly float[] Along = { 0f, .96f, -1.18f };
        static readonly float[] Across = { 1.44f, -1.44f, 2.22f, -2.22f, 2.94f, -2.94f };
        static readonly Vector3[] Edges = {
            new Vector3(.31f,0,0), new Vector3(-.31f,0,0),
            new Vector3(0,0,.31f), new Vector3(0,0,-.31f)
        };

        internal static bool InReach(Transform pose, bool boat, Vector3 p)
        {
            var delta = pose.InverseTransformPoint(p);
            return Mathf.Abs(delta.y) < 1.8f && delta.x * delta.x + delta.z * delta.z < (boat ? 10.89f : 5.76f);
        }

        static bool Support(Transform root, Transform pose, Vector3 p, float height, out RaycastHit hit) =>
            Physics.Raycast(p + Vector3.up * height, Vector3.down, out hit, height + 1.7f, -1, Ignore) &&
            hit.normal.y >= .79f && hit.point.y >= .08f && !hit.collider.attachedRigidbody &&
            hit.transform.IsChildOf(root) && !hit.transform.IsChildOf(pose);

        // Require footing across the walker's width. A bollard cap or the
        // last few cm of a plank can pass the centre ray and still be unsafe.
        static bool Room(Transform root, Transform pose, Vector3 basePoint)
        {
            foreach (var edge in Edges)
                if (!Support(root, pose, basePoint + edge, .38f, out var hit) ||
                    Mathf.Abs(hit.point.y - basePoint.y) > .214f) return false;
            return !Physics.CheckCapsule(basePoint + Vector3.up * .4f,
                basePoint + Vector3.up * 1.64f, .32f, -1, Ignore);
        }

        internal static bool TryExit(Transform root, Transform pose, bool boat, out Vector3 exit)
        {
            foreach (float along in Along)
            foreach (float side in Across)
            {
                var target = pose.TransformPoint(new Vector3(side, 0, along));
                if (!Support(root, pose, target, 1.9f, out var hit)) continue;
                float step = hit.point.y - pose.position.y;
                if (step > (boat ? 1.23f : .38f) || step < -1.158f) continue;
                var candidate = hit.point + Vector3.up * .09f;
                if (InReach(pose, boat, candidate) && Room(root, pose, hit.point))
                {
                    exit = candidate;
                    return true;
                }
            }
            exit = default;
            return false;
        }
    }
}
