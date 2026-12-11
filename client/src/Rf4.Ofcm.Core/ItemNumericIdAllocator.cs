using System.Text.Json;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

public sealed class ItemNumericIdBindingState
{
    public int Schema { get; init; } = 1;
    public string UpdatedUtc { get; init; } = string.Empty;
    public int NextCandidate { get; init; } = 1;
    public IReadOnlyList<ItemNumericIdBinding> Items { get; init; } = Array.Empty<ItemNumericIdBinding>();
}

public sealed class ItemNumericIdBinding
{
    public string ContentId { get; init; } = string.Empty;
    public string SystemId { get; init; } = string.Empty;
    public int NumericId { get; init; }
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
        var byContent = previous.Items.ToDictionary(row => row.ContentId, StringComparer.Ordinal);
        var bySystem = previous.Items
            .GroupBy(row => row.SystemId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.OrderBy(row => row.NumericId).First(), StringComparer.Ordinal);
        var used = new HashSet<int>(usedNumericIds.Where(id => id > 0));
        var next = Math.Max(
            1,
            Math.Max(
                previous.NextCandidate,
                Math.Max(
                    used.Count == 0 ? 0 : used.Max(),
                    previous.Items.Count == 0 ? 0 : previous.Items.Max(row => row.NumericId)) + 1));
        var bindings = new Dictionary<string, int>(StringComparer.Ordinal);
        var bySystemResult = new Dictionary<string, int>(StringComparer.Ordinal);
        var now = DateTime.UtcNow.ToString("O");
        var messages = new List<string>();

        foreach (var item in items
                     .OrderBy(item => item.Id, StringComparer.Ordinal)
                     .ThenBy(item => item.SystemId, StringComparer.Ordinal))
        {
            if (existingCatalogIds.TryGetValue(item.SystemId, out var existingNumericId))
            {
                bindings[item.Id] = existingNumericId;
                bySystemResult[item.SystemId] = existingNumericId;
                used.Add(existingNumericId);
                byContent[item.Id] = Binding(item, existingNumericId, now);
                bySystem[item.SystemId] = byContent[item.Id];
                continue;
            }

            var reusable = byContent.TryGetValue(item.Id, out var contentBinding)
                ? contentBinding
                : bySystem.GetValueOrDefault(item.SystemId);
            int numericId;
            if (reusable is not null && reusable.NumericId > 0 && !used.Contains(reusable.NumericId))
            {
                numericId = reusable.NumericId;
                messages.Add($"reused contentId={item.Id} systemId={item.SystemId} numericId={numericId}");
            }
            else
            {
                numericId = AllocateFree(used, ref next);
                messages.Add($"allocated contentId={item.Id} systemId={item.SystemId} numericId={numericId}");
            }

            used.Add(numericId);
            bindings[item.Id] = numericId;
            bySystemResult[item.SystemId] = numericId;
            byContent[item.Id] = Binding(item, numericId, now);
            bySystem[item.SystemId] = byContent[item.Id];
            next = Math.Max(next, numericId + 1);
        }

        return new ItemNumericIdAllocation
        {
            ByContentId = bindings,
            BySystemId = bySystemResult,
            Messages = messages,
            State = new ItemNumericIdBindingState
            {
                UpdatedUtc = now,
                NextCandidate = Math.Max(next, byContent.Values.Select(row => row.NumericId).DefaultIfEmpty(0).Max() + 1),
                Items = byContent.Values
                    .OrderBy(row => row.NumericId)
                    .ThenBy(row => row.ContentId, StringComparer.Ordinal)
                    .ToArray()
            }
        };
    }

    public static void Commit(string modsDirectory, ItemNumericIdBindingState state)
    {
        var path = Path.Combine(
            Path.GetFullPath(modsDirectory),
            StateRelativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(state, JsonOptions));
        File.Move(temporary, path, overwrite: true);
    }

    private static ItemNumericIdBinding Binding(ItemContentDefinition item, int numericId, string updatedUtc) =>
        new()
        {
            ContentId = item.Id,
            SystemId = item.SystemId,
            NumericId = numericId,
            UpdatedUtc = updatedUtc
        };

    private static int AllocateFree(HashSet<int> used, ref int next)
    {
        while (used.Contains(next))
        {
            next++;
        }
        return next++;
    }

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
