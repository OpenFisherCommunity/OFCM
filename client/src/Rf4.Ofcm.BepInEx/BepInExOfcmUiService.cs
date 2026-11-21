using System.Collections.Concurrent;
using BepInEx.Logging;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.BepInEx;

internal sealed class BepInExOfcmUiService : IOfcmUiService, IDisposable
{
    private readonly ManualLogSource _log;
    private readonly ConcurrentQueue<string> _pending = new();
    private int _disposed;

    public BepInExOfcmUiService(ManualLogSource log)
    {
        _log = log ?? throw new ArgumentNullException(nameof(log));
    }

    public bool IsAvailable => Volatile.Read(ref _disposed) == 0;
    public string StatusMessage => "BepInEx HUD notification service is available.";

    public void Notify(string message, double durationSeconds = 5)
    {
        if (Volatile.Read(ref _disposed) == 0 && !string.IsNullOrWhiteSpace(message))
        {
            _pending.Enqueue(message);
        }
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