using System.Text.Json;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

public sealed class ItemNumericIdBindingState
{
    public int Schema { get; init; } = 1;
    public string UpdatedUtc { get; init; } = string.Empty;
    public int NextCandidate { get; init; } = 1;
    public IReadOnlyList<ItemNumericIdBinding> Items { get; init; } = Array.Empty<ItemNumericIdBinding>();
    public IReadOnlyList<ItemNumericIdBinding> Inactive { get; init; } = Array.Empty<ItemNumericIdBinding>();
}

public sealed class ItemNumericIdBinding
{
    public string ContentId { get; init; } = string.Empty;
    public string SystemId { get; init; } = string.Empty;
    public int NumericId { get; init; }
    public int? CategoryId { get; init; }
    public string UpdatedUtc { get; init; } = string.Empty;
}

public sealed class ItemNumericIdAllocation
{
    public IReadOnlyDictionary<string, int> ByContentId { get; init; } =
        new Dictionary<string, int>(StringComparer.Ordinal);
    public IReadOnlyDictionary<string, int> BySystemId { get; init; } =
        new Dictionary<string, int>(StringComparer.Ordinal);
    public ItemNumericIdBindingState State { get; init; } = new();
    public IReadOnlyList<string> Messages { get; init; } = Array.Empty<string>();
}

public static class ItemNumericIdAllocator
{
    private const string StateRelativePath = ".ofcm/content/item-bindings.json";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static ItemNumericIdAllocation Allocate(
        string modsDirectory,
        IReadOnlyList<ItemContentDefinition> items,
        IReadOnlyCollection<int> usedNumericIds,
        IReadOnlyDictionary<string, int> existingCatalogIds)
    {
        var statePath = Path.Combine(
            Path.GetFullPath(modsDirectory),
            StateRelativePath.Replace('/', Path.DirectorySeparatorChar));
        var previous = Load(statePath);
        if (previous.Schema is not (1 or 2) || previous.Items == null || previous.Inactive == null)
            throw new InvalidDataException("Unsupported OFCM item binding state.");

        // Schema 1 kept disabled entries in Items and a high-water mark. Neither reserves a slot.
        var history = previous.Items.Concat(previous.Inactive).ToArray();
        var known = new Dictionary<string, ItemNumericIdBinding>(StringComparer.OrdinalIgnoreCase);
        var knownSystems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in history)
        {
            if (row == null || string.IsNullOrWhiteSpace(row.ContentId) || string.IsNullOrWhiteSpace(row.SystemId)
                || !known.TryAdd(row.ContentId, row) || !knownSystems.Add(row.SystemId))
                throw new InvalidDataException("Ambiguous OFCM item binding history.");
        }

        var active = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var systems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var bindings = new Dictionary<string, int>(StringComparer.Ordinal);
        var claimed = new HashSet<int>();
        var pending = new List<ItemContentDefinition>();
        var ordered = items.OrderBy(item => item.Id, StringComparer.Ordinal).ToArray();
        foreach (var item in ordered)
        {
            if (string.IsNullOrWhiteSpace(item.Id) || string.IsNullOrWhiteSpace(item.SystemId)
                || !active.Add(item.Id) || !systems.Add(item.SystemId))
                throw new InvalidDataException($"Duplicate or empty OFCM item identity: {item.Id}/{item.SystemId}");
            if (known.TryGetValue(item.Id, out var prior)
                ? prior.ContentId != item.Id || prior.SystemId != item.SystemId
                    || (prior.CategoryId.HasValue && prior.CategoryId != item.CategoryId)
                : knownSystems.Contains(item.SystemId))
                throw new InvalidDataException($"OFCM item identity changed: {item.Id}/{item.SystemId}");

            if (!existingCatalogIds.TryGetValue(item.SystemId, out var fixedId))
            {
                pending.Add(item);
                continue;
            }
            if (fixedId <= 0 || !claimed.Add(fixedId))
                throw new InvalidDataException($"Invalid or conflicting catalog ID: {fixedId}");
            bindings.Add(item.Id, fixedId);
        }

        // The game indexes a dense array. Reserve surviving assignments before filling any holes.
        long first = 1L + usedNumericIds.Concat(existingCatalogIds.Values).Append(0).Max();
        long end = first + pending.Count;
        if (end > int.MaxValue + 1L)
            throw new InvalidDataException("OFCM item numeric ID range exhausted.");
        var dynamicIds = new HashSet<string>(pending.Select(item => item.Id), StringComparer.Ordinal);
        foreach (var row in history)
        {
            if (dynamicIds.Contains(row.ContentId) && row.NumericId >= first && row.NumericId < end
                && claimed.Add(row.NumericId))
                bindings.Add(row.ContentId, row.NumericId);
        }
        var next = first;
        foreach (var item in pending)
        {
            if (bindings.ContainsKey(item.Id)) continue;
            while (claimed.Contains(checked((int)next))) next++;
            bindings.Add(item.Id, checked((int)next++));
        }

        var now = DateTime.UtcNow.ToString("O");
        var rows = ordered.Select(item => Binding(item, bindings[item.Id], now))
            .OrderBy(row => row.NumericId).ToArray();
        return new ItemNumericIdAllocation
        {
            ByContentId = bindings,
            BySystemId = rows.ToDictionary(row => row.SystemId, row => row.NumericId, StringComparer.Ordinal),
            Messages = rows.Select(row =>
            {
                var action = !dynamicIds.Contains(row.ContentId) ? "catalog"
                    : known.TryGetValue(row.ContentId, out var last) && last.NumericId == row.NumericId
                        ? "reused" : "allocated";
                return $"{action} contentId={row.ContentId} systemId={row.SystemId} numericId={row.NumericId}";
            }).ToArray(),
            State = new ItemNumericIdBindingState
            {
                Schema = 2,
                UpdatedUtc = now,
                NextCandidate = (int)Math.Min(end, int.MaxValue),
                Items = rows,
                Inactive = history.Where(row => !active.Contains(row.ContentId))
                    .OrderBy(row => row.ContentId, StringComparer.Ordinal).ToArray()
            }
        };
    }

    public static void Commit(string modsDirectory, ItemNumericIdBindingState state)
    {
        var path = Path.Combine(
            Path.GetFullPath(modsDirectory),
            StateRelativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(state, JsonOptions));
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static ItemNumericIdBinding Binding(ItemContentDefinition item, int numericId, string updatedUtc) =>
        new()
        {
            ContentId = item.Id,
            SystemId = item.SystemId,
            NumericId = numericId,
            CategoryId = item.CategoryId,
            UpdatedUtc = updatedUtc
        };

    private static ItemNumericIdBindingState Load(string path)
    {
        if (!File.Exists(path))
        {
            return new ItemNumericIdBindingState();
        }
        return JsonSerializer.Deserialize<ItemNumericIdBindingState>(File.ReadAllText(path), JsonOptions) ??
               throw new InvalidDataException($"Invalid item numeric ID binding state: {path}");
    }
}
