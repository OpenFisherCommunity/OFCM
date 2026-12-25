using System.Collections;
using System.Net;
using System.Net.Security;
using System.Security.Authentication;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using BepInEx.Logging;
using Rf4.Ofcm.Api;
using Rf4.Ofcm.Core;

namespace Rf4.Ofcm.BepInEx;

internal sealed class BepInExOfcmTokenSource : IOfcmTokenSource
{
    // Session-token string holders by obfuscated type name: 4.0.25034 ("nnfmkefpbdi") and 4.0.25696 ("JJIJJIJIJIII...").
    // Candidates from static properties are filtered by LooksLikeSessionToken before use.
    private static readonly string[] CandidateTypeNames = { "nnfmkefpbdi", "JJIJJIJIJIIIJIIIJJJJJJIIJJJIIJIIJJJJJJIJJJJIIII" };
    // The game can log out and in without unloading BepInEx. Keep only the
    // current session. Older candidates must never win a later negotiation.
    private static OfcmTokenCandidate? _currentLogin;
    internal static OfcmTokenCandidate? CurrentLogin => Volatile.Read(ref _currentLogin);

    private readonly string? _manualToken;
    private readonly ManualLogSource _log;
    private readonly bool _logCachedCandidates;
    private readonly object _gate = new();
    private List<OfcmTokenCandidate> _cached = new();
    private DateTime _nextScanUtc = DateTime.MinValue;
    private DateTime _lastCandidateLogUtc = DateTime.MinValue;
    private DateTime _lastPropertyScanLogUtc = DateTime.MinValue;

    public BepInExOfcmTokenSource(
        string? manualToken,
        ManualLogSource log,
        bool logCachedCandidates)
    {
        _manualToken = string.IsNullOrWhiteSpace(manualToken) ? null : manualToken.Trim();
        _log = log;
        _logCachedCandidates = logCachedCandidates;
    }

    public IReadOnlyList<OfcmTokenCandidate> GetCandidates()
    {
        var current = CurrentLogin;
        var candidates = new List<OfcmTokenCandidate>();
        if (_manualToken is not null)
        {
            candidates.Add(new OfcmTokenCandidate("config.AuthToken", _manualToken));
        }
        if (current is not null)
        {
            if (!string.Equals(_manualToken, current.Value, StringComparison.Ordinal))
            {
                candidates.Add(current);
            }
            return candidates;
        }

        lock (_gate)
        {
            candidates.AddRange(_cached);
        }

        return candidates;
    }

    // Unity/IL2CPP 静态属性只能在主线程读取；后台协商线程只消费缓存。
    public void RefreshFromMainThread()
    {
        if (DateTime.UtcNow < _nextScanUtc)
        {
            return;
        }

        _nextScanUtc = DateTime.UtcNow.AddMilliseconds(250);
        var candidates = new List<OfcmTokenCandidate>();
        foreach (var candidate in ScanStaticStringProperties())
        {
            if (!candidates.Any(existing =>
                    string.Equals(existing.Value, candidate.Value, StringComparison.Ordinal)))
            {
                candidates.Add(candidate);
            }
        }

        lock (_gate)
        {
            var changed = !CandidateSetEquals(_cached, candidates);
            _cached = candidates;
            if (changed && _logCachedCandidates && DateTime.UtcNow >= _lastCandidateLogUtc.AddSeconds(2))
            {
                _lastCandidateLogUtc = DateTime.UtcNow;
                foreach (var candidate in candidates)
                {
                    _log.LogInfo(
                        $"OFCM token candidate: {candidate.Name}, len={candidate.Value.Length}, " +
                        $"sha256={Fingerprint(candidate.Value)}.");
                }
            }
        }
    }

    private IEnumerable<OfcmTokenCandidate> ScanStaticStringProperties()
    {
        var types = LoadCandidateTypes();
        foreach (var type in types)
        {
            PropertyInfo[] properties;
            try
            {
                properties = type.GetProperties(BindingFlags.Public | BindingFlags.Static);
            }
            catch
            {
                continue;
            }

            foreach (var property in properties)
            {
                if (property.PropertyType != typeof(string) || property.GetIndexParameters().Length != 0)
                {
                    continue;
                }

                string? value;
                try
                {
                    value = property.GetValue(null) as string;
                }
                catch
                {
                    continue;
                }

                if (_logCachedCandidates &&
                    !string.IsNullOrEmpty(value) &&
                    DateTime.UtcNow >= _lastPropertyScanLogUtc.AddSeconds(5))
                {
                    _lastPropertyScanLogUtc = DateTime.UtcNow;
                    _log.LogInfo(
                        $"OFCM string property {type.Name}.{property.Name}: len={value.Length}, " +
                        $"sha256={Fingerprint(value)}.");
                }

                if (LooksLikeSessionToken(value))
                {
                    yield return new OfcmTokenCandidate($"{type.Name}.{property.Name}", value!);
                }
            }
        }
    }

    private static IEnumerable<Type> LoadCandidateTypes()
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type[] assemblyTypes;
            try
            {
                assemblyTypes = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException exception)
            {
                assemblyTypes = exception.Types.Where(type => type is not null).Cast<Type>().ToArray();
            }
            catch
            {
                continue;
            }

            foreach (var type in assemblyTypes)
            {
                if (CandidateTypeNames.Contains(type.Name, StringComparer.Ordinal))
                {
                    yield return type;
                }
            }
        }
    }

    internal static void CaptureObservedToken(string source, string? value)
    {
        if (!LooksLikeSessionToken(value))
        {
            return;
        }

        var trimmed = value!.Trim();
        // Capture is a login boundary, including a repeat of the same token.
        Interlocked.Exchange(ref _currentLogin, new OfcmTokenCandidate(source, trimmed));
    }

    internal static bool LooksLikeSessionToken(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length < 16 || value.Length > 8192)
        {
            return false;
        }

        var trimmed = value.Trim();
        var segments = trimmed.Split('|');
        if (segments.Length == 4 &&
            segments[2].Length >= 3 &&
            segments[2].All(ch => ch >= '0' && ch <= '9'))
        {
            return true;
        }

        return (trimmed.Length == 32 || trimmed.Length == 48) && trimmed.All(IsHexDigit);
    }

    private static bool IsHexDigit(char value) =>
        (value >= '0' && value <= '9') ||
        (value >= 'a' && value <= 'f') ||
        (value >= 'A' && value <= 'F');

    internal static string Fingerprint(string value)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(hash)[..12].ToLowerInvariant();
    }

    private static bool CandidateSetEquals(
        IReadOnlyList<OfcmTokenCandidate> left,
        IReadOnlyList<OfcmTokenCandidate> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        for (var index = 0; index < left.Count; index++)
        {
            if (!string.Equals(left[index].Name, right[index].Name, StringComparison.Ordinal) ||
                !string.Equals(left[index].Value, right[index].Value, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }
}

internal sealed class BepInExOfcmNegotiationRunner : IDisposable
{
    private readonly OfcmContentNegotiationClient _client;
    private readonly BepInExOfcmTokenSource _tokenSource;
    private readonly OfcmContentManifest _manifest;
    private readonly Uri _endpoint;
    private readonly ManualLogSource _log;
    private readonly TimeSpan _fastRetryWindow;
    private readonly int _pollMilliseconds;
    private readonly CancellationTokenSource _cts = new();
    private readonly object _stateGate = new();

    private Task? _negotiationTask;
    private Task? _bindingTask;
    private OfcmTokenCandidate? _acceptedToken;
    private readonly LoginBindings _bindings = new();
    private int _disposed;

    public BepInExOfcmNegotiationRunner(
        string endpoint,
        string? manualToken,
        OfcmContentManifest manifest,
        ManualLogSource log,
        int timeoutSeconds,
        int pollMilliseconds,
        bool logTokenCandidates,
        string? certificateSha256,
        bool allowUntrustedCertificate)
    {
        _endpoint = new Uri(endpoint, UriKind.Absolute);
        _manifest = manifest;
        _log = log;
        _client = new OfcmContentNegotiationClient(
            BepInExPrivateServerHttp.CreateClient(_endpoint, certificateSha256, allowUntrustedCertificate, TimeSpan.FromSeconds(12)));
        if (BepInExPrivateServerHttp.UsesPrivateServerFallback(_endpoint, allowUntrustedCertificate))
        {
            _log.LogWarning(
                $"OFCM negotiation TLS validation fallback enabled for {_endpoint.Host} " +
                "(private-server only; pin ServerCertificateSha256 for remote hosts).");
        }
        _fastRetryWindow = TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, 1, 600));
        _pollMilliseconds = Math.Clamp(pollMilliseconds, 100, 5000);
        _tokenSource = new BepInExOfcmTokenSource(manualToken, log, logTokenCandidates);
    }

    public OfcmTokenCandidate? AcceptedToken
    {
        get
        {
            lock (_stateGate)
            {
                return _bindings.Matches(BepInExOfcmTokenSource.CurrentLogin) ? _acceptedToken : null;
            }
        }
    }

    public void Start()
    {
        lock (_stateGate)
        {
            if (_disposed != 0 || _negotiationTask is not null)
            {
                return;
            }
            var epoch = _bindings.Begin(BepInExOfcmTokenSource.CurrentLogin);
            _negotiationTask = Task.Run(() => RunNegotiationAsync(epoch));
        }
    }

    public void RefreshTokenCache()
    {
        // Login state must be sampled on the Unity main thread. The network loop
        // consumes only the cache populated here.
        if (Volatile.Read(ref _disposed) != 0) return;
        var current = BepInExOfcmTokenSource.CurrentLogin;
        lock (_stateGate)
        {
            if (_disposed != 0) return;
            if (!_bindings.Matches(current))
            {
                _acceptedToken = null;
                _bindingTask = null;
                var epoch = _bindings.Begin(current);
                _negotiationTask = Task.Run(() => RunNegotiationAsync(epoch));
                _log.LogInfo("OFCM login changed, rebinding this session's content and inventory.");
            }
            if (_acceptedToken != null || current != null) return;
        }
        _tokenSource.RefreshFromMainThread();
    }

    public void SubmitItemBindings(IReadOnlyDictionary<string, int> bindings)
    {
        if (bindings.Count == 0 || Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        lock (_stateGate)
        {
            _bindings.Update(bindings);
        }

        EnsureBindingSubmission();
    }

    private void EnsureBindingSubmission()
    {
        lock (_stateGate)
        {
            if (_disposed != 0 || _bindingTask is { IsCompleted: false })
            {
                return;
            }
            if (_acceptedToken == null || _bindings.Pending == null) return;
            var epoch = _bindings.Generation;
            _bindingTask = Task.Run(() => SubmitPendingItemBindingsAsync(epoch));
            var startedVersion = _bindings.Version;
            _ = _bindingTask.ContinueWith(done =>
            {
                lock (_stateGate)
                {
                    if (ReferenceEquals(done, _bindingTask) && epoch == _bindings.Generation &&
                        _bindings.Pending != null && startedVersion != _bindings.Version)
                        EnsureBindingSubmission();
                }
            }, TaskScheduler.Default);
        }
    }

    private async Task SubmitPendingItemBindingsAsync(long epoch)
    {
        var retryDelay = TimeSpan.FromMilliseconds(Math.Max(_pollMilliseconds, 1000));
        while (!_cts.IsCancellationRequested && epoch == _bindings.Generation)
        {
            OfcmTokenCandidate? token;
            IReadOnlyDictionary<string, int>? bindings;
            long version;
            lock (_stateGate)
            {
                if (epoch != _bindings.Generation) return;
                token = _acceptedToken;
                bindings = _bindings.Pending;
                version = _bindings.Version;
            }

            // The catalog can become ready before negotiation. Keep the snapshot
            // pending; the negotiation loop starts this worker again on acceptance.
            if (token is null || bindings is null)
            {
                return;
            }

            try
            {
                var result = await _client.SubmitItemBindingsAsync(
                    _endpoint,
                    token,
                    _manifest.Sha256,
                    bindings,
                    _cts.Token).ConfigureAwait(false);

                if ((int)result.StatusCode is >= 200 and < 300)
                {
                    _log.LogInfo($"OFCM item numeric IDs bound: items={bindings.Count}.");
                    lock (_stateGate)
                    {
                        if (epoch != _bindings.Generation) return;
                        if (_bindings.Complete(epoch, version))
                        {
                            return;
                        }
                    }
                    retryDelay = TimeSpan.FromMilliseconds(Math.Max(_pollMilliseconds, 1000));
                    continue;
                }

                if (result.StatusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests ||
                    (int)result.StatusCode >= 500)
                {
                    _log.LogWarning(
                        $"OFCM item binding temporarily failed: HTTP {(int)result.StatusCode}: " +
                        Truncate(result.Body, 240));
                }
                else
                {
                    _log.LogWarning(
                        $"OFCM item binding rejected: HTTP {(int)result.StatusCode}: " +
                        Truncate(result.Body, 300));
                    return;
                }
            }
            catch (OperationCanceledException) when (_cts.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                _log.LogWarning($"OFCM item binding retry pending: {exception.Message}");
            }

            try
            {
                await Task.Delay(retryDelay, _cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            retryDelay = TimeSpan.FromMilliseconds(Math.Min(retryDelay.TotalMilliseconds * 2, 15000));
        }
    }

    private async Task RunNegotiationAsync(long epoch)
    {
        var fastRetryUntil = DateTime.UtcNow + _fastRetryWindow;
        var attempt = 0;
        var lastError = string.Empty;
        var slowRetryLogged = false;

        while (!_cts.IsCancellationRequested && epoch == _bindings.Generation)
        {
            attempt++;
            var candidates = _tokenSource.GetCandidates();
            foreach (var candidate in candidates)
            {
                if (epoch != _bindings.Generation) return;
                try
                {
                    var result = await _client.NegotiateAsync(
                        _endpoint,
                        candidate,
                        _manifest,
                        $"OFCM/{OfcmApi.CurrentVersion}",
                        _cts.Token).ConfigureAwait(false);

                    if (result.IsUnauthorized)
                    {
                        continue;
                    }

                    if (result.Response is not null)
                    {
                        if (result.Response.Accepted)
                        {
                            lock (_stateGate)
                            {
                                if (epoch != _bindings.Generation || _disposed != 0) return;
                                if (!_bindings.Matches(BepInExOfcmTokenSource.CurrentLogin)) return;
                                _acceptedToken = candidate;
                            }
                            _log.LogInfo(
                                $"OFCM content accepted by server: token={candidate.Name}, " +
                                $"sha256={_manifest.Sha256}, capabilities={string.Join(",", _manifest.Capabilities)}, " +
                                $"expires={result.Response.ExpiresAt}.");
                            EnsureBindingSubmission();
                            return;
                        }

                        _log.LogError(
                            $"OFCM content rejected by server: reason={result.Response.Reason ?? "unknown"}, " +
                            $"error={result.Response.Error ?? "n/a"}, detail={result.Response.Detail ?? "n/a"}, " +
                            $"required_hash={result.Response.RequiredContentHash ?? "n/a"}, " +
                            $"required_capabilities={string.Join(",", result.Response.RequiredCapabilities)}, " +
                            $"body={Truncate(result.RawBody, 500)}.");
                        return;
                    }

                    var status = (int)result.StatusCode;
                    lastError = $"HTTP {status}: {Truncate(result.Error, 240)}";
                    if (status >= 400 && status < 500 && status != 408 && status != 429)
                    {
                        _log.LogWarning($"OFCM negotiation endpoint returned {lastError}.");
                        return;
                    }
                }
                catch (OperationCanceledException) when (_cts.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception exception)
                {
                    lastError = exception.Message;
                }
            }

            if (attempt == 1 || attempt % 10 == 0)
            {
                _log.LogInfo(
                    $"OFCM negotiation waiting for login token/server " +
                    $"(attempt={attempt}, candidates={candidates.Count}, last_error={lastError}).");
            }

            var now = DateTime.UtcNow;
            var delayMilliseconds = _pollMilliseconds;
            if (now >= fastRetryUntil)
            {
                delayMilliseconds = Math.Max(delayMilliseconds, 5000);
                if (!slowRetryLogged)
                {
                    slowRetryLogged = true;
                    _log.LogWarning(
                        $"OFCM negotiation exceeded the initial {_fastRetryWindow.TotalSeconds:F0}s wait; " +
                        "continuing background retries every 5-30 seconds until the server is available.");
                }
            }

            try
            {
                await Task.Delay(delayMilliseconds, _cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private static string Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        return value.Length <= maxLength ? value : value[..maxLength];
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _cts.Cancel();
        try
        {
            Task.WaitAll(
                new[] { _negotiationTask, _bindingTask }
                    .Where(task => task is not null)
                    .Cast<Task>()
                    .ToArray(),
                TimeSpan.FromSeconds(2));
        }
        catch
        {
            // shutdown best effort
        }

        _client.Dispose();
        _cts.Dispose();
    }
}
