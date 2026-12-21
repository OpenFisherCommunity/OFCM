using UnityEngine;

namespace Ofcm.Water
{
    // Shared by the editor dock survey and the 25034 player adapter.
    internal static class WaterLanding
    {
        // 25034's generated interop marks the named enum constant as null.
        const QueryTriggerInteraction Ignore = (QueryTriggerInteraction)1;
        static readonly float[] Along = { 0f, .96f, -1.18f };
        static readonly float[] AlongLong = { 0f, .96f, -1.18f, 2.05f, -2.22f, 2.94f, -3.18f };
        static readonly float[] Across = { 1.44f, -1.44f, 2.22f, -2.22f, 2.94f, -2.94f };
        static readonly float[] Ends = { 2.48f, -2.48f, 3.1f, -3.1f };
        static readonly float[] EndsLong = { 3.84f, -4.18f, 4.4f, -4.76f, 4.98f, -5.27f };
        static readonly float[] EndOffsets = { 0f, .84f, -.84f };
        static readonly Vector3[] Edges = {
            new Vector3(.31f,0,0), new Vector3(-.31f,0,0),
            new Vector3(0,0,.31f), new Vector3(0,0,-.31f)
        };

        // Measure from the hull in the horizontal plane. Waves must not
        // turn the distance to a quay into a vertical step at the bow.
        internal static bool InReach(Transform pose, bool boat, Vector3 p)
        {
            var offset = p - pose.position;
            if (Mathf.Abs(offset.y) >= 1.8f) return false;
            offset.y = 0;
            if (offset.sqrMagnitude < (boat ? 10.89f : 5.76f)) return true;
            if (!boat || !pose.Find("BowDeck")) return false;
            var right = Vector3.Cross(Vector3.up, pose.forward).normalized;
            float x = Vector3.Dot(offset, right);
            float z = Vector3.Dot(offset, Vector3.Cross(right, Vector3.up));
            float end = z - Mathf.Clamp(z, -3f, 2.7f);
            return x*x + end*end < 6.25f;
        }

        static bool Support(Transform root, Transform pose, Vector3 p, float height, out RaycastHit hit) =>
            Physics.Raycast(p + Vector3.up * height, Vector3.down, out hit, height + 1.7f, -1, Ignore) &&
            hit.normal.y >= .79f && hit.point.y >= .08f && !hit.collider.attachedRigidbody &&
            hit.transform.IsChildOf(root) && !hit.transform.IsChildOf(pose);

        // A bollard cap or the last few cm of a plank can pass the centre
        // ray. Require footing across the walker's width and room to stand.
        static bool Room(Transform root, Transform pose, Vector3 basePoint)
        {
            foreach (var edge in Edges)
                if (!Support(root, pose, basePoint + edge, .38f, out var hit) ||
                    Mathf.Abs(hit.point.y - basePoint.y) > .214f) return false;
            return Clear(basePoint);
        }

        static bool Clear(Vector3 feet) =>
            !Physics.CheckCapsule(feet + Vector3.up * .4f, feet + Vector3.up * 1.64f, .32f, -1, Ignore);

        // Use the same capsule as Room along the entire crossing. CheckCapsule
        // is available in the 25034 bindings and also catches initial overlap.
        // Leave space for the player's own collider at the starting point.
        static bool ClearPath(Vector3 observer, Vector3 target, Vector3 direction, float distance)
        {
            observer.y = Mathf.Max(observer.y, target.y);
            for (float d = .72f; d < distance; d += .16f)
                if (!Clear(observer + direction * d)) return false;
            return true;
        }

        internal static bool TryExit(Transform root, Transform pose, bool boat, out Vector3 exit) =>
            TryExit(root, pose, boat, pose.position, Vector3.zero, out exit);

        // A zero view is the undirected editor survey / motorcycle exit.
        // In game, only offer a berth in the player's field of view.
        internal static bool TryExit(Transform root, Transform pose, bool boat, Vector3 observer,
            Vector3 view, out Vector3 exit)
        {
            var origin = pose.position;
            var right = Vector3.Cross(Vector3.up, pose.forward).normalized;
            var ahead = Vector3.Cross(right, Vector3.up);
            bool large = boat && pose.Find("BowDeck");
            bool directed = view.sqrMagnitude > .001f;
            view.y = 0;
            view = view.normalized;
            float best = float.MaxValue;
            Vector3 chosen = default;

            bool Probe(float x, float z)
            {
                var target = origin + right*x + ahead*z;
                var delta = target - observer;
                delta.y = 0;
                var direction = delta.normalized;
                float alignment = Vector3.Dot(direction, view);
                if (directed && alignment < .72f) return false;
                float score = delta.sqrMagnitude + (1f - alignment)*15f;
                if (score >= best || !Support(root, pose, target, 1.9f, out var hit)) return false;
                float step = hit.point.y - origin.y;
                if (step > (boat ? 1.55f : .38f) || step < -1.158f) return false;
                var candidate = hit.point + Vector3.up * .09f;
                if (!InReach(pose, boat, candidate) || !Room(root, pose, hit.point)) return false;
                if (boat && !ClearPath(observer, hit.point, direction, delta.magnitude)) return false;
                chosen = candidate;
                best = score;
                return !directed;
            }

            foreach (float along in large ? AlongLong : Along)
            foreach (float side in Across)
                if (Probe(side, along)) { exit = chosen; return true; }
            if (boat)
                foreach (float end in large ? EndsLong : Ends)
                foreach (float offset in EndOffsets)
                    if (Probe(offset, end)) { exit = chosen; return true; }
            exit = chosen;
            return best < float.MaxValue;
        }
    }
}
