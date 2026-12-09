using System.Net;
using System.Security.Cryptography;
using BepInEx.Logging;

namespace Rf4.Ofcm.BepInEx;

internal sealed class OfcmAssetDownloader : IDisposable
{
    private readonly Uri _baseUri;
    private readonly Func<string?> _tokenProvider;
    private readonly ManualLogSource _log;
    private readonly HttpClient _http;
    private readonly string _cacheRoot;
    private readonly object _gate = new();
    private readonly HashSet<string> _inflight = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> _retryAfter = new(StringComparer.OrdinalIgnoreCase);
    private bool _disposed;

    public OfcmAssetDownloader(
        Uri handshakeEndpoint,
        string? certificateSha256,
        bool allowUntrustedCertificate,
        Func<string?> tokenProvider,
        ManualLogSource log)
    {
        ArgumentNullException.ThrowIfNull(handshakeEndpoint);
        _baseUri = new Uri(handshakeEndpoint.GetLeftPart(UriPartial.Authority));
        _tokenProvider = tokenProvider ?? throw new ArgumentNullException(nameof(tokenProvider));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _http = BepInExPrivateServerHttp.CreateClient(
            handshakeEndpoint,
            certificateSha256,
            allowUntrustedCertificate,
            TimeSpan.FromMinutes(30));
        _cacheRoot = Path.Combine(global::BepInEx.Paths.BepInExRootPath, "cache", "OFCM");
        Directory.CreateDirectory(_cacheRoot);
    }

    public string? GetCachedPath(string? sha256)
    {
        if (!IsValidHash(sha256))
        {
            return null;
        }
        var path = CachePath(sha256!);
        return File.Exists(path) && new FileInfo(path).Length > 0 ? path : null;
    }

    public void EnsureQueued(string? sha256)
    {
        if (_disposed || !IsValidHash(sha256) || GetCachedPath(sha256) is not null)
        {
            return;
        }
        var hash = sha256!.ToLowerInvariant();
        lock (_gate)
        {
            if (_inflight.Contains(hash))
            {
                return;
            }
            if (_retryAfter.TryGetValue(hash, out var retryAt) && retryAt > DateTime.UtcNow)
            {
                return;
            }
            _inflight.Add(hash);
            _retryAfter.Remove(hash);
        }
        _ = Task.Run(() => DownloadAsync(hash));
    }

    private async Task DownloadAsync(string sha256)
    {
        var temp = CachePath(sha256) + ".part";
        try
        {
            var token = _tokenProvider();
            if (string.IsNullOrWhiteSpace(token))
            {
                throw new InvalidOperationException("OFCM auth token is not available yet.");
            }
            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                new Uri(_baseUri, "/ofcm/v1/content/" + sha256));
            request.Headers.Authorization =
                new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token.Trim());
            var existingBytes = File.Exists(temp) ? new FileInfo(temp).Length : 0;
            if (existingBytes > 0)
            {
                request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(existingBytes, null);
            }
            using var response = await _http.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
            if (existingBytes > 0 && response.StatusCode != HttpStatusCode.PartialContent)
            {
                TryDelete(temp);
                existingBytes = 0;
            }
            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException($"HTTP {(int)response.StatusCode}");
            }
            await using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
            await using (var output = new FileStream(
                             temp,
                             existingBytes > 0 ? FileMode.Append : FileMode.Create,
                             FileAccess.Write,
                             FileShare.None,
                             1024 * 1024,
                             FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                await input.CopyToAsync(output).ConfigureAwait(false);
            }

            string actual;
            await using (var stream = File.OpenRead(temp))
            {
                using var sha = SHA256.Create(); actual = Convert.ToHexString(sha.ComputeHash(stream));
            }
            if (!string.Equals(actual, sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("OFCM content hash mismatch.");
            }
            File.Move(temp, CachePath(sha256), overwrite: true);
            _log.LogInfo($"OFCM content downloaded: {sha256}.");
        }
        catch (Exception exception)
        {
            TryDelete(temp);
            lock (_gate)
            {
                _retryAfter[sha256] = DateTime.UtcNow.AddSeconds(30);
            }
            _log.LogWarning($"OFCM content download failed for {sha256}: {exception.Message}");
        }
        finally
        {
            lock (_gate)
            {
                _inflight.Remove(sha256);
            }
        }
    }

    private string CachePath(string sha256) =>
        Path.Combine(_cacheRoot, sha256.ToLowerInvariant() + ".bundle");

    private static bool IsValidHash(string? value) =>
        value is { Length: 64 } && value.All(Uri.IsHexDigit);

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _http.Dispose();
    }
}


