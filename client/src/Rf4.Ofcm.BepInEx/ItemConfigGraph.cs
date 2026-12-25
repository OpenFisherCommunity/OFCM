using Rf4.Ofcm.Api;
using Rf4.Ofcm.Core;
using System.Text.Json;
using Il2CppInterop.Runtime.InteropTypes;

namespace Rf4.Ofcm.BepInEx;

internal sealed partial class BepInExContentRuntime
{
    private static object TypedConfig(object source) =>
        ReadTemplateValue(source, source.GetType().Assembly).Value;

    private static int CopyConfigMembers(object source, object target) =>
        ItemTemplateCopier.Copy(source, target, value => ReadTemplateValue(value, target.GetType().Assembly));

    // ID allocation is complete before this pass. Resolve declared factory
    // parts irrespective of manifest order, without mutating the live catalog.
    private Dictionary<string, object> PrepareConfigs(
        IReadOnlyList<ItemContentDefinition> items,
        IReadOnlyDictionary<string, int> ids, object dictionary)
    {
        var pending = new Dictionary<string, object>(StringComparer.Ordinal);
        var ordered = ItemTemplateOrder.Build(items);
        var itemsById = ordered.ToDictionary(i => i.SystemId, StringComparer.Ordinal);
        var toPrepare = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in ordered)
        {
            if (CatalogContains(dictionary, item.SystemId))
            {
                var existing = GetCatalogItemConfig(dictionary, item.SystemId);
                if (!Equals(GetMember(existing, "chfafilgifj"), item.SystemId) ||
                    !Equals(GetMember(existing, "iofbjlaadfg"), ids[item.SystemId]))
                    throw new InvalidOperationException($"Existing catalog entry conflicts with {item.SystemId}.");
                continue;
            }
            toPrepare.Add(item.SystemId);
        }

        var visiting = new HashSet<string>(StringComparer.Ordinal);

        object Resolve(string key, int depth = 0)
        {
            if (depth > 12)
                throw new InvalidOperationException($"Factory part chain too deep: {key}.");
            if (pending.TryGetValue(key, out var ready)) return ready;
            if (!toPrepare.Contains(key))
            {
                var stock = GetCatalogItemConfig(dictionary, key)
                    ?? throw new InvalidOperationException($"Missing factory part: {key}.");
                return TypedConfig(stock);
            }
            if (!visiting.Add(key))
                throw new InvalidOperationException($"Cyclic factory part reference: {key}.");

            // Resolve the parent's factory parts before copying its graph.
            // A template may itself depend on a later, unrelated part.
            var item = itemsById[key];
            var config = item.TemplateSystemId is { } baseId && toPrepare.Contains(baseId)
                ? CreateFromTemplate(item, ids[key], Resolve(baseId, depth))
                : CreateItemConfig(item, ids[key], dictionary);
            using var attrs = JsonDocument.Parse(item.ServerAttributesJson);
            foreach (var field in attrs.RootElement.EnumerateObject())
            {
                if (field.Value.ValueKind != JsonValueKind.Object ||
                    !field.Value.TryGetProperty("nhjofmmmngl", out var name) ||
                    name.ValueKind != JsonValueKind.String ||
                    string.IsNullOrWhiteSpace(name.GetString()))
                    continue;
                var partKey = name.GetString()!.Trim();
                if (partKey.StartsWith('@'))
                {
                    if (!_host.Content.TryGet(item.Id, out var parent) || parent is not { Kind: "item" })
                        throw new InvalidOperationException($"Missing owner for {key}.");
                    partKey = ContentSystemId.Resolve(parent.OwnerModId, partKey);
                    if (!itemsById.TryGetValue(partKey, out var linked) ||
                        !_host.Content.TryGet(linked.Id, out var child) || child?.OwnerModId != parent.OwnerModId)
                        throw new InvalidOperationException($"Missing local part {item.Id}.{field.Name}.");
                }
                var property = FindProperty(config.GetType(), OfcmGameSymbols.Map(field.Name));
                if (property?.CanWrite != true || property.DeclaringType?.Assembly != config.GetType().Assembly ||
                    !typeof(Il2CppObjectBase).IsAssignableFrom(property.PropertyType))
                    throw new InvalidOperationException($"Invalid part slot {key}.{field.Name}.");
                var part = Resolve(partKey, depth + 1);
                if (!property.PropertyType.IsInstanceOfType(part) ||
                    (field.Value.TryGetProperty("mgkfaekpnoj", out var category) &&
                     Convert.ToInt32(GetMember(part, "mgkfaekpnoj")) != category.GetInt32()))
                    throw new InvalidOperationException($"Incompatible part {partKey} for {key}.{field.Name}.");
                var own = Activator.CreateInstance(part.GetType(), nonPublic: true)!;
                CopyConfigMembers(part, own);
                property.SetValue(config, own);
            }
            visiting.Remove(key);
            pending.Add(key, config);
            return config;
        }

        foreach (var item in ordered)
            if (toPrepare.Contains(item.SystemId)) Resolve(item.SystemId);
        return pending;
    }

    private static void ApplyFields(object config, ItemContentDefinition item)
    {
        foreach (var pair in item.ConfigFields)
        {
            if (pair.Key is "iofbjlaadfg" or "chfafilgifj" or "mgkfaekpnoj")
                throw new InvalidOperationException($"Reserved identity field: {item.SystemId}.{pair.Key}.");
            var member = FindProperty(config.GetType(), OfcmGameSymbols.Map(pair.Key));
            if (member is null || !member.CanWrite || member.DeclaringType?.Assembly != config.GetType().Assembly)
                throw new InvalidOperationException($"Unknown config field: {item.SystemId}.{pair.Key}.");
            var type = member.PropertyType;
            if (!(type.IsPrimitive || type.IsEnum || type == typeof(string)))
            {
                // Legacy packs use an empty string to keep the template array.
                if (string.IsNullOrWhiteSpace(pair.Value))
                    continue;
                throw new InvalidOperationException($"Expected a template or a part reference: {item.SystemId}.{pair.Key}.");
            }
            try
            {
                var value = ConvertValue(pair.Value, type);
                if (value is float f && !float.IsFinite(f) || value is double d && !double.IsFinite(d))
                    throw new FormatException("Value must be finite.");
                member.SetValue(config, value);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Invalid config field: {item.SystemId}.{pair.Key}.", ex);
            }
        }
    }
}
