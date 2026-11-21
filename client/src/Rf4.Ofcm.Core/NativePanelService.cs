using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

public sealed class NativePanelService : INativePanelService
{
    private sealed class Binding
    {
        public Binding(
            string typeName,
            string idMember,
            string methodName,
            string? actionTypeName = null)
        {
            TypeName = typeName;
            IdMember = idMember;
            MethodName = methodName;
            ActionTypeName = actionTypeName;
        }

        public string TypeName { get; }
        public string IdMember { get; }
        public string MethodName { get; }
        public string? ActionTypeName { get; }
    }

    private static readonly IReadOnlyDictionary<NativePanelKind, Binding> Defaults =
        new Dictionary<NativePanelKind, Binding>
        {
            [NativePanelKind.Shop] = new(
                "RF4.Client.FishingScene.Shop", "storeID", "mhpbpfjpnkh"),
            [NativePanelKind.FishMarket] = new(
                "RF4.Client.FishingScene.FishMarket", "marketID", "aiikndchcbn"),
            [NativePanelKind.Cafe] = new(
                "RF4.Client.FishingScene.Cafe", "marketID", "eogglkmaamn",
                "RF4.Client.FishingScene.Cafe+__c"),
            [NativePanelKind.Workshop] = new(
                "RF4.Client.FishingScene.Workshop", "workshopID", "aiikndchcbn"),
            [NativePanelKind.ShopWorkshopStore] = new(
                "RF4.Client.FishingScene.ShopWorkshop", "storeID", "mhpbpfjpnkh"),
            [NativePanelKind.ShopWorkshopRepair] = new(
                "RF4.Client.FishingScene.ShopWorkshop", "workshopID", "nlobihfhpjn")
        };

    private readonly IGameInteropApi _interop;
    private readonly IGameReadOnlyApi _game;
    private readonly IOfcmLogger _logger;

    public NativePanelService(
        IGameInteropApi interop,
        IGameReadOnlyApi game,
        IOfcmLogger logger)
    {
        _interop = interop ?? throw new ArgumentNullException(nameof(interop));
        _game = game ?? throw new ArgumentNullException(nameof(game));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public bool IsAvailable => _interop.IsAvailable;

    public string StatusMessage => _interop.IsAvailable
        ? "Native fishing-scene panel adapter is available."
        : "Native fishing-scene panel adapter is unavailable.";

    public Task<NativePanelResult> OpenAsync(
        NativePanelRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Open(request));
    }

    private NativePanelResult Open(NativePanelRequest request)
    {
        if (!_interop.IsAvailable)
        {
            return Fail(request, "native interop is unavailable");
        }

        if (!string.IsNullOrWhiteSpace(request.SceneName) &&
            _game.TryGetScene(out var scene) &&
            scene is not null &&
            !string.Equals(scene.Name, request.SceneName, StringComparison.OrdinalIgnoreCase))
        {
            return Fail(request,
                $"scene mismatch: current={scene.Name}, required={request.SceneName}");
        }

        if (!Defaults.TryGetValue(request.Kind, out var defaultBinding))
        {
            return Fail(request, $"unsupported native panel kind: {request.Kind}");
        }

        var typeName = request.TypeName ?? defaultBinding.TypeName;
        var idMember = request.IdMember ?? defaultBinding.IdMember;
        var methodName = request.MethodName ?? defaultBinding.MethodName;
        var actionTypeName = request.ActionTypeName ?? defaultBinding.ActionTypeName;

        var objects = _interop.FindObjects(typeName, includeInactive: false);
        if (objects.Count == 0)
        {
            return Fail(request, $"native panel type not found in the current scene: {typeName}");
        }

        if (objects.Count > 256)
        {
            return Fail(request, $"native panel object count is unreasonable: {objects.Count}");
        }

        var candidates = new List<string>(Math.Min(objects.Count, 32));
        foreach (var target in objects)
        {
            if (!_interop.TryGetMember(target, idMember, out var rawId))
            {
                if (candidates.Count < 32)
                {
                    candidates.Add($"{target.NativeTypeName}:<missing {idMember}>");
                }
                continue;
            }

            var objectId = rawId?.ToString()?.Trim() ?? string.Empty;
            if (candidates.Count < 32)
            {
                candidates.Add($"{target.NativeTypeName}:{objectId}");
            }
            if (!string.Equals(objectId, request.GameObjectId, StringComparison.Ordinal))
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(actionTypeName))
            {
                if (_interop.TryInvoke(target, methodName, out _))
                {
                    _logger.Info(
                        $"Native panel opened: {request.Kind} {typeName} id={request.GameObjectId}.");
                    return new NativePanelResult(
                        true, request.Kind, request.GameObjectId, typeName);
                }

                return Fail(request, $"native open method failed: {typeName}.{methodName}");
            }

            var singletonReady = _interop.TryGetStaticMember(actionTypeName, "__9", out var actionInstance) ||
                                _interop.TryGetStaticMember(actionTypeName, "<>9", out actionInstance);
            if (!singletonReady || actionInstance is null)
            {
                return Fail(request, $"native action singleton unavailable: {actionTypeName}");
            }

            var actionTarget = new RawGameObjectRef(
                actionTypeName,
                actionTypeName,
                pointer: 0,
                actionInstance);
            if (_interop.TryInvoke(actionTarget, methodName, out _))
            {
                _logger.Info(
                    $"Native panel opened through action: {request.Kind} {typeName} id={request.GameObjectId}.");
                return new NativePanelResult(
                    true, request.Kind, request.GameObjectId, typeName);
            }

            return Fail(request, $"native action method failed: {actionTypeName}.{methodName}");
        }

        return Fail(request,
            $"native panel object id not found: {request.GameObjectId}; " +
            $"candidates=[{string.Join(", ", candidates)}]");
    }

    private NativePanelResult Fail(NativePanelRequest request, string error)
    {
        _logger.Warn($"Native panel open failed: {request.Kind}/{request.GameObjectId}: {error}");
        return new NativePanelResult(false, request.Kind, request.GameObjectId, error: error);
    }
}

internal sealed class UnavailableNativePanelService : INativePanelService
{
    public static UnavailableNativePanelService Instance { get; } = new();

    private UnavailableNativePanelService()
    {
    }

    public bool IsAvailable => false;
    public string StatusMessage => "No native panel adapter is attached.";

    public Task<NativePanelResult> OpenAsync(
        NativePanelRequest request,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new NativePanelResult(
            false,
            request?.Kind ?? NativePanelKind.Unknown,
            request?.GameObjectId ?? string.Empty,
            error: StatusMessage));
}