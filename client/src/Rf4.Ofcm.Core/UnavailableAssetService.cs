using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

public sealed class UnavailableAssetService : IAssetService
{
    public static UnavailableAssetService Instance { get; } = new();

    private UnavailableAssetService()
    {
    }

    public bool TryLoadAsset(string contentId, out object? asset)
    {
        asset = null;
        return false;
    }

    public object? LoadAsset(string contentId) => null;

    public IReadOnlyList<object> LoadAllAssets(string contentId) => Array.Empty<object>();
}
