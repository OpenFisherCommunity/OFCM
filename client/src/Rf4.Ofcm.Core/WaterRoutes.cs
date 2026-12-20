using Rf4.Ofcm.Api;
using System.Text.Json;

namespace Rf4.Ofcm.Core;

/// <summary>Independent destinations own the profile level. Only additive trips have a host.</summary>
public static class WaterRoutes
{
    public static bool IsTrip(MapContentDefinition map) =>
        map.Properties.GetValueOrDefault("travelMode") == "additive" || IsIndependent(map);

    public static bool IsIndependent(MapContentDefinition map) =>
        MapRoutes.IsIndependent(map);

    public static string Location(MapContentDefinition map) =>
        string.IsNullOrWhiteSpace(map.ServerLocationKey) ? map.MapKey : map.ServerLocationKey;

    // A repair counter has no inventory. 21/3 and 21/4 carry this opaque
    // shop key, so a pending confirmation stays tied to the visited water.
    public static string WorkshopId(MapContentDefinition map, string point) =>
        "ofcm.workshop/" + map.Id + "/" + point;

    public sealed record ServicePlan(string PaperItemId, int MarketPercent);

    public static ServicePlan? Services(MapContentDefinition map)
    {
        if (!IsIndependent(map)) return null;
        using var doc = JsonDocument.Parse(map.DataJson);
        if (!doc.RootElement.GetProperty("waterRuntime").TryGetProperty("services", out var value)) return null;
        int rate = value.GetProperty("marketPercent").GetInt32();
        if (value.GetProperty("version").GetInt32() != 1 || rate is < 1 or > 500)
            throw new InvalidDataException("Unsupported water service plan.");
        return new ServicePlan(value.GetProperty("paperItemId").GetString() ?? "", rate);
    }

    public static WaterChart Describe(MapContentDefinition map)
    {
        // Keep the UTF-8 limit aligned with ofcmcontent.MaxMapContentDataBytes.
        if (System.Text.Encoding.UTF8.GetByteCount(map.DataJson) > 1024 * 1024)
            throw new InvalidDataException($"{map.Id}: map data exceeds 1 MiB.");
        if (!IsIndependent(map) || string.IsNullOrWhiteSpace(map.SceneAssetPath) ||
            string.IsNullOrWhiteSpace(map.ServerLocationKey) ||
            !string.Equals(Path.GetFileNameWithoutExtension(map.SceneAssetPath), map.SceneName, StringComparison.OrdinalIgnoreCase) ||
            !map.Properties.TryGetValue("chartAssetId", out var chart) || string.IsNullOrWhiteSpace(chart))
            throw new InvalidDataException("An independent water needs a scene path, location and chart.");
        if (map.MapKey != map.SceneName || !map.MapKey.StartsWith("level_", StringComparison.Ordinal) ||
            map.MapKey.Length is <= 6 or > 96 ||
            map.MapKey.Any(c => !(c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_' or '-')))
            throw new InvalidDataException("The level_ destination key must match its scene name.");
        if (map.Properties.TryGetValue("techniqueRatings", out var scores) &&
            (scores.Split(',') is not { Length: 4 } items ||
             items.Any(value => !int.TryParse(value, out var score) || score is < 0 or > 10)))
            throw new InvalidDataException("Provide four fishing ratings between 0 and 10.");
        using var doc = JsonDocument.Parse(map.DataJson);
        var root = doc.RootElement;
        var runtime = root.GetProperty("waterRuntime");
        var bounds = root.GetProperty("waterRects");
        if (bounds.GetArrayLength() != 1 || runtime.GetProperty("version").GetInt32() != 1 ||
            runtime.GetProperty("zones").GetArrayLength() is <1 or >128)
            throw new InvalidDataException("Unsupported water layout.");
        var box = bounds[0];
        var rect = new WaterChart(chart, box.GetProperty("x").GetDouble(), box.GetProperty("z").GetDouble(),
            box.GetProperty("sx").GetDouble(), box.GetProperty("sz").GetDouble());
        if (!rect.IsValid) throw new InvalidDataException($"{map.Id}: invalid chart size.");
        rect.CheckLayout(map.Id, runtime);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var point in map.PointsOfInterest)
        {
            if (!ids.Add(point.Id) || !rect.Contains(point.PositionX,point.PositionZ) ||
                point.PositionY is < -500 or > 1000 || point.Id.Contains('/'))
                throw new InvalidDataException("Invalid water landmark: " + point.Id);
        }
        var pos = root.GetProperty("spawn").GetProperty("position");
        if (pos.GetArrayLength()!=3 || !rect.Contains(pos[0].GetDouble(),pos[2].GetDouble()) ||
            !(pos[1].GetDouble() is >= -500 and <= 1000))
            throw new InvalidDataException("Landing outside the water chart.");
        return rect;
    }
}

public sealed record WaterChart(string AssetId, double X, double Z, double Width, double Height)
{
    internal bool IsValid => Math.Abs(X) <= 100000 && Math.Abs(Z) <= 100000 &&
        Width is > 0 and <= 5000 && Height is > 0 and <= 5000;

    // Mirror the server partition: rectangles may share an edge, not an interior.
    // Check both overlap and total area: a hole can exactly offset an overlap.
    internal void CheckLayout(string mapId, JsonElement runtime)
    {
        WaterChart Read(JsonElement row, string id, double? size = null)
        {
            var part = new WaterChart(id, row.GetProperty("x").GetDouble(), row.GetProperty("z").GetDouble(),
                size ?? row.GetProperty("sx").GetDouble(), size ?? row.GetProperty("sz").GetDouble());
            if (!part.IsValid || Math.Abs(X - part.X) * 2 + part.Width > Width ||
                Math.Abs(Z - part.Z) * 2 + part.Height > Height)
                throw new InvalidDataException($"{mapId}: '{id}' is outside the chart.");
            return part;
        }

        int land = 0;
        foreach (var name in new[] { "dryRects", "islands" })
        {
            if (!runtime.TryGetProperty(name, out var rows)) continue;
            if ((land += rows.GetArrayLength()) > 512)
                throw new InvalidDataException($"{mapId}: at most 512 land exclusions.");
            foreach (var row in rows.EnumerateArray())
                Read(row, name, name == "islands" ? row.GetProperty("radius").GetDouble() * 2 : null);
        }

        double area = 0;
        var zones = new List<WaterChart>();
        foreach (var row in runtime.GetProperty("zones").EnumerateArray())
        {
            var id = row.GetProperty("id").GetString() ?? "";
            var zone = Read(row, id);
            if (string.IsNullOrWhiteSpace(id) || System.Text.Encoding.UTF8.GetByteCount(id) > 64 ||
                row.GetProperty("depthM").GetDouble() is < .2 or > 300 || zones.Any(other => other.AssetId == id))
                throw new InvalidDataException($"{mapId}: invalid or duplicate zone '{id}'.");
            foreach (var other in zones)
                if (Math.Abs(other.X - zone.X) * 2 < other.Width + zone.Width &&
                    Math.Abs(other.Z - zone.Z) * 2 < other.Height + zone.Height)
                    throw new InvalidDataException($"{mapId}: zones '{id}' and '{other.AssetId}' overlap.");
            zones.Add(zone);
            area += zone.Width * zone.Height;
        }
        if (Math.Abs(area - Width * Height) > 1e-6)
            throw new InvalidDataException($"{mapId}: zones must cover the whole chart.");
    }

    public bool Contains(double x, double z) => Math.Abs(x-X)<=Width/2 && Math.Abs(z-Z)<=Height/2;

    public (double U,double V) Project(double x, double z) =>
        ((x-X)/Width+.5, (z-Z)/Height+.5);
}
