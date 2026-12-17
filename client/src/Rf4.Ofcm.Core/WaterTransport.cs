using System.Text.Json;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

// Scene-authored craft. No prefab path, runtime type or arbitrary script is
// accepted from a pack. Local coordinates are metres, forward is +Z.
public sealed record WaterVehicle(string Node, string Name, bool IsBoat, double X, double Z, double Yaw);

public static class WaterTransport
{
    // Keep the deck/exit inside the playable rectangle. Check the actual path
    // as well as the commanded direction: a reversing hull can still be sliding
    // towards a boundary. Allow the driver to steer back without dismounting.
    public static bool NeedsBrake(WaterChart chart, double x, double z,
        double vx, double vz, double requestX, double requestZ)
    {
        double speed=Math.Sqrt(vx*vx+vz*vz);
        double horizon=.24 + speed/8;
        bool NearEdge(double relative,double extent,double speedAlong,double intent)
        {
            double gap=extent/2-Math.Abs(relative);
            double outward=relative<0 ? -1 : 1;
            return (gap<=4.25 && intent*outward>.01) ||
                (speedAlong*outward>.13 && gap<=3.65+speedAlong*outward*horizon);
        }
        return NearEdge(x-chart.X,chart.Width,vx,requestX) ||
               NearEdge(z-chart.Z,chart.Height,vz,requestZ);
    }

    public static IReadOnlyList<WaterVehicle> Read(MapContentDefinition map, WaterChart bounds)
    {
        if (!WaterRoutes.IsIndependent(map)) return Array.Empty<WaterVehicle>();
        using var doc = JsonDocument.Parse(map.DataJson);
        if (!doc.RootElement.GetProperty("waterRuntime").TryGetProperty("transport", out var service))
            return Array.Empty<WaterVehicle>();
        if (service.GetProperty("version").GetInt32() != 1 ||
            service.GetProperty("vehicles").GetArrayLength() is <1 or >12)
            throw new InvalidDataException("Unsupported water transport plan.");
        var result = new List<WaterVehicle>();
        foreach (var entry in service.GetProperty("vehicles").EnumerateArray())
        {
            var node = entry.GetProperty("node").GetString() ?? "";
            var name = entry.GetProperty("name").GetString() ?? "";
            var x = entry.GetProperty("x").GetDouble();
            var z = entry.GetProperty("z").GetDouble();
            var yaw = entry.GetProperty("yaw").GetDouble();
            var boat = entry.GetProperty("kind").GetString() switch
            {
                "atv" => false, "skiff" => true,
                _ => throw new InvalidDataException("Unknown water vehicle type.")
            };
            if (node.Length is <1 or >48 || node.Any(c => !(c is >= 'a' and <= 'z' or >= 'A' and <= 'Z'
                    or >= '0' and <= '9' or '_' or '-')) || name.Length is <1 or >28 ||
                name.Any(c => char.IsControl(c) || c is '[' or ']' or '<' or '>') ||
                !bounds.Contains(x-4,z-4) || !bounds.Contains(x+4,z+4) || yaw is <0 or >=360 ||
                map.PointsOfInterest.Any(p => p.Id == node) ||
                result.Any(p => node == p.Node || Math.Pow(x-p.X,2) + Math.Pow(z-p.Z,2) < 16))
                throw new InvalidDataException("Invalid water vehicle placement: " + node);
            result.Add(new WaterVehicle(node,name,boat,x,z,yaw));
        }
        return result;
    }
}
