using System.Text.Json;

namespace Rf4.Ofcm.Api;

public sealed class FishContentDefinition
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false
    };

    public FishContentDefinition(
        string id,
        string fishKey,
        string displayName,
        string? scientificName = null,
        IReadOnlyList<string>? mapKeys = null,
        double weight = 1,
        long minWeightG = 0,
        long maxWeightG = 0,
        long trophyWeightG = 0,
        long trophyLineG = 0,
        long superTrophyLineG = 0,
        int rarity = 0,
        double lengthK = 0.0355,
        double lengthP = 1.0 / 3.0,
        IReadOnlyList<string>? modelAssetIds = null,
        IReadOnlyList<string>? baits = null,
        IReadOnlyDictionary<string, string>? properties = null)
    {
        Id = id;
        FishKey = fishKey;
        DisplayName = displayName;
        ScientificName = string.IsNullOrWhiteSpace(scientificName) ? null : scientificName.Trim();
        MapKeys = NormalizeValues(mapKeys);
        Weight = double.IsFinite(weight) && weight > 0 ? weight : 1;
        MinWeightG = Math.Max(0, minWeightG);
        MaxWeightG = Math.Max(0, maxWeightG);
        TrophyWeightG = Math.Max(0, trophyWeightG);
        TrophyLineG = Math.Max(0, trophyLineG);
        SuperTrophyLineG = Math.Max(0, superTrophyLineG);
        Rarity = Math.Clamp(rarity, 0, 2);
        LengthK = double.IsFinite(lengthK) && lengthK > 0 ? lengthK : 0.0355;
        LengthP = double.IsFinite(lengthP) && lengthP > 0 ? lengthP : 1.0 / 3.0;
        ModelAssetIds = NormalizeValues(modelAssetIds);
        Baits = NormalizeValues(baits);
        Properties = properties ?? new Dictionary<string, string>(StringComparer.Ordinal);
        DataJson = JsonSerializer.Serialize(new
        {
            fishKey,
            scientificName = ScientificName,
            mapKeys = MapKeys,
            weight = Weight,
            minWeightG = MinWeightG,
            maxWeightG = MaxWeightG,
            trophyWeightG = TrophyWeightG,
            trophyLineG = TrophyLineG,
            superTrophyLineG = SuperTrophyLineG,
            rarity = Rarity,
            lengthK = LengthK,
            lengthP = LengthP,
            modelAssetIds = ModelAssetIds,
            baits = Baits
        }, JsonOptions);
    }

    public string Id { get; }
    public string FishKey { get; }
    public string DisplayName { get; }
    public string? ScientificName { get; }
    public IReadOnlyList<string> MapKeys { get; }
    public double Weight { get; }
    public long MinWeightG { get; }
    public long MaxWeightG { get; }
    public long TrophyWeightG { get; }
    public long TrophyLineG { get; }
    public long SuperTrophyLineG { get; }
    public int Rarity { get; }
    public double LengthK { get; }
    public double LengthP { get; }
    public IReadOnlyList<string> ModelAssetIds { get; }
    public IReadOnlyList<string> Baits { get; }
    public IReadOnlyDictionary<string, string> Properties { get; }
    public string DataJson { get; }

    private static IReadOnlyList<string> NormalizeValues(IReadOnlyList<string>? values) =>
        values?
            .Select(value => value?.Trim())
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Cast<string>()
            .Distinct(StringComparer.Ordinal)
            .ToList() ?? new List<string>();
}
