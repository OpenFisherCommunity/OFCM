using System.Collections.ObjectModel;
using System.Text.Json;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

public sealed record FishModelBinding(string Owner, string FishKey, string DisplayName, string CardId,
    FishModelRecord Model, IReadOnlyList<string> MapKeys);

/// <summary>The active client's validated model bindings. Also available on the individual OfcmHost.</summary>
public sealed class FishModelCatalog
{
    private static FishModelCatalog? _current;
    public static FishModelCatalog? Current => Volatile.Read(ref _current);
    public IReadOnlyDictionary<string, FishModelBinding> Entries { get; }

    internal FishModelCatalog(Dictionary<string, FishModelBinding> rows) =>
        Entries = new ReadOnlyDictionary<string, FishModelBinding>(rows);
    internal void Publish() => Interlocked.Exchange(ref _current, this);
    internal void Withdraw() => Interlocked.CompareExchange(ref _current, null, this);
}

internal sealed class FishModelPlan
{
    private readonly Dictionary<string, FishModelBinding> _bindings = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ModManifest> _owners = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _locations = new(StringComparer.Ordinal);
    private readonly List<FishContentDefinition> _fish = new();
    private readonly Dictionary<string, List<JsonElement>> _cards = new(StringComparer.Ordinal);
    private static string Text(JsonElement row, string key) =>
        row.ValueKind == JsonValueKind.Object && row.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()! : "";

    internal void Collect(string? type, JsonElement row, string source)
    {
        if (type == "fish" && row.TryGetProperty("properties", out var props) && Text(props, "fishCatalog") == "1")
            _fish.Add(ContentFileLoader.ParseFish(Text(row, "id"), Text(row, "displayName"), row, source));
        if (type != "item" || !row.TryGetProperty("categoryId", out var cat) || cat.ValueKind != JsonValueKind.Number ||
            !cat.TryGetInt32(out var category) || category != 78 || !row.TryGetProperty("configFields", out var fields)) return;
        string key = Text(fields, "okppoalfakf");
        if (!_cards.TryGetValue(key, out var list)) _cards[key] = list = new();
        list.Add(row.Clone());
    }

    internal void AddMap(ModManifest owner, MapContentDefinition map)
    {
        var props = ContentRegistry.BuildMapProperties(map);
        if (props.GetValueOrDefault("fishSource") == "packages" && map.FishRoster.Count != 0)
            throw new InvalidDataException($"Map '{map.Id}' declares both fish packs and a manual roster.");
        var key = props.GetValueOrDefault("serverLocationKey");
        _locations[string.IsNullOrEmpty(key) ? map.MapKey : key] = owner.Id;
    }

    internal void FinishOwner(ModManifest manifest)
    {
        try
        {
            if (_fish.Count == 0) return;
            var path = PathSafety.ResolveExistingFile(manifest.DirectoryPath, "client/fauna.bin", "fish archive");
            var index = FishModelArchive.Index(path);
            _owners[manifest.Id] = manifest;
            foreach (var f in _fish)
            {
                string modelId = f.Properties.GetValueOrDefault("modelId") ?? "";
                if (!f.Id.StartsWith(manifest.Id + ".", StringComparison.Ordinal) ||
                    !FishModelArchive.ValidKey(f.FishKey) || !index.TryGetValue(modelId, out var model) ||
                    model.ModelId != modelId || string.IsNullOrWhiteSpace(f.DisplayName))
                    throw new InvalidDataException($"Invalid fish or missing model '{f.FishKey}' / '{modelId}'.");
                if (!(f.MinWeightG > 0 && f.MinWeightG < f.TrophyWeightG && f.TrophyWeightG < f.TrophyLineG &&
                    f.TrophyLineG < f.SuperTrophyLineG && f.SuperTrophyLineG <= f.MaxWeightG &&
                    f.LengthK > 0 && f.LengthP > 0 && f.Weight > 0 && double.IsFinite(f.Weight) && f.Rarity is >= 0 and <= 2))
                    throw new InvalidDataException($"Invalid weight or length profile '{f.FishKey}'.");
                if (f.MapKeys.Count == 0 || f.MapKeys.Distinct(StringComparer.Ordinal).Count() != f.MapKeys.Count ||
                    !FishModelArchive.ValidKey(f.Properties.GetValueOrDefault("referenceSpecies") ?? "") ||
                    string.IsNullOrWhiteSpace(f.Properties.GetValueOrDefault("waters")) ||
                    f.Properties.GetValueOrDefault("stratum")?.Length != 1 || f.Properties.GetValueOrDefault("feeding")?.Length != 1)
                    throw new InvalidDataException($"Invalid fish habitat '{f.FishKey}'.");
                if (!_cards.TryGetValue(f.FishKey, out var cards) || cards.Count != 1)
                    throw new InvalidDataException($"Expected one card for '{f.FishKey}'.");
                var card = cards[0];
                string id = Text(card, "systemId");
                if (!FishModelArchive.ValidKey(id) || !Text(card, "id").StartsWith(manifest.Id + ".", StringComparison.Ordinal) ||
                    !card.TryGetProperty("serverAttributes", out var attrs) || Text(attrs, "okppoalfakf") != f.FishKey ||
                    Text(attrs, "chfafilgifj") != id)
                    throw new InvalidDataException($"Invalid card '{id}' for '{f.FishKey}'.");
                if (!_bindings.TryAdd(f.FishKey, new(manifest.Id, f.FishKey, f.DisplayName, id, model,
                    Array.AsReadOnly(f.MapKeys.ToArray()))))
                    throw new InvalidDataException($"Duplicate fish key '{f.FishKey}'.");
            }
        }
        finally { ResetOwner(); }
    }

    internal void ResetOwner() { _fish.Clear(); _cards.Clear(); }

    internal void CheckMaps(List<OfcmIssue> issues)
    {
        foreach (var row in _bindings.Values)
            foreach (var key in row.MapKeys)
                if (!_locations.TryGetValue(key, out var owner) ||
                    owner != row.Owner && !_owners[row.Owner].Dependencies.Contains(owner, StringComparer.Ordinal))
                    issues.Add(new OfcmIssue("fish-registration", $"Unknown map or missing dependency '{key}' for '{row.FishKey}'.", row.Owner));
    }

    internal FishModelCatalog ForLoaded(IEnumerable<string> loaded)
    {
        var active = loaded.ToHashSet(StringComparer.Ordinal);
        return new FishModelCatalog(_bindings.Values.Where(x => active.Contains(x.Owner) &&
            x.MapKeys.All(k => active.Contains(_locations[k]))).ToDictionary(x => x.FishKey, StringComparer.Ordinal));
    }
}
