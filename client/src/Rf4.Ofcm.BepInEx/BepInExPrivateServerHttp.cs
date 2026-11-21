using System.Net;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Rf4.Ofcm.BepInEx;

internal static class BepInExPrivateServerHttp
{
    public static HttpClient CreateClient(
        Uri endpoint,
        string? certificateSha256,
        bool allowUntrustedCertificate,
        TimeSpan timeout)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        var normalizedPin = NormalizeFingerprint(certificateSha256);
        var handler = new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (_, certificate, _, errors) =>
            {
                if (errors == SslPolicyErrors.None)
                {
                    return true;
                }
                if (certificate is not null && normalizedPin.Length > 0)
                {
                    var actual = Convert.ToHexString(
                        SHA256.HashData(certificate.GetRawCertData()));
                    if (string.Equals(actual, normalizedPin, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
                return allowUntrustedCertificate || IsLoopbackEndpoint(endpoint);
            }
        };
        return new HttpClient(handler) { Timeout = timeout };
    }

    public static bool UsesPrivateServerFallback(Uri endpoint, bool allowUntrustedCertificate) =>
        allowUntrustedCertificate || IsLoopbackEndpoint(endpoint);

    private static bool IsLoopbackEndpoint(Uri endpoint)
    {
        try
        {
            return Dns.GetHostAddresses(endpoint.Host).Any(IPAddress.IsLoopback);
        }
        catch
        {
            return false;
        }
    }

    private static string NormalizeFingerprint(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : value.Replace(":", string.Empty, StringComparison.Ordinal)
                .Replace(" ", string.Empty, StringComparison.Ordinal)
                .Trim();
}
