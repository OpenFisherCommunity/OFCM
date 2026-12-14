using System.Collections.ObjectModel;
using System.Text.Json;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

public sealed record MapSpawn(string PoiId, float X, float Y, float Z, float Yaw)
{
    internal static IReadOnlyDictionary<uint, MapSpawn> Parse(MapContentDefinition map, JsonElement data)
    {
        var bindings = new Dictionary<uint, MapSpawn>();
        var result = new ReadOnlyDictionary<uint, MapSpawn>(bindings);
        if (!data.TryGetProperty("spotSpawns", out var rows)) return result;
        if (string.IsNullOrWhiteSpace(map.AssetBundleFile) || rows.ValueKind != JsonValueKind.Array)
            throw Invalid("requires an independent scene bundle and an array of bindings");

        var points = map.PointsOfInterest.ToLookup(p => p.Id, StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty("spot", out var number) ||
                number.ValueKind != JsonValueKind.Number || !number.TryGetUInt32(out var spot) ||
                !row.TryGetProperty("poiId", out var target) || target.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(target.GetString()) ||
                row.EnumerateObject().Any(p => p.Name is not ("spot" or "poiId")))
                throw Invalid("expected an unsigned spot and a poiId");
            var id = target.GetString()!;
            var candidates = points[id];
            if (candidates.Count() != 1 || candidates.First().Kind != "spawn")
                throw Invalid($"spot {spot} must refer to one spawn POI '{id}'");
            var point = candidates.First();
            // The general POI reader supplies zeroes for incomplete vectors. Placement must not.
            using var doc = JsonDocument.Parse(point.DataJson);
            var position = Vector(doc.RootElement, "position", 3, id);
            var yaw = 0f;
            if (doc.RootElement.TryGetProperty("rotation", out _))
            {
                var q = Vector(doc.RootElement, "rotation", 4, id);
                // Project the rotated forward vector onto the horizontal plane to keep the player upright.
                double x = q[0], y = q[1], z = q[2], w = q[3];
                var forwardX = 2 * (x*z + w*y);
                var forwardZ = w*w + z*z - x*x - y*y;
                var norm = x*x + y*y + z*z + w*w;
                if (norm < 1e-12 || Math.Abs(forwardX) + Math.Abs(forwardZ) < 1e-6 * norm)
                    throw Invalid($"spawn '{id}' has no usable heading");
                yaw = (float)(Math.Atan2(forwardX, forwardZ) * 180 / Math.PI);
            }
            if (!bindings.TryAdd(spot, new MapSpawn(point.Id, position[0], position[1], position[2], yaw)))
                throw Invalid($"duplicate spot {spot}");
        }
        return result;

        InvalidDataException Invalid(string message) => new($"Map '{map.Id}' data.spotSpawns: {message}.");

        float[] Vector(JsonElement source, string key, int length, string id)
        {
            if (!source.TryGetProperty(key, out var vector) || vector.ValueKind != JsonValueKind.Array ||
                vector.GetArrayLength() != length) throw Invalid($"spawn '{id}' requires {length} {key} values");
            var values = new float[length];
            for (var i = 0; i < values.Length; i++)
                if (vector[i].ValueKind != JsonValueKind.Number || !vector[i].TryGetSingle(out values[i]) ||
                    !float.IsFinite(values[i])) throw Invalid($"spawn '{id}' has invalid {key}");
            return values;
        }
    }
}
