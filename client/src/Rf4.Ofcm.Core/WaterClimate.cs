using System.Text.Json;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

// A cycle is indexed by the game day, not by the local date or time of arrival.
// Authors can provide a short repeating cycle or up to a month of hourly data.
public sealed class WaterClimate
{
    public readonly record struct Hour(float AirC, float Clouds, float Rain, float Thunder,
        float WindKph, int Direction, float Fog, int Water)
    {
        public int Sky => Thunder > .01f ? 5 : Rain > .5f ? 4 : Rain > .01f ? 3 :
            Clouds > .3f ? 2 : Clouds > .1f ? 1 : 0;
    }

    private readonly Hour[] _cycle;
    private WaterClimate(Hour[] cycle) => _cycle = cycle;
    public Hour At(int day, int hour)
    {
        if (hour is < 0 or > 23) throw new ArgumentOutOfRangeException(nameof(hour));
        int length = _cycle.Length / 24;
        return _cycle[((day % length + length) % length) * 24 + hour];
    }

    public (int Sky, float AirC, float WindKph, int Water) Forecast(int day)
    {
        var first = At(day, 0);
        int sky = first.Sky;
        float high = first.AirC, wind = first.WindKph;
        for (int i = 1; i < 24; i++)
        {
            var h = At(day, i);
            high = Math.Max(high, h.AirC);
            wind = Math.Max(wind, h.WindKph);
            sky = Math.Max(sky, h.Sky);
        }
        return (sky, high, wind, At(day, 12).Water);
    }

    public static WaterClimate? Read(MapContentDefinition map)
    {
        if (!WaterRoutes.IsIndependent(map)) return null;
        using var doc = JsonDocument.Parse(map.DataJson);
        var runtime = doc.RootElement.GetProperty("waterRuntime");
        if (!runtime.TryGetProperty("climate", out var value)) return null;
        var hours = value.GetProperty("hours");
        int count = hours.GetArrayLength();
        if (value.GetProperty("version").GetInt32() != 1 || count is < 24 or > 744 || count % 24 != 0)
            throw new InvalidDataException("Expected 1-31 complete days of water climate.");
        var cycle = new Hour[count];
        for (int i = 0; i < count; i++)
        {
            var row = hours[i];
            if (row.GetArrayLength() != 8) throw new InvalidDataException("Expected 8 fields in climate hour " + i);
            var h = new Hour(row[0].GetSingle(), row[1].GetSingle(), row[2].GetSingle(), row[3].GetSingle(),
                row[4].GetSingle(), row[5].GetInt32(), row[6].GetSingle(), row[7].GetInt32());
            if (h.AirC is < -60 or > 60 || h.Clouds is < 0 or > 1 || h.Rain is < 0 or > 1 ||
                h.Thunder is < 0 or > 1 || h.WindKph is < 0 or > 180 || h.Direction is < 0 or > 8 ||
                h.Fog is < 0 or > 1 || h.Water is < 0 or > 3)
                throw new InvalidDataException("Invalid conditions in climate hour " + i);
            cycle[i] = h;
        }
        return new WaterClimate(cycle);
    }
}
