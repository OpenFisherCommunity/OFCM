using System.Collections.Concurrent;
using Rf4.Ofcm.Api;
using Rf4.Ofcm.Core;

namespace Rf4.Ofcm.BepInEx;

internal sealed class BepInExNativePanelService : INativePanelService, IDisposable
{
    private sealed class PendingRequest
    {
        public PendingRequest(
            NativePanelRequest request,
            CancellationToken cancellationToken,
            TaskCompletionSource<NativePanelResult> completion)
        {
            Request = request;
            CancellationToken = cancellationToken;
            Completion = completion;
        }

        public NativePanelRequest Request { get; }
        public CancellationToken CancellationToken { get; }
        public TaskCompletionSource<NativePanelResult> Completion { get; }
    }

    private readonly NativePanelService _inner;
    private readonly ConcurrentQueue<PendingRequest> _pending = new();
    private readonly object _lifetime = new();
    private volatile bool _disposed;

    public BepInExNativePanelService(
        IGameInteropApi interop,
        IGameReadOnlyApi game,
        IOfcmLogger logger)
    {
        _inner = new NativePanelService(interop, game, logger);
    }

    public bool IsAvailable => !_disposed && _inner.IsAvailable;
    public string StatusMessage => _inner.StatusMessage;

    public Task<NativePanelResult> OpenAsync(
        NativePanelRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_disposed)
        {
            return Task.FromResult(Disposed(request));
        }
        if (!_inner.IsAvailable)
        {
            return _inner.OpenAsync(request, cancellationToken);
        }
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<NativePanelResult>(cancellationToken);
        }

        // Interop can race with shutdown. Commit the enqueue before Dispose drains.
        lock (_lifetime)
        {
            if (_disposed)
            {
                return Task.FromResult(Disposed(request));
            }
            var completion = new TaskCompletionSource<NativePanelResult>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            _pending.Enqueue(new PendingRequest(request, cancellationToken, completion));
            return completion.Task;
        }
    }

    private static NativePanelResult Disposed(NativePanelRequest request) =>
        new(false, request.Kind, request.GameObjectId, error: "native panel service is disposed");

    public NativePanelResult OpenNow(NativePanelRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_disposed)
        {
            return Disposed(request);
        }
        return _inner.OpenAsync(request).GetAwaiter().GetResult();
    }

    public void DrainMainThread()
    {
        while (_pending.TryDequeue(out var pending))
        {
            if (pending.CancellationToken.IsCancellationRequested)
            {
                pending.Completion.TrySetCanceled(pending.CancellationToken);
                continue;
            }

            try
            {
                var result = _inner.OpenAsync(pending.Request, pending.CancellationToken)
                    .GetAwaiter()
                    .GetResult();
                pending.Completion.TrySetResult(result);
            }
            catch (OperationCanceledException) when (pending.CancellationToken.IsCancellationRequested)
            {
                pending.Completion.TrySetCanceled(pending.CancellationToken);
            }
            catch (Exception exception)
            {
                pending.Completion.TrySetResult(new NativePanelResult(
                    false,
                    pending.Request.Kind,
                    pending.Request.GameObjectId,
                    error: exception.Message));
            }
        }
    }

    public void Dispose()
    {
        lock (_lifetime)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
        }
        while (_pending.TryDequeue(out var pending))
        {
            pending.Completion.TrySetResult(Disposed(pending.Request));
        }
    }
}