namespace Rf4.Ofcm.Api;

public interface IAssetService
{
    bool TryLoadAsset(string contentId, out object? asset);
    object? LoadAsset(string contentId);
    IReadOnlyList<object> LoadAllAssets(string contentId);

    T? LoadAsset<T>(string contentId) where T : class =>
        LoadAsset(contentId) as T;
}
