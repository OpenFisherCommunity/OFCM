using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

/// <summary>Order configuration creation only. Numeric reservations remain independent of templates.</summary>
public static class ItemTemplateOrder
{
    public static IReadOnlyList<ItemContentDefinition> Build(IEnumerable<ItemContentDefinition> items) =>
        Plan(items, (_, message) => throw new InvalidDataException(message));

    internal static IReadOnlyList<ItemContentDefinition> Plan(IEnumerable<ItemContentDefinition> items,
        Action<IReadOnlyList<ItemContentDefinition>, string> reportCycle)
    {
        var bySystem = items.ToDictionary(item => item.SystemId, StringComparer.Ordinal);
        var ordered = new List<ItemContentDefinition>();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        // Each item has at most one parent. Follow the chain iteratively to handle deep packs.
        foreach (var start in bySystem.Values.OrderBy(i => i.Id, StringComparer.Ordinal))
        {
            if (visited.Contains(start.SystemId)) continue;
            var chain = new List<ItemContentDefinition>();
            var current = start;
            while (visited.Add(current.SystemId))
            {
                chain.Add(current);
                // Templates outside the enabled set are looked up in the live game catalog.
                if (current.TemplateSystemId is not { } parent || !bySystem.TryGetValue(parent, out var next))
                    break;
                current = next;
                if (!visited.Contains(current.SystemId)) continue;
                var index = chain.IndexOf(current);
                if (index >= 0)
                {
                    var cycle = chain.GetRange(index, chain.Count - index);
                    var path = string.Join(" -> ", cycle.Append(current).Select(i => i.SystemId));
                    reportCycle(cycle, $"Circular item templateSystemId: {path}.");
                }
                break;
            }
            for (var i = chain.Count - 1; i >= 0; i--)
                ordered.Add(chain[i]);
        }
        return ordered;
    }
}
