using RF4.Client.UI;
using Rf4.Ofcm.Core;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Rf4.Ofcm.BepInEx;

internal sealed partial class NativeWaterTravel
{
    private sealed record LoadingPhoto(RUILevelLoadDialog Dialog, string Key, Texture2D Texture,
        TweenAlpha? Fade, float From, float To, UIPanel? Panel, int Depth);

    // In 25034 the location notification is drawn in the 110001 panel.
    private const int LoadingDepth = 110002;
    private LoadingPhoto? _loadingPhoto;

    // The native dialog is also used on profile restore and mod-to-mod
    // travel. Its actual target, not the last highlighted row, owns the art.
    private void BindLoadingPhoto(RUILevelLoadDialog dialog)
    {
        var key = dialog.nlggnfhkphe?.nhjofmmmngl;
        if (_loadingPhoto is { } prior && (!prior.Dialog || prior.Dialog.Pointer != dialog.Pointer ||
            key != prior.Key || !prior.Texture))
            ReleaseLoadingPhoto();
        if (string.IsNullOrEmpty(key) || !_byKey.TryGetValue(key, out var map) ||
            !WaterRoutes.IsIndependent(map) || !dialog._preview) return;
        if (_loadingPhoto == null)
        {
            foreach (var id in new[] { map.Properties.GetValueOrDefault("loadingAssetId"),
                map.ThumbnailAssetId, map.Properties.GetValueOrDefault("chartAssetId") })
            {
                if (string.IsNullOrWhiteSpace(id)) continue;
                var source = (_assets.LoadAsset(id) as Object)?.TryCast<Texture2D>();
                if (!source) continue;
                var fade = dialog.GetComponent<TweenAlpha>();
                var panel = dialog.GetComponent<UIPanel>();
                var cover = OpaquePhoto(source!);
                _loadingPhoto = new LoadingPhoto(dialog, key, cover, fade, fade?.from ?? 0f, fade?.to ?? 1f,
                    panel, panel?.depth ?? 0);
                _log($"Water loading image: {key} from {id}, {cover.width}x{cover.height}.");
                break;
            }
        }
        RefreshLoadingPhoto();
    }

    private void RefreshLoadingPhoto()
    {
        if (_loadingPhoto is not { } photo) return;
        var dialog = photo.Dialog;
        if (!dialog || !dialog.gameObject.activeInHierarchy ||
            dialog.nlggnfhkphe?.nhjofmmmngl != photo.Key || !photo.Texture)
        {
            ReleaseLoadingPhoto();
            return;
        }
        // Alpha is also animated on the whole dialog. Keep its timing and
        // completion callback, but do not blend a half-loaded scene into it.
        if (photo.Fade is { } fade && fade)
        {
            if (fade.from != 1f) fade.from = 1f;
            if (fade.to != 1f) fade.to = 1f;
            if (fade.value != 1f) fade.value = 1f;
        }
        if (photo.Panel is { } layer && layer && layer.depth < LoadingDepth)
            layer.depth = LoadingDepth;
        // A delayed stock request can clear the preview after invalidation.
        var view = dialog._preview;
        if (!view) return;
        if (view.dhjnaahddhd != photo.Texture) view.mdbmdclgodn(photo.Texture);
        var panel = view.kpaabdlhmnl;
        if (panel && panel.mainTexture != photo.Texture) panel.mainTexture = photo.Texture;
    }

    private void ReleaseLoadingPhoto()
    {
        var photo = _loadingPhoto;
        _loadingPhoto = null;
        if (photo == null) return;
        if (photo.Texture) Object.Destroy(photo.Texture);
        if (photo.Panel is { } panel && panel && panel.depth == LoadingDepth) panel.depth = photo.Depth;
        if (photo.Fade is { } fade && fade)
        {
            fade.from = photo.From;
            fade.to = photo.To;
        }
    }

    // A card can contain transparent sky, and compressed bundles need
    // not be CPU-readable. Discard only alpha on the dialog's private copy.
    private static Texture2D OpaquePhoto(Texture2D source)
    {
        int w = source.width, h = source.height;
        float scale = Mathf.Min(1f, 4096f / Math.Max(w, h));
        w = Math.Max(1, Mathf.RoundToInt(w * scale));
        h = Math.Max(1, Mathf.RoundToInt(h * scale));
        var previous = RenderTexture.active;
        var target = RenderTexture.GetTemporary(w, h, 0, (RenderTextureFormat)0); // ARGB32
        Texture2D? result = null;
        try
        {
            Graphics.Blit(source, target);
            RenderTexture.active = target;
            result = new Texture2D(w, h, (TextureFormat)3, false) { name = "OFCM loading " + source.name }; // RGB24
            result.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
            result.Apply(false, true);
            // The dialog spans two fishing sessions and an UnloadUnusedAssets.
            // It remains the owner until the native closing tween finishes.
            result.hideFlags |= (HideFlags)32; // DontUnloadUnusedAsset
            return result;
        }
        catch
        {
            if (result) Object.Destroy(result);
            throw;
        }
        finally
        {
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(target);
        }
    }
}
