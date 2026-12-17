using System.Text.Json;
using HarmonyLib;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.BepInEx;

// 25034: the native ingredient test checks usability, tags, then either
// explicit IDs or (only when no IDs were specified) the category.
// Repeat the same test on a private demand. Never edit a shared recipe,
// swap the backpack item for its template or clear the instance flags.
internal sealed class NativeCrafting : IDisposable
{
    private const string Rule = "craft.part.v1";
    private static NativeCrafting? _active;
    private readonly Harmony _hooks = new("community.ofcm.crafting");
    private readonly Dictionary<string, (string Source, int Category)> _parts = new(StringComparer.Ordinal);
    private readonly Action<string> _log;
    private bool _warned;

    internal NativeCrafting(IContentCatalog catalog, Action<string> log)
    {
        _log = log;
        foreach (var item in catalog.Items)
        {
            if (item.CategoryId is not (41 or 42) || item.TemplateSystemId is not { Length: > 0 } source) continue;
            using var attrs = JsonDocument.Parse(item.ServerAttributesJson);
            if (attrs.RootElement.ValueKind == JsonValueKind.Object &&
                attrs.RootElement.TryGetProperty("ofcmUse", out var use) &&
                use.ValueKind == JsonValueKind.String && use.GetString() == Rule)
                _parts[item.SystemId] = (source, item.CategoryId);
        }
        if (_parts.Count == 0) return;
        try
        {
            _hooks.Patch(AccessTools.DeclaredMethod(typeof(efglhjegaph), nameof(efglhjegaph.bfmehnknabc)),
                postfix: new HarmonyMethod(typeof(NativeCrafting), nameof(Eligible)));
            _active = this;
            log($"Native crafting: {_parts.Count} named ingredients and tools.");
        }
        catch (Exception ex)
        {
            log("Native crafting: " + ex.GetBaseException().Message);
        }
    }

    private static void Eligible(efglhjegaph __instance, onobdmohahp __0, ref bool __result)
    {
        if (__result || _active is not { } scope || __0 == null) return;
        try
        {
            var names = __instance.olilljcghaa;
            if (names == null || names.Length == 0 || (int)__0.mgkfaekpnoj is not (41 or 42) ||
                __0.nhjofmmmngl is not { Length: > 0 } id || !scope._parts.TryGetValue(id, out var part) ||
                part.Category != (int)__0.mgkfaekpnoj || part.Source == id || !names.Contains(part.Source) ||
                names.Contains(id) || ggpihadkneh.gelmmfkmppl(part.Source) is not { } source ||
                (int)source.mgkfaekpnoj != part.Category) return;
            var probe = new efglhjegaph
            {
                cemjmlpafmc = __instance.cemjmlpafmc,
                jahepkplkpb = __instance.jahepkplkpb,
                dondcmgikfo = __instance.dondcmgikfo,
                gdgifedhinj = __instance.gdgifedhinj,
                olilljcghaa = new[] { id },
                aihahcigili = __instance.aihahcigili,
                cnebeobbelk = __instance.cnebeobbelk,
                jcaalbkcgjo = __instance.jcaalbkcgjo
            };
            __result = probe.bfmehnknabc(__0);
        }
        catch (Exception ex)
        {
            if (scope._warned) return;
            scope._warned = true;
            scope._log("Ingredient lookup: " + ex.GetBaseException().Message);
        }
    }

    public void Dispose()
    {
        if (_active != this) return;
        _active = null;
        _hooks.UnpatchSelf();
    }
}
