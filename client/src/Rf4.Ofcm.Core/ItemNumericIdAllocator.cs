using System.Text.Json;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

public sealed class ItemNumericIdBindingState
{
    internal string? PreviousHash { get; init; }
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
        var bytes = File.Exists(statePath) ? File.ReadAllBytes(statePath) : null;
        var previous = bytes == null ? new ItemNumericIdBindingState() :
            JsonSerializer.Deserialize<ItemNumericIdBindingState>(bytes, JsonOptions)
            ?? throw new InvalidDataException($"Invalid item bindings: {statePath}");
        if (previous.Schema != 1 || previous.Items == null ||
            previous.Items.Any(row => row == null || string.IsNullOrWhiteSpace(row.ContentId) ||
                string.IsNullOrWhiteSpace(row.SystemId) || row.NumericId <= 0) ||
            previous.Items.DistinctBy(row => row.ContentId).Count() != previous.Items.Count)
            throw new InvalidDataException($"Invalid item bindings: {statePath}");
        var byContent = previous.Items.ToDictionary(row => row.ContentId, StringComparer.Ordinal);
        var contentIds = new HashSet<string>(StringComparer.Ordinal);
        var systemIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            if (!contentIds.Add(item.Id))
                throw new InvalidDataException($"Duplicate item content ID '{item.Id}'.");
            if (!systemIds.TryAdd(item.SystemId, item.Id))
                throw new InvalidDataException($"Item systemId '{item.SystemId}' claimed by '{systemIds[item.SystemId]}' and '{item.Id}'.");
        }
        // Reserve the entire live catalog and inactive bindings before considering new claims.
        var used = new HashSet<int>(usedNumericIds.Where(id => id > 0));
        var catalog = new Dictionary<int, string>();
        foreach (var pair in existingCatalogIds)
        {
            if (pair.Value <= 0 || !catalog.TryAdd(pair.Value, pair.Key))
                throw new InvalidDataException($"Invalid or duplicate live item ID {pair.Value} for '{pair.Key}'.");
            used.Add(pair.Value);
        }
        var reserved = new HashSet<int>(used);
        reserved.UnionWith(previous.Items.Select(row => row.NumericId));
        var max = reserved.DefaultIfEmpty(0).Max();
        var next = Math.Max(1, Math.Max(previous.NextCandidate, max == int.MaxValue ? 1 : max + 1));
        var bindings = new Dictionary<string, int>(StringComparer.Ordinal);
        var bySystemResult = new Dictionary<string, int>(StringComparer.Ordinal);
        var now = DateTime.UtcNow.ToString("O");
        var messages = new List<string>();

        // A live assignment supersedes an obsolete reservation, even for a disabled owner.
        foreach (var row in previous.Items)
        {
            if (catalog.TryGetValue(row.NumericId, out var live) &&
                (!systemIds.TryGetValue(live, out var owner) || owner != row.ContentId))
            {
                byContent.Remove(row.ContentId);
                messages.Add($"retired contentId={row.ContentId} numericId={row.NumericId} live={live}");
            }
        }
        foreach (var group in byContent.Values.GroupBy(row => row.NumericId))
            if (group.Count() > 1)
                throw new InvalidDataException($"Ambiguous persisted item ID {group.Key}: {string.Join(", ", group.Select(r => r.ContentId))}.");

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
                continue;
            }

            var reusable = byContent.GetValueOrDefault(item.Id);
            int numericId;
            if (reusable is not null && reusable.NumericId > 0 && !used.Contains(reusable.NumericId))
            {
                numericId = reusable.NumericId;
                messages.Add($"reused contentId={item.Id} systemId={item.SystemId} numericId={numericId}");
            }
            else
            {
                numericId = AllocateFree(reserved, ref next);
                reserved.Add(numericId);
                messages.Add($"allocated contentId={item.Id} systemId={item.SystemId} numericId={numericId}");
            }

            used.Add(numericId);
            bindings[item.Id] = numericId;
            bySystemResult[item.SystemId] = numericId;
            byContent[item.Id] = Binding(item, numericId, now);
        }

        return new ItemNumericIdAllocation
        {
            ByContentId = bindings,
            BySystemId = bySystemResult,
            Messages = messages,
            State = new ItemNumericIdBindingState
            {
                UpdatedUtc = now,
                PreviousHash = bytes == null ? null : Hash(bytes),
                NextCandidate = next,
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
        using var guard = File.Open(path + ".lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
        var current = File.Exists(path) ? Hash(File.ReadAllBytes(path)) : null;
        if (current != state.PreviousHash)
            throw new IOException("Item bindings changed after allocation. Replan before committing.");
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
            UpdatedUtc = updatedUtc
        };

    private static int AllocateFree(HashSet<int> used, ref int next)
    {
        var first = next;
        do
        {
            var candidate = next;
            next = next == int.MaxValue ? 1 : next + 1;
            if (!used.Contains(candidate)) return candidate;
        }
        while (next != first);
        throw new InvalidOperationException("No free positive Int32 item IDs remain.");
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
}
