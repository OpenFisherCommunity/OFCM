using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

public static class OfcmNegotiationProtocol
{
    public const string Version = "ofcm.v1";
    public const string ItemBindingsPath = "/ofcm/v1/item-bindings";
}

public sealed class OfcmItemBindingResult
{
    public OfcmItemBindingResult(HttpStatusCode statusCode, string body)
    {
        StatusCode = statusCode;
        Body = body;
    }

    public HttpStatusCode StatusCode { get; }
    public string Body { get; }
}

public sealed class OfcmTokenCandidate
{
    public OfcmTokenCandidate(string name, string value)
    {
        Name = name;
        Value = value;
    }

    public string Name { get; }
    public string Value { get; }

    internal string Fingerprint()
    {
        var bytes = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Value));
        return Convert.ToHexString(bytes)[..12].ToLowerInvariant();
    }
}

public interface IOfcmTokenSource
{
    IReadOnlyList<OfcmTokenCandidate> GetCandidates();
}

public sealed class OfcmNegotiationResponse
{
    [JsonPropertyName("accepted")]
    public bool Accepted { get; set; }

    [JsonPropertyName("apiVersion")]
    public string? ApiVersion { get; set; }

    [JsonPropertyName("reason")]
    public string? Reason { get; set; }

    [JsonPropertyName("error")]
    public string? Error { get; set; }

    [JsonPropertyName("detail")]
    public string? Detail { get; set; }

    [JsonPropertyName("contentHash")]
    public string? ContentHash { get; set; }

    [JsonPropertyName("requiredContentHash")]
    public string? RequiredContentHash { get; set; }

    [JsonPropertyName("requiredCapabilities")]
    public IReadOnlyList<string> RequiredCapabilities { get; set; } = Array.Empty<string>();

    [JsonPropertyName("expiresAt")]
    public long ExpiresAt { get; set; }

    [JsonPropertyName("serverTime")]
    public long ServerTime { get; set; }
}

public sealed class OfcmNegotiationAttempt
{
    public OfcmNegotiationAttempt(
        OfcmTokenCandidate token,
        HttpStatusCode statusCode,
        OfcmNegotiationResponse? response,
        string? error,
        string rawBody = "")
    {
        Token = token;
        StatusCode = statusCode;
        Response = response;
        Error = error;
        RawBody = rawBody;
    }

    public OfcmTokenCandidate Token { get; }
    public HttpStatusCode StatusCode { get; }
    public OfcmNegotiationResponse? Response { get; }
    public string? Error { get; }
    public string RawBody { get; }
    public bool IsUnauthorized => StatusCode == HttpStatusCode.Unauthorized;
}

public sealed class OfcmContentNegotiationClient : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        // Old servers reject unknown fields, including explicit nulls.
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly HttpClient _http;
    private readonly bool _ownsHttpClient;

    public OfcmContentNegotiationClient(HttpClient? httpClient = null)
    {
        _http = httpClient ?? new HttpClient();
        _ownsHttpClient = httpClient is null;
    }

    public async Task<OfcmNegotiationAttempt> NegotiateAsync(
        Uri endpoint,
        OfcmTokenCandidate token,
        OfcmContentManifest manifest,
        string clientId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(token);
        ArgumentNullException.ThrowIfNull(manifest);
        if (string.IsNullOrWhiteSpace(token.Value))
        {
            throw new ArgumentException("Token value is required.", nameof(token));
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Value.Trim());
        request.Headers.UserAgent.ParseAdd($"OFCM/{OfcmApi.CurrentVersion}");
        request.Content = JsonContent.Create(new
        {
            apiVersion = OfcmNegotiationProtocol.Version,
            clientId,
            contentHash = manifest.Sha256,
            mods = manifest.Mods.Select(mod => new
            {
                id = mod.Id,
                version = mod.Version,
                contentHash = mod.ContentHash,
                contractHash = mod.ContractHash,
                sides = mod.Sides,
                requiresRuntime = mod.RequiresRuntime.Server.Count == 0 ? null : mod.RequiresRuntime
            }),
            capabilities = manifest.Capabilities,
            content = manifest.Content.Select(content => new
            {
                id = content.Id,
                ownerModId = content.OwnerModId,
                kind = content.Kind,
                displayName = content.DisplayName,
                properties = content.Properties,
                data = ParseJsonObject(content.DataJson)
            }),
            items = manifest.Items.Select(item => new
            {
                id = item.Id,
                systemId = item.SystemId,
                displayName = item.DisplayName,
                kind = item.Kind,
                brand = item.Brand,
                categoryId = item.CategoryId,
                numericId = item.NumericId,
                configType = item.ConfigType,
                configFields = item.ConfigFields,
                serverAttributes = ParseJsonObject(item.ServerAttributesJson),
                assetIds = item.AssetIds,
                templateSystemId = item.TemplateSystemId
            })
        }, options: JsonOptions);

        using var response = await _http.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        OfcmNegotiationResponse? parsed = null;
        if (!string.IsNullOrWhiteSpace(body))
        {
            try
            {
                parsed = JsonSerializer.Deserialize<OfcmNegotiationResponse>(body, JsonOptions);
            }
            catch (JsonException)
            {
                // 非 JSON 响应保留给调用方作为协议错误。
            }
        }

        return new OfcmNegotiationAttempt(token, response.StatusCode, parsed, body, body);
    }

    private static JsonElement ParseJsonObject(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            using var empty = JsonDocument.Parse("{}");
            return empty.RootElement.Clone();
        }

        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException("ServerAttributesJson must contain a JSON object.");
        }

        return document.RootElement.Clone();
    }

    public async Task<OfcmItemBindingResult> SubmitItemBindingsAsync(
        Uri handshakeEndpoint,
        OfcmTokenCandidate token,
        string contentHash,
        IReadOnlyDictionary<string, int> bindings,
        CancellationToken cancellationToken)
    {
        var authority = handshakeEndpoint.GetLeftPart(UriPartial.Authority);
        var endpoint = new Uri(authority + OfcmNegotiationProtocol.ItemBindingsPath);
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Value.Trim());
        request.Headers.UserAgent.ParseAdd($"OFCM/{OfcmApi.CurrentVersion}");
        request.Content = JsonContent.Create(new
        {
            contentHash,
            items = bindings
                .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => new
                {
                    systemId = pair.Key,
                    numericId = pair.Value
                })
        }, options: JsonOptions);

        using var response = await _http.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return new OfcmItemBindingResult(response.StatusCode, body);
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _http.Dispose();
        }
    }
}
