// Copy to an Editor directory in a Unity 2022.3 content project.
// This file has no runtime dependency and is never sent to the player.
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Ofcm.Authoring
{
    /// <summary>
    /// Static survey of flat docks in an independent water scene. Uses actual
    /// collision geometry and the front (+Z) of each service marker. Pass an
    /// entry on each disconnected dock that has a separately tested land route.
    /// </summary>
    public static class WaterSurvey
    {
#pragma warning disable CS0649 // JsonUtility DTOs, not Unity components.
        [Serializable] sealed class Rect { public float x, z, sx, sz; }
        [Serializable] sealed class Poi { public string id, kind; public float[] position; }
        [Serializable] sealed class Vehicle { public string node, kind; public float x, z, yaw; }
        [Serializable] sealed class Transport { public Vehicle[] vehicles; }
        [Serializable] sealed class Runtime { public Rect[] dryRects; public Transport transport; }
        [Serializable] sealed class Data { public Runtime waterRuntime; public Poi[] pointsOfInterest; }
#pragma warning restore CS0649

        const int Grid = 4; // samples per metre
        const QueryTriggerInteraction Ignore = QueryTriggerInteraction.Ignore;

        static Vector2Int Cell(Vector3 p) =>
            new Vector2Int(Mathf.RoundToInt(p.x * Grid), Mathf.RoundToInt(p.z * Grid));

        static Vector3 Feet(Vector2Int key, float deck) =>
            new Vector3((float)key.x / Grid, deck, (float)key.y / Grid);

        static IEnumerable<Vector2Int> Samples(IEnumerable<Rect> rectangles)
        {
            foreach (var r in rectangles)
            {
                if (r == null || !(r.sx > 0 && r.sz > 0) ||
                    !(Mathf.Abs(r.x) + r.sx < 1e6f && Mathf.Abs(r.z) + r.sz < 1e6f))
                    throw new InvalidOperationException("Invalid dock bounds");
                var x0 = Mathf.CeilToInt((r.x - r.sx * .5f) * Grid);
                var x1 = Mathf.FloorToInt((r.x + r.sx * .5f) * Grid);
                var z0 = Mathf.CeilToInt((r.z - r.sz * .5f) * Grid);
                var z1 = Mathf.FloorToInt((r.z + r.sz * .5f) * Grid);
                for (int z = z0; z <= z1; z++)
                    for (int x = x0; x <= x1; x++)
                        yield return new Vector2Int(x, z);
            }
        }

        // The floor must actually belong to this map. An open test scene or
        // an editor helper plane must not provide a bridge across open water.
        static bool Clear(Transform root, Vector3 p, float radius)
        {
            var up = Vector3.up;
            return Physics.Raycast(p + up * .23f, Vector3.down, out var hit, .27f, ~0, Ignore) &&
                hit.transform.IsChildOf(root) && Mathf.Abs(hit.point.y - p.y) <= .021f &&
                !Physics.CheckCapsule(p + up * (radius + .04f), p + up * 1.55f, radius, ~0, Ignore);
        }

        static Dictionary<Vector2Int, int> Walk(HashSet<Vector2Int> clear, IEnumerable<Vector3> entries)
        {
            var reached = new Dictionary<Vector2Int, int>();
            var queue = new Queue<Vector2Int>();
            foreach (var p in entries)
            {
                var key = Cell(p);
                if (!clear.Contains(key)) throw new InvalidOperationException($"Blocked landing at {p}");
                if (reached.TryAdd(key, 0)) queue.Enqueue(key);
            }
            var moves = new[] { Vector2Int.up, Vector2Int.down, Vector2Int.left, Vector2Int.right };
            while (queue.Count > 0)
            {
                var key = queue.Dequeue();
                foreach (var dir in moves)
                {
                    var next = key + dir;
                    if (clear.Contains(next) && reached.TryAdd(next, reached[key] + 1)) queue.Enqueue(next);
                }
            }
            return reached;
        }

        static IEnumerable<string> Inspect(Transform root, Poi poi, float deck, Dictionary<Vector2Int, int> paths)
        {
            var marker = root.Find(poi.id);
            if (!marker || !marker.gameObject.activeInHierarchy || poi.position?.Length != 3 ||
                Vector3.Distance(marker.position, new Vector3(poi.position[0], poi.position[1], poi.position[2])) > .1f)
                throw new InvalidOperationException($"Missing or misplaced marker {poi.id}");
            var target = marker.position;
            target.y = deck;
            var best = float.MaxValue;
            var distance = float.MaxValue;
            foreach (var pair in paths)
            {
                var gap = (Feet(pair.Key, deck) - target).sqrMagnitude;
                if (gap < best || gap == best && pair.Value < distance)
                {
                    distance = pair.Value;
                    best = gap;
                }
            }
            Debug.Log($"WALK {poi.id} path={distance / Grid:F2}m nearest={Mathf.Sqrt(best):F3}m");
            if (best > .83f * .83f) yield return $"{poi.id} has no approach within 83 cm";
            if (poi.kind != "shop" && poi.kind != "market" && poi.kind != "workshop") yield break;

            if (Vector3.Dot(marker.up, Vector3.up) < .999f ||
                (marker.lossyScale - Vector3.one).sqrMagnitude > .0001f)
                yield return $"{poi.id} requires an upright, unit-scale interaction marker";

            // Match IslandWorld.BindCounters' 1.32 x 2.2 x .32 m volume.
            // Six standing positions with a clear sight line to the front.
            for (var side = -1; side <= 1; side++)
                foreach (var reach in new[] { 1.25f, 1.75f })
                {
                    var p = target + marker.rotation * new Vector3(.45f * side, 0, reach);
                    var eye = p + Vector3.up * 1.55f;
                    var window = marker.TransformPoint(0, 1.056f, .16f);
                    if (!paths.ContainsKey(Cell(p)) || !Clear(root, p, .318f) ||
                        Physics.Linecast(eye, window, ~0, Ignore))
                        yield return $"{poi.id} obstructed at {p}";
                }
            Debug.Log($"COUNTER_STOPS {poi.id} probes=6");
        }

        static void Stations(Transform root, Vehicle[] fleet, Dictionary<Vector2Int, int> paths, float deckY)
        {
            foreach (var v in fleet)
            {
                var pose = root.Find(v.node);
                bool boat = v.kind == "skiff";
                if (!pose || pose.gameObject.activeSelf ||
                    (pose.lossyScale - Vector3.one).sqrMagnitude > .0001f ||
                    Mathf.Abs(pose.position.x - v.x) > .03f || Mathf.Abs(pose.position.z - v.z) > .03f ||
                    Mathf.Abs(Mathf.DeltaAngle(pose.eulerAngles.y, v.yaw)) > .1f ||
                    (!boat && v.kind != "atv"))
                    throw new InvalidOperationException($"Invalid parked vehicle {v.node}");
                Water.WaterFixtures.Check(pose.Find(Water.WaterFixtures.Vehicle), true);
                if (!Water.WaterLanding.TryExit(root, pose, boat, out var exit))
                    throw new InvalidOperationException($"No supported dismount for {v.node}");
                if (boat && Mathf.Abs(exit.y - deckY - .09f) <= .022f && !paths.ContainsKey(Cell(exit)))
                    throw new InvalidOperationException($"Disconnected berth for {v.node} at {exit}");
                Debug.Log($"WATER_PARK {v.node} exit={exit} reboard=1");
            }
        }

        /// <summary>Run after scene save/reload with the map root active.</summary>
        public static void Check(Transform root, string mapDataJson, float deckY,
            Vector3 spawn, params Vector3[] otherDocks)
        {
            var data = JsonUtility.FromJson<Data>(mapDataJson);
            var rectangles = data?.waterRuntime?.dryRects;
            if (!root || !root.gameObject.activeInHierarchy || rectangles == null || data.pointsOfInterest == null)
                throw new InvalidOperationException("Survey requires a loaded water scene and map data.");
            Water.WaterFixtures.Check(root.Find(Water.WaterFixtures.Quay), false);
            Physics.SyncTransforms();
            var cells = new HashSet<Vector2Int>();
            int n = 0;
            foreach (var key in Samples(rectangles))
            {
                if (++n > 4000000) throw new InvalidOperationException("Survey exceeds four million samples");
                cells.Add(key);
            }
            var clear = new HashSet<Vector2Int>(cells.Where(c => Clear(root, Feet(c, deckY), .29f)));
            var paths = Walk(clear, otherDocks.Prepend(spawn));
            var fleet = data.waterRuntime.transport?.vehicles;
            if (fleet != null) Stations(root, fleet, paths, deckY);
            var errors = data.pointsOfInterest.SelectMany(p => Inspect(root, p, deckY, paths)).ToList();
            if (errors.Count > 0)
                throw new InvalidOperationException("Dock survey: " + string.Join(", ", errors.Take(15)));
            Debug.Log($"WALK_OK points={data.pointsOfInterest.Length} cells={paths.Count} obstructed={cells.Count - clear.Count}");
        }
    }
}
