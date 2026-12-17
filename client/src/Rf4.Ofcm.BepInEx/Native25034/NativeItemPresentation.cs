using HarmonyLib;
using RF4.Client.UI;
using RF4.Client.FishingScene;
using RF4.Client.Assets;
using RF4.Client.UI.Explorer;
using RF4.Shared;
using Rf4.Ofcm.Api;
using UnityEngine;

namespace Rf4.Ofcm.BepInEx;

internal sealed class NativeItemPresentation : IDisposable
{
    private readonly Dictionary<string, ItemPresentation> _items;
    private readonly IAssetService _assets;
    private readonly HashSet<string> _failed = new(StringComparer.Ordinal);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (IntPtr Native, string Bundle)> _bundles = new();
    private readonly Action<string> _log;
    private readonly Harmony _patches = new("community.ofcm.item-presentation");
    private static NativeItemPresentation? _active;
    private IntPtr _descriptions;
    private long _nextDescriptionCheck;

    internal NativeItemPresentation(IContentCatalog catalog, IAssetService assets, Action<string> log)
    {
        _items = ItemPresentation.Build(catalog, log);
        _assets = assets;
        _log = log;
        if (_items.Count == 0) return;
        try
        {
            var method = typeof(pgohfpicjjd).GetMethods().Single(m => m.Name == nameof(pgohfpicjjd.kdkpfggibfe) &&
                !m.IsGenericMethod && m.GetParameters() is [{ ParameterType: var t }] && t == typeof(onobdmohahp));
            _patches.Patch(method, postfix: new HarmonyMethod(typeof(NativeItemPresentation), nameof(ResolveBundle)));
            _active = this;
            log($"Item presentation: {_items.Count} definitions, native bundle resolver ready.");
        }
        catch (Exception ex)
        {
            log("Item presentation: retaining native template brands: " + ex.GetBaseException().Message);
            return;
        }
        if (_items.Values.Any(x => x.WearFinish != null))
        {
            // Use the two concrete instance factories. The catalogue and
            // preview are shared assets and must never receive these values.
            void Install(Type type, Type[] args, string handler)
            {
                try
                {
                    var method = AccessTools.DeclaredMethod(type, "dcekhfpjehi", args);
                    if (method?.ReturnType != type || !method.IsStatic)
                        throw new MissingMethodException(type.Name + " equipment factory");
                    _patches.Patch(method, postfix: new HarmonyMethod(typeof(NativeItemPresentation), handler));
                }
                catch (Exception ex) { WarnOnce(type.Name + " finish", ex); }
            }
            Install(typeof(Rod), new[] { typeof(cnefjpnennb), typeof(Vector3) }, nameof(RodFinish));
            Install(typeof(Reel), new[] { typeof(lkgakdhinig), typeof(dgmaokfcpke) }, nameof(ReelFinish));
        }
        if (_items.Values.Any(x => x.ShopIcon != null))
        {
            try
            {
                _patches.Patch(AccessTools.DeclaredMethod(typeof(RUIShopItemFamilyCell), "OnInvalidate"),
                    postfix: new HarmonyMethod(typeof(NativeItemPresentation), nameof(FamilyIcon)));
                _patches.Patch(AccessTools.DeclaredMethod(typeof(RUIPriceTableItemView), "OnInvalidate"),
                    postfix: new HarmonyMethod(typeof(NativeItemPresentation), nameof(PriceIcon)));
            }
            catch (Exception ex)
            {
                log("Item presentation: shop icons unavailable: " + ex.GetBaseException().Message);
            }
        }
        if (_items.Values.Any(x => x.InventoryIcon != null))
        {
            // Bind concrete cells; patching the shared generic base also
            // affects fish and gives us no stable type for the model.
            foreach (var type in new[] { typeof(RUIObjectCell), typeof(RUIRepairResultCell) })
            {
                try
                {
                    _patches.Patch(AccessTools.DeclaredMethod(type, "OnInvalidate"),
                        postfix: new HarmonyMethod(typeof(NativeItemPresentation), nameof(InventoryIcon)));
                }
                catch (Exception ex) { WarnOnce(type.Name, ex); }
            }
        }
        if (!_items.Values.Any(x => x.PreviewModel != null || x.PreviewEffect != null)) return;
        try
        {
            // RF4 has created and configured the preview copy, but the widget
            // has not measured it or attached it to the preview camera yet.
            var create = AccessTools.Method(typeof(RUIGameAssetPeviewWidget), "lkcejildfpe",
                new[] { typeof(onobdmohahp), typeof(RF4.Client.Assets.GameAsset), typeof(UIWidget) });
            if (create?.ReturnType != typeof(GameObject)) throw new MissingMethodException("Preview factory");
            _patches.Patch(create, postfix: new HarmonyMethod(typeof(NativeItemPresentation), nameof(Compose)));
            if (_items.Values.Any(v => v.StandalonePreview))
            {
                var request = AccessTools.DeclaredMethod(typeof(RUIGameAssetPeviewWidget), "nnpnjehminp",
                    new[] { typeof(onobdmohahp), typeof(Il2CppSystem.Action<GameAsset>) });
                if (request?.ReturnType != typeof(void)) throw new MissingMethodException("Preview resource");
                _patches.Patch(request, prefix: new HarmonyMethod(typeof(NativeItemPresentation), nameof(Standalone)));
            }
            log("Item presentation: per-instance preview layers ready.");
        }
        catch (Exception ex)
        {
            log("Item presentation: retaining native previews: " + ex.GetBaseException().Message);
        }
    }

    internal static ItemPresentation? Find(string id) =>
        _active != null && !string.IsNullOrEmpty(id) ? _active._items.GetValueOrDefault(id) : null;

    private static void RodFinish(cnefjpnennb __0, Rod __result) => ApplyFinish(__0, __result);

    private static void ReelFinish(lkgakdhinig __0, Reel __result) => ApplyFinish(__0, __result);

    private static void ApplyFinish(fbankbpbdbf item, Component instance)
    {
        var self = _active;
        if (self == null || item == null || !instance) return;
        try
        {
            var id = item.nhjofmmmngl;
            if (string.IsNullOrEmpty(id) || !self._items.TryGetValue(id, out var view) ||
                view.WearFinish is not { } finish) return;

            var block = new MaterialPropertyBlock();
            var color = Shader.PropertyToID("_Color");
            var applied = new HashSet<string>(StringComparer.Ordinal);
            foreach (var renderer in instance.GetComponentsInChildren<Renderer>(true))
            {
                if (!renderer || (!renderer.TryCast<MeshRenderer>() && !renderer.TryCast<SkinnedMeshRenderer>())) continue;
                var slots = renderer.sharedMaterials;
                for (var i = 0; i < slots.Length; i++)
                {
                    var material = slots[i];
                    if (!material) continue;
                    var name = material.name;
                    const string suffix = " (Instance)";
                    if (name.EndsWith(suffix, StringComparison.Ordinal)) name = name[..^suffix.Length];
                    if (!finish.TryGetValue(name, out var rgb) || !material.HasProperty(color)) continue;
                    // Indexed blocks mask the renderer's global block. Retain
                    // any data the native instance already uses (wetness etc.).
                    renderer.GetPropertyBlock(block, i);
                    if (block.isEmpty) renderer.GetPropertyBlock(block);
                    block.SetColor(color, new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255));
                    renderer.SetPropertyBlock(block, i);
                    applied.Add(name);
                }
            }
            foreach (var key in finish.Keys)
                if (!applied.Contains(key) && self._failed.Add("finish:" + id + ":" + key))
                    self._log($"Item {id}: no tintable equipment slot '{key}'. Check the selected template.");
        }
        catch (Exception ex) { self.WarnOnce("equipment finish", ex); }
    }

    private static void FamilyIcon(RUIShopItemFamilyCell __instance)
    {
        try { _active?.SetIcon(__instance.m_preview, __instance.lnipaakahco?.jlplhkjcjof); }
        catch (Exception ex) { _active?.WarnOnce("family icon", ex); }
    }

    private static void PriceIcon(RUIPriceTableItemView __instance)
    {
        try { _active?.SetIcon(__instance.m_preview, __instance.lnipaakahco); }
        catch (Exception ex) { _active?.WarnOnce("price icon", ex); }
    }

    private void WarnOnce(string part, Exception ex)
    {
        if (_failed.Add(part)) _log($"Item presentation: {part}: {ex.GetBaseException().Message}");
    }

    private void SetIcon(RUIAsyncTextureWidget widget, jhlljhglbea? offer)
    {
        // Only the store's own row, not another family sharing its template.
        if (offer?.ljaappniohj is not { } item || !NativeShopCatalog.Owns(item) ||
            Find(item.chfafilgifj)?.ShopIcon is not { } icon) return;
        SetTexture(widget, icon);
    }

    private static void InventoryIcon(RUIBelongingsCell<fbankbpbdbf> __instance)
    {
        try
        {
            if (_active is not { } self ||
                __instance.lnipaakahco?.nkphimnffnp is not { } item ||
                Find(item.chfafilgifj)?.InventoryIcon is not { } icon) return;
            self.SetTexture(__instance.m_preview, icon);
        }
        catch (Exception ex) { _active?.WarnOnce("inventory icon", ex); }
    }

    private void SetTexture(RUIAsyncTextureWidget widget, string icon)
    {
        if (_failed.Contains(icon) || !widget) return;
        try
        {
            var texture = (_assets.LoadAsset(icon) as UnityEngine.Object)?.TryCast<Texture2D>();
            if (!texture) throw new InvalidDataException("Missing item icon.");
            // RF4's direct-texture setter also clears the outstanding request
            // key. A late async callback for the previous row is then ignored.
            widget.mdbmdclgodn(texture);
        }
        catch (Exception ex)
        {
            if (_failed.Add(icon)) _log($"Item presentation: skipped icon {icon}: {ex.GetBaseException().Message}");
        }
    }

    // 25034: the preview request (0x103f680) normally starts a bundle
    // lookup. Some parts exist only on the assembled rig and have no
    // standalone native prefab. Give only this widget a neutral descriptor;
    // its own factory will still clone, compose, frame and release the view.
    private GameObject? _studio;
    private GameAsset? _descriptor;
    private static bool Standalone(onobdmohahp __0, Il2CppSystem.Action<GameAsset> __1)
    {
        if (_active is not { } self || __0 == null || __1 == null ||
            Find(__0.chfafilgifj) is not { StandalonePreview: true, PreviewModel: { } id } ||
            self._failed.Contains(id)) return true;
        try
        {
            var prefab = (self._assets.LoadAsset(id) as UnityEngine.Object)?.TryCast<GameObject>();
            if (!prefab) throw new InvalidDataException("Missing independent preview.");
            PreviewComposition.Validate(prefab!);
            if (!self._descriptor)
            {
                if (self._studio) UnityEngine.Object.Destroy(self._studio);
                self._studio = new GameObject("OFCM item preview studio");
                self._studio.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(self._studio);
                var proxy = new GameObject("Item");
                proxy.transform.SetParent(self._studio.transform, false);
                self._descriptor = proxy.AddComponent<PropAsset>();
            }
        }
        catch (Exception ex)
        {
            self.WarnOnce(id, ex);
            return true;
        }

        // Once handed off, never let a failure enqueue a second callback.
        try { __1.Invoke(self._descriptor!); }
        catch (Exception ex) { self.WarnOnce("preview callback " + id, ex); }
        return false;
    }

    private static void Compose(onobdmohahp __0, GameObject __result)
    {
        try
        {
            if (_active is not { } active || __0 == null || __result == null ||
                Find(__0.chfafilgifj) is not { } item) return;
            if (item.PreviewModel != null) active.Attach(__result, item.PreviewModel, true);
            if (item.PreviewEffect != null) active.Attach(__result, item.PreviewEffect, false);
        }
        catch (Exception ex) { _active?.WarnOnce("preview", ex); }
    }

    private void Attach(GameObject preview, string id, bool replace)
    {
        if (_failed.Contains(id)) return;
        try
        {
            var prefab = (_assets.LoadAsset(id) as UnityEngine.Object)?.TryCast<GameObject>();
            if (!prefab) throw new InvalidDataException("Missing preview prefab.");
            PreviewComposition.Attach(preview, prefab!, replace);
        }
        catch (Exception ex)
        {
            if (_failed.Add(id)) _log($"Item presentation: skipped layer {id}: {ex.GetBaseException().Message}");
        }
    }

    // RF4 chooses rods/reels sub-bundles using the manufacturer. Ask RF4 to
    // resolve the *source* item without changing the displayed or purchased one.
    private static void ResolveBundle(onobdmohahp __0, ref string __result)
    {
        if (_active is not { } active || __0 == null || Find(__0.chfafilgifj) is not { } item) return;
        try
        {
            var template = ggpihadkneh.gelmmfkmppl(item.TemplateId);
            if (template == null || template.mgkfaekpnoj != __0.mgkfaekpnoj ||
                template.lleaklpfafc == __0.lleaklpfafc || Find(item.TemplateId) != null) return;
            if (active._bundles.TryGetValue(item.TemplateId, out var hit) && hit.Native == template.Pointer)
            {
                __result = hit.Bundle;
                return;
            }
            var source = onobdmohahp.mdhmbjfdnho<onobdmohahp>(template, Il2CppSystem.Guid.Empty);
            if (source == null) return;
            source.eocjokmmcge = template;
            var bundle = pgohfpicjjd.kdkpfggibfe(source);
            if (string.IsNullOrEmpty(bundle)) return;
            active._bundles[item.TemplateId] = (template.Pointer, bundle);
            __result = bundle;
        }
        catch (Exception ex) { _active?._log("Item preview: " + item.Id + ": " + ex.GetBaseException().Message); }
    }

    internal void RegisterDescriptions()
    {
        if (_active != this || _failed.Contains("catalog") || Environment.TickCount64 < _nextDescriptionCheck) return;
        try
        {
            if (nnfmkefpbdi.hdnfafhbdnn?.nbkhfhenbag is not { } table) return;
            _nextDescriptionCheck = Environment.TickCount64 + 1000;
            if (_descriptions == table.Pointer && table.ContainsKey(_items.Keys.First())) return;
            foreach (var item in _items.Values)
                if (!table.ContainsKey(item.Id) || string.IsNullOrEmpty(table[item.Id]?.name))
                    table[item.Id] = new ItemDescription { systemId = item.Id, name = item.Name,
                        description = item.Description, ready = true };
            _descriptions = table.Pointer;
        }
        catch (Exception ex)
        {
            if (_failed.Add("catalog")) _log("Item descriptions: " + ex.GetBaseException().Message);
        }
    }

    public void Dispose()
    {
        if (_active == this) _active = null;
        if (_studio) UnityEngine.Object.Destroy(_studio);
        _descriptor = null;
        _studio = null;
        try { _patches.UnpatchSelf(); }
        catch (Exception ex) { _log("Item presentation cleanup: " + ex.GetBaseException().Message); }
    }
}
