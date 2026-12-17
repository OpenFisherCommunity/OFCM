using System.Buffers.Binary;
using System.Text.Json;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

// Row zero faces -Z. Positive values are water depths; dry land stays
// negative. Matches islandGrid.sample on the server, including the diagonal.
public sealed class WaterDepthGrid
{
    private readonly short[] _cm;
    private readonly double _x, _z, _step;
    public int Width { get; }
    public int Height { get; }
    public double MaximumDepth { get; }

    private WaterDepthGrid(JsonElement grid, WaterChart bounds)
    {
        _x = grid.GetProperty("x").GetDouble();
        _z = grid.GetProperty("z").GetDouble();
        _step = grid.GetProperty("step").GetDouble();
        Width = grid.GetProperty("width").GetInt32();
        Height = grid.GetProperty("height").GetInt32();
        if (Width is < 2 or > 1025 || Height is < 2 or > 1025 ||
            !(_step is > 0 and <= 100) || !double.IsFinite(_x) || !double.IsFinite(_z) ||
            _x > bounds.X - bounds.Width / 2 || _x + (Width - 1) * _step < bounds.X + bounds.Width / 2 ||
            _z > bounds.Z - bounds.Height / 2 || _z + (Height - 1) * _step < bounds.Z + bounds.Height / 2)
            throw new InvalidDataException("Depth grid must cover the whole chart.");
        var samples = grid.GetProperty("depthCM").GetBytesFromBase64();
        if (samples.Length != 2 * Width * Height)
            throw new InvalidDataException("Depth grid requires signed 16-bit centimetres.");
        _cm = new short[Width * Height];
        for (var i = 0; i < _cm.Length; i++)
            _cm[i] = BinaryPrimitives.ReadInt16LittleEndian(samples.AsSpan(i * 2));
        MaximumDepth = _cm.Max() / 100.0;
    }

    public static WaterDepthGrid? Read(MapContentDefinition map, WaterChart chart)
    {
        if (!WaterRoutes.IsIndependent(map)) return null;
        using var doc = JsonDocument.Parse(map.DataJson);
        return doc.RootElement.GetProperty("waterRuntime").TryGetProperty("grid", out var grid)
            ? new WaterDepthGrid(grid, chart) : null;
    }

    public double Depth(double x, double z)
    {
        double u = (x - _x) / _step, v = (z - _z) / _step;
        if (!(u >= 0 && u <= Width - 1 && v >= 0 && v <= Height - 1))
            throw new ArgumentOutOfRangeException(nameof(x), "Point outside the depth grid.");
        int i = Math.Min((int)u, Width - 2), j = Math.Min((int)v, Height - 2);
        u -= i;
        v -= j;
        int k = i + j * Width;
        return ((1 - Math.Max(u, v)) * _cm[k] + Math.Max(u - v, 0) * _cm[k + 1] +
                Math.Max(v - u, 0) * _cm[k + Width] + Math.Min(u, v) * _cm[k + Width + 1]) / 100;
    }
}
