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
    private int _disposed;

    public BepInExNativePanelService(
        IGameInteropApi interop,
        IGameReadOnlyApi game,
        IOfcmLogger logger)
    {
        _inner = new NativePanelService(interop, game, logger);
    }

    public bool IsAvailable => Volatile.Read(ref _disposed) == 0 && _inner.IsAvailable;
    public string StatusMessage => _inner.StatusMessage;

    public Task<NativePanelResult> OpenAsync(
        NativePanelRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Volatile.Read(ref _disposed) != 0)
        {
            return Task.FromResult(new NativePanelResult(
                false, request.Kind, request.GameObjectId, error: "native panel service is disposed"));
        }
        if (!_inner.IsAvailable)
        {
            return _inner.OpenAsync(request, cancellationToken);
        }
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<NativePanelResult>(cancellationToken);
        }

        var completion = new TaskCompletionSource<NativePanelResult>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        _pending.Enqueue(new PendingRequest(request, cancellationToken, completion));
        return completion.Task;
    }

    public NativePanelResult OpenNow(NativePanelRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Volatile.Read(ref _disposed) != 0)
        {
            return new NativePanelResult(
                false, request.Kind, request.GameObjectId, error: "native panel service is disposed");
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
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }
        while (_pending.TryDequeue(out var pending))
        {
            pending.Completion.TrySetResult(new NativePanelResult(
                false,
                pending.Request.Kind,
                pending.Request.GameObjectId,
                error: "native panel service is disposed"));
        }
    }
}