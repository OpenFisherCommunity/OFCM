using RF4.Client.UI;
using Rf4.Ofcm.Api;
using UnityEngine;

namespace Rf4.Ofcm.BepInEx;

// This is RF4's own load dialog, not a second place picker. The normal
// dialog still owns the input stack, local clock, fade, and progress bar.
internal sealed class WaterLoading : IDisposable
{
    private readonly Action<string> _log;
    private readonly Texture2D? _picture;
    private readonly string? _title;
    private readonly int _frame = Time.frameCount;
    private readonly long _opened = Environment.TickCount64;
    private RUILevelLoadDialog? _dialog;
    private string _hint = "";
    private float _value;
    private int? _settled;
    private long _arrived;

    internal WaterLoading(MapContentDefinition map, kaeddljglhl target, bool returning,
        BepInExAssetService assets, Action<string> log)
    {
        _log = log;
        _title = returning ? null : map.DisplayName;
        try
        {
            if (!returning && (map.Properties.GetValueOrDefault("loadingAssetId") ?? map.ThumbnailAssetId)
                is { Length: > 0 } picture)
                _picture = (assets.LoadAsset(picture) as UnityEngine.Object)?.TryCast<Texture2D>();

            _dialog = RUILevelLoadDialog.kjocncnjkli(target);
            if (!_dialog || !_dialog!._level_name || !_dialog._load_progress ||
                !_dialog._preview || !_dialog._hint)
                throw new InvalidOperationException("原生加载界面未就绪");
            Progress(.04f, "正在准备水域…");
            log($"Water load opened: {target.nhjofmmmngl} return={returning}.");
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal bool Presented => Time.frameCount - _frame >= 2;
    internal bool Expired => Environment.TickCount64 - _opened > 45000;
    internal bool Visible => _dialog && _dialog!.gameObject.activeInHierarchy;

    internal void Progress(float value, string hint)
    {
        if (!_dialog) return;
        _hint = hint;
        _value = Math.Max(value, _value);
        Refresh(_dialog!);
    }

    // RF4 rebinds the level key and queues a stock image on invalidation.
    // Apply the pack texture after that pass, only to our own instance.
    internal void Refresh(RUILevelLoadDialog dialog)
    {
        if (!_dialog || dialog.Pointer != _dialog!.Pointer) return;
        if (_title != null)
        {
            dialog._level_name.text = _title;
            if (_picture && dialog._preview.dhjnaahddhd?.Pointer != _picture!.Pointer)
                dialog._preview.mdbmdclgodn(_picture);
        }
        dialog._hint.text = _hint;
        dialog.nfdmilifnhl(_value);
    }

    // The first frame after moving the player can still show the previous
    // camera. Wait for presentation, then let the native closing tween run.
    internal bool ReadyToReveal()
    {
        if (_settled == null)
        {
            _settled = Time.frameCount;
            _arrived = Environment.TickCount64;
            Progress(1f, "已抵达" + _title);
        }
        return Time.frameCount - _settled.Value >= 3 &&
            Environment.TickCount64 - _arrived >= 250 && Environment.TickCount64 - _opened >= 1300;
    }

    internal void Finish() => Close(true);
    public void Dispose() => Close(false);

    private void Close(bool animated)
    {
        var dialog = _dialog;
        _dialog = null;
        if (!dialog) return;
        try
        {
            dialog!.CloseDialog(animated);
            _log($"Water load closed: complete={animated} elapsed={Environment.TickCount64 - _opened} ms.");
        }
        catch (Exception e) { _log("Water load close: " + e.GetBaseException().Message); }
    }
}
