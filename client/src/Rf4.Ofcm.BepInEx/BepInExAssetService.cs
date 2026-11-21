using System.Collections;
using System.Reflection;
using BepInEx.Logging;
using Rf4.Ofcm.Api;
using Rf4.Ofcm.Core;

namespace Rf4.Ofcm.BepInEx;

internal sealed class BepInExAssetService : IAssetService
{
    private sealed record BundleSpec(
        string ContentId,
        string BundleFile,
        string AssetPath,
        IReadOnlyList<string> Dependencies,
        AssetBundleMetadata Metadata);

    private readonly ManualLogSource _log;
    private readonly Dictionary<string, object> _loadedBundles = new(StringComparer.Ordinal);
    private readonly Dictionary<string, BundleSpec> _specs = new(StringComparer.Ordinal);
    private readonly HashSet<string> _loading = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyList<object>> _assetCache = new(StringComparer.Ordinal);
    private OfcmHost? _host;
    private OfcmAssetDownloader? _downloader;
    private string? _runtimeUnityVersion;
    private bool _runtimeUnityVersionLoaded;

    public BepInExAssetService(ManualLogSource log)
    {
        _log = log;
    }

    public void AttachDownloader(OfcmAssetDownloader downloader) => _downloader = downloader;

    public void Attach(OfcmHost host)
    {
        _host = host;
        _specs.Clear();
        foreach (var asset in host.Content.Assets)
        {
            _specs[asset.Id] = new BundleSpec(
                asset.Id,
                asset.BundleFile,
                asset.AssetPath,
                asset.Dependencies,
                asset.BundleMetadata);
        }
        foreach (var map in host.Content.Maps.Where(map => !string.IsNullOrWhiteSpace(map.AssetBundleFile)))
        {
            _specs[map.Id] = new BundleSpec(
                map.Id,
                map.AssetBundleFile!,
                map.SceneAssetPath ?? string.Empty,
                map.Dependencies,
                map.BundleMetadata);
        }
    }

    public bool PreloadAll()
    {
        var success = true;
        foreach (var contentId in _specs.Keys.OrderBy(value => value, StringComparer.Ordinal))
        {
            if (_specs.TryGetValue(contentId, out var spec))
            {
                _downloader?.EnsureQueued(spec.Metadata.Sha256);
            }
            success &= TryGetBundle(contentId, out _);
        }

        return success;
    }

    public bool TryLoadAsset(string contentId, out object? asset)
    {
        asset = LoadAsset(contentId);
        return asset is not null;
    }

    public object? LoadAsset(string contentId)
    {
        if (!_specs.TryGetValue(contentId, out var spec) || string.IsNullOrWhiteSpace(spec.AssetPath))
        {
            _log.LogWarning($"OFCM asset not found or has no assetPath: {contentId}");
            return null;
        }

        if (_assetCache.TryGetValue(contentId, out var cached) && cached.Count > 0)
        {
            return cached[0];
        }

        if (!TryGetBundle(contentId, out var bundle) || bundle is null)
        {
            return null;
        }

        try
        {
            var method = FindLoadAssetMethod(bundle.GetType(), spec.AssetPath);
            if (method is null)
            {
                _log.LogWarning($"AssetBundle.LoadAsset method not found for {contentId}.");
                return null;
            }

            var value = method.Invoke(bundle, new[] { (object)spec.AssetPath });
            if (value is null)
            {
                _log.LogWarning($"Asset not found: {contentId} -> {spec.AssetPath}");
                return null;
            }

            _assetCache[contentId] = new[] { value };
            return value;
        }
        catch (Exception exception)
        {
            _log.LogWarning($"LoadAsset failed: {contentId} -> {spec.AssetPath}: {exception.Message}");
            return null;
        }
    }

    public IReadOnlyList<object> LoadAllAssets(string contentId)
    {
        if (_assetCache.TryGetValue(contentId, out var cached))
        {
            return cached;
        }
        if (!TryGetBundle(contentId, out var bundle) || bundle is null)
        {
            return Array.Empty<object>();
        }

        try
        {
            var method = bundle.GetType().GetMethod("LoadAllAssets", Type.EmptyTypes);
            if (method is null)
            {
                return Array.Empty<object>();
            }
            var value = method.Invoke(bundle, null);
            var assets = ToObjectList(value);
            _assetCache[contentId] = assets;
            return assets;
        }
        catch (Exception exception)
        {
            _log.LogWarning($"LoadAllAssets failed: {contentId}: {exception.Message}");
            return Array.Empty<object>();
        }
    }

    private bool TryGetBundle(string contentId, out object? bundle)
    {
        if (_loadedBundles.TryGetValue(contentId, out bundle))
        {
            return true;
        }
        if (!_specs.TryGetValue(contentId, out var spec))
        {
            _log.LogWarning($"OFCM bundle content not registered: {contentId}");
            return false;
        }
        if (!_loading.Add(contentId))
        {
            _log.LogWarning($"OFCM bundle dependency cycle detected at {contentId}.");
            return false;
        }

        try
        {
            foreach (var dependency in spec.Dependencies)
            {
                if (!TryGetBundle(dependency, out _))
                {
                    _log.LogWarning($"OFCM bundle dependency failed: {contentId} -> {dependency}");
                    return false;
                }
            }

            var path = ResolveModFile(contentId, spec.BundleFile);
            if (path is null)
            {
                return false;
            }

            var integrity = AssetBundleIntegrityVerifier.Verify(
                path,
                spec.Metadata,
                GetRuntimeUnityVersion());
            if (!integrity.IsValid)
            {
                _log.LogError($"OFCM AssetBundle integrity check failed for {contentId}: {integrity.Error}");
                return false;
            }

            var bundleType = FindType("UnityEngine.AssetBundle");
            var loadFromFile = bundleType?.GetMethod(
                "LoadFromFile",
                BindingFlags.Public | BindingFlags.Static,
                binder: null,
                types: new[] { typeof(string) },
                modifiers: null);
            if (loadFromFile is null)
            {
                _log.LogWarning("UnityEngine.AssetBundle.LoadFromFile is unavailable.");
                return false;
            }

            bundle = loadFromFile.Invoke(null, new object[] { path });
            if (bundle is null)
            {
                _log.LogWarning($"AssetBundle failed to load: {path}");
                return false;
            }

            _loadedBundles[contentId] = bundle;
            _log.LogInfo($"Loaded OFCM AssetBundle: {contentId} -> {path}");
            return true;
        }
        catch (Exception exception)
        {
            _log.LogWarning($"OFCM AssetBundle loading failed for {contentId}: {exception.Message}");
            return false;
        }
        finally
        {
            _loading.Remove(contentId);
        }
    }

    private string? ResolveModFile(string contentId, string relativePath)
    {
        var host = _host;
        if (host is null)
        {
            return null;
        }

        var owner = host.ModDirectories.Keys
            .Where(id => contentId.StartsWith(id + ".", StringComparison.Ordinal))
            .OrderByDescending(id => id.Length)
            .FirstOrDefault();
        if (owner is null || !host.ModDirectories.TryGetValue(owner, out var modDirectory))
        {
            _log.LogWarning($"Unable to resolve owning mod directory for asset '{contentId}'.");
            return null;
        }

        var root = Path.GetFullPath(modDirectory);
        var candidate = Path.GetFullPath(Path.Combine(root, relativePath));
        var prefix = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
                     Path.DirectorySeparatorChar;
        if (candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && File.Exists(candidate))
        {
            return candidate;
        }

        if (_specs.TryGetValue(contentId, out var spec))
        {
            var cached = _downloader?.GetCachedPath(spec.Metadata.Sha256);
            if (!string.IsNullOrWhiteSpace(cached))
            {
                return cached;
            }
        }
        _log.LogWarning($"OFCM asset file not found locally or in cache: {relativePath}");
        return null;
    }

    private string? GetRuntimeUnityVersion()
    {
        if (_runtimeUnityVersionLoaded)
        {
            return _runtimeUnityVersion;
        }

        _runtimeUnityVersionLoaded = true;
        try
        {
            var applicationType = FindType("UnityEngine.Application");
            var property = applicationType?.GetProperty(
                "unityVersion",
                BindingFlags.Public | BindingFlags.Static);
            _runtimeUnityVersion = property?.GetValue(null) as string;
        }
        catch (Exception exception)
        {
            _log.LogWarning($"Unable to read UnityEngine.Application.unityVersion: {exception.Message}");
        }

        if (string.IsNullOrWhiteSpace(_runtimeUnityVersion))
        {
            _log.LogWarning("Game Unity version is unavailable; bundle Unity-version metadata cannot be checked.");
            _runtimeUnityVersion = null;
        }

        return _runtimeUnityVersion;
    }

    private static MethodInfo? FindLoadAssetMethod(Type bundleType, string assetPath)
    {
        var direct = bundleType.GetMethod(
            "LoadAsset",
            BindingFlags.Public | BindingFlags.Instance,
            binder: null,
            types: new[] { typeof(string) },
            modifiers: null);
        if (direct is not null)
        {
            return direct;
        }

        var generic = bundleType.GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .FirstOrDefault(method => method.Name == "LoadAsset" && method.IsGenericMethodDefinition &&
                                       method.GetParameters().Length == 1);
        return generic?.MakeGenericMethod(FindType("UnityEngine.Object") ?? typeof(object));
    }

    private static IReadOnlyList<object> ToObjectList(object? value)
    {
        if (value is null)
        {
            return Array.Empty<object>();
        }
        if (value is object[] array)
        {
            return array;
        }
        if (value is IEnumerable enumerable)
        {
            return enumerable.Cast<object?>().Where(item => item is not null).Cast<object>().ToList();
        }
        return new[] { value };
    }

    private static Type? FindType(string fullName)
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            try
            {
                var type = assembly.GetType(fullName, throwOnError: false, ignoreCase: false);
                if (type is not null)
                {
                    return type;
                }
            }
            catch
            {
                // ignore partially loaded assemblies
            }
        }
        return null;
    }
}
