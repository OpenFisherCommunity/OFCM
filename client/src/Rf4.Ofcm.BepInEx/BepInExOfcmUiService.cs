using System.Collections.Concurrent;
using BepInEx.Logging;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.BepInEx;

internal sealed class BepInExOfcmUiService : IOfcmUiService, IDisposable
{
    private sealed class PendingConfirm
    {
        public PendingConfirm(string title, string message, Action onConfirmed, double timeoutSeconds)
        {
            Title = title;
            Message = message;
            OnConfirmed = onConfirmed;
            TimeoutSeconds = timeoutSeconds;
        }

        public string Title { get; }
        public string Message { get; }
        public Action OnConfirmed { get; }
        public double TimeoutSeconds { get; }
    }

    private readonly ManualLogSource _log;
    private readonly ConcurrentQueue<string> _pending = new();
    private readonly ConcurrentQueue<PendingConfirm> _pendingConfirms = new();
    private OfcmOverlayUi? _overlay;
    private int _disposed;

    public BepInExOfcmUiService(ManualLogSource log)
    {
        _log = log ?? throw new ArgumentNullException(nameof(log));
    }

    public bool IsAvailable => Volatile.Read(ref _disposed) == 0;
    public string StatusMessage => "BepInEx HUD notification service is available.";

    // 默认 UI 面板创建后由插件接线；未接线时 Confirm 退化为立即回调。
    internal void AttachOverlay(OfcmOverlayUi overlay)
    {
        _overlay = overlay;
    }

    public void Notify(string message, double durationSeconds = 5)
    {
        if (Volatile.Read(ref _disposed) == 0 && !string.IsNullOrWhiteSpace(message))
        {
            _pending.Enqueue(message);
        }
    }

    public void Confirm(string title, string message, Action onConfirmed, double timeoutSeconds = 10)
    {
        if (Volatile.Read(ref _disposed) != 0 || onConfirmed is null)
        {
            return;
        }
        if (_overlay is null)
        {
            // 无叠加层可询问：主线程调用方立即执行（聊天命令同步段/postfix）。
            onConfirmed.Invoke();
            return;
        }
        _pendingConfirms.Enqueue(new PendingConfirm(title, message, onConfirmed, timeoutSeconds));
    }

    public void DrainMainThread()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }
        while (_pending.TryDequeue(out var message))
        {
            BepInExChatCommandBridge.TryShowLocalMessage(_log, message);
        }
        while (_pendingConfirms.TryDequeue(out var confirm))
        {
            _overlay?.ShowConfirm(confirm.Title, confirm.Message, confirm.OnConfirmed,
                (float)confirm.TimeoutSeconds);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }
        while (_pending.TryDequeue(out _))
        {
        }
    }
}