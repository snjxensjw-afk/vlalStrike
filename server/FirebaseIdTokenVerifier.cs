using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

namespace VlalStrike.Server;

/// <summary>
/// Verifies Firebase Authentication ID tokens for a configured Firebase project.
/// This is deliberately separate from the legacy CHello flow until the client
/// can obtain and send real Firebase ID tokens.
/// </summary>
public sealed class FirebaseIdTokenVerifier
{
    private const string CertificateUrl =
        "https://www.googleapis.com/robot/v1/metadata/x509/securetoken@system.gserviceaccount.com";
    private const int MaxTokenLength = 16 * 1024;
    private static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(5);
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(5)
    };

    private readonly string _projectId;
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private Dictionary<string, X509Certificate2> _certificates = new(StringComparer.Ordinal);
    private DateTimeOffset _certificatesExpireAt = DateTimeOffset.MinValue;

    public FirebaseIdTokenVerifier(string projectId, HttpClient? httpClient = null)
    {
        if (string.IsNullOrWhiteSpace(projectId) || projectId.Length > 128 ||
            projectId.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_')))
            throw new ArgumentException("A valid Firebase project ID is required.", nameof(projectId));

        _projectId = projectId;
        _http = httpClient ?? Http;
    }

    /// <summary>
    /// Returns the verified Firebase UID, or null for any invalid/unverifiable token.
    /// Network and certificate refresh work is asynchronous; callers must not block
    /// the LiteNetLib receive callback waiting for this method.
    /// </summary>
    public async Task<string?> VerifyUidAsync(string? token, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > MaxTokenLength)
            return null;

        string[] parts = token.Split('.');
        if (parts.Length != 3 || parts.Any(string.IsNullOrEmpty))
            return null;

        try
        {
            byte[] headerBytes = DecodeSegment(parts[0]);
            byte[] payloadBytes = DecodeSegment(parts[1]);
            byte[] signature = DecodeSegment(parts[2]);
            using JsonDocument headerDoc = JsonDocument.Parse(headerBytes);
            using JsonDocument payloadDoc = JsonDocument.Parse(payloadBytes);
            JsonElement header = headerDoc.RootElement;
            JsonElement payload = payloadDoc.RootElement;

            if (!header.TryGetProperty("typ", out JsonElement typ) ||
                typ.ValueKind != JsonValueKind.String || typ.GetString() != "JWT" ||
                !header.TryGetProperty("alg", out JsonElement alg) ||
                alg.ValueKind != JsonValueKind.String || alg.GetString() != "RS256" ||
                !header.TryGetProperty("kid", out JsonElement kidElement) ||
                kidElement.ValueKind != JsonValueKind.String)
                return null;

            string? kid = kidElement.GetString();
            if (string.IsNullOrWhiteSpace(kid) || kid.Length > 256)
                return null;

            Dictionary<string, X509Certificate2> certs =
                await GetCertificatesAsync(cancellationToken).ConfigureAwait(false);
            if (!certs.TryGetValue(kid, out X509Certificate2? certificate))
            {
                // A key rotation may have happened between cache refreshes.
                await RefreshCertificatesAsync(cancellationToken, force: true).ConfigureAwait(false);
                certs = _certificates;
                if (!certs.TryGetValue(kid, out certificate))
                    return null;
            }

            DateTime utcNow = DateTime.UtcNow;
            if (certificate.NotBefore.ToUniversalTime() > utcNow.Add(ClockSkew) ||
                certificate.NotAfter.ToUniversalTime() < utcNow.Subtract(ClockSkew))
                return null;

            using RSA? rsa = certificate.GetRSAPublicKey();
            if (rsa == null) return null;
            byte[] signedBytes = Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]);
            if (!rsa.VerifyData(signedBytes, signature, HashAlgorithmName.SHA256,
                    RSASignaturePadding.Pkcs1))
                return null;

            DateTimeOffset now = DateTimeOffset.UtcNow;
            if (!HasStringClaim(payload, "iss", "https://securetoken.google.com/" + _projectId) ||
                !HasStringClaim(payload, "aud", _projectId) ||
                !payload.TryGetProperty("sub", out JsonElement sub) ||
                sub.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(sub.GetString()) || sub.GetString()!.Length > 128)
                return null;

            if (!TryUnixClaim(payload, "exp", out long exp) ||
                !TryUnixClaim(payload, "iat", out long iat) ||
                !TryUnixClaim(payload, "auth_time", out long authTime))
                return null;

            DateTimeOffset expires = DateTimeOffset.FromUnixTimeSeconds(exp);
            DateTimeOffset issued = DateTimeOffset.FromUnixTimeSeconds(iat);
            DateTimeOffset authenticated = DateTimeOffset.FromUnixTimeSeconds(authTime);
            if (expires <= now - ClockSkew ||
                issued > now + ClockSkew ||
                authenticated > now + ClockSkew ||
                issued > expires ||
                authenticated > expires ||
                authenticated > issued + ClockSkew)
                return null;

            if (payload.TryGetProperty("nbf", out JsonElement nbfElement))
            {
                if (nbfElement.ValueKind != JsonValueKind.Number ||
                    !nbfElement.TryGetInt64(out long nbf) ||
                    DateTimeOffset.FromUnixTimeSeconds(nbf) > now + ClockSkew)
                    return null;
            }

            return sub.GetString();
        }
        catch (Exception ex) when (ex is FormatException or JsonException or
                                   CryptographicException or ArgumentException or
                                   OverflowException or HttpRequestException or
                                   TaskCanceledException or InvalidOperationException)
        {
            return null;
        }
    }

    private async Task<Dictionary<string, X509Certificate2>> GetCertificatesAsync(
        CancellationToken cancellationToken)
    {
        if (_certificates.Count != 0 && DateTimeOffset.UtcNow < _certificatesExpireAt)
            return _certificates;

        await RefreshCertificatesAsync(cancellationToken, force: false).ConfigureAwait(false);
        return _certificates;
    }

    private async Task RefreshCertificatesAsync(CancellationToken cancellationToken, bool force)
    {
        await _refreshLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!force && _certificates.Count != 0 &&
                DateTimeOffset.UtcNow < _certificatesExpireAt)
                return;

            using HttpResponseMessage response = await _http.GetAsync(
                CertificateUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            byte[] body = await response.Content.ReadAsByteArrayAsync(cancellationToken)
                .ConfigureAwait(false);
            if (body.Length == 0 || body.Length > 1024 * 1024)
                throw new HttpRequestException("Firebase certificate response size is invalid.");

            using JsonDocument document = JsonDocument.Parse(body);
            Dictionary<string, X509Certificate2> next = new(StringComparer.Ordinal);
            foreach (JsonProperty property in document.RootElement.EnumerateObject())
            {
                if (property.Name.Length == 0 || property.Name.Length > 256 ||
                    property.Value.ValueKind != JsonValueKind.String)
                    continue;

                string? pem = property.Value.GetString();
                if (string.IsNullOrWhiteSpace(pem)) continue;
                try
                {
                    next[property.Name] = X509Certificate2.CreateFromPem(pem);
                }
                catch (CryptographicException)
                {
                    // Ignore malformed entries; a missing matching key fails closed.
                }
            }

            if (next.Count == 0)
                throw new HttpRequestException("No usable Firebase signing certificates were returned.");

            // Existing dictionaries may still be in use by concurrent token checks.
            // Keep the small previous certificate set alive until process exit.
            _certificates = next;

            TimeSpan maxAge = TimeSpan.FromHours(1);
            CacheControlHeaderValue? cache = response.Headers.CacheControl;
            if (cache?.MaxAge is TimeSpan advertised && advertised > TimeSpan.Zero)
                maxAge = advertised;
            _certificatesExpireAt = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(
                Math.Clamp(maxAge.TotalSeconds, 60, 86400));
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    private static bool HasStringClaim(JsonElement payload, string name, string expected) =>
        payload.TryGetProperty(name, out JsonElement value) &&
        value.ValueKind == JsonValueKind.String &&
        string.Equals(value.GetString(), expected, StringComparison.Ordinal);

    private static bool TryUnixClaim(JsonElement payload, string name, out long value)
    {
        value = 0;
        return payload.TryGetProperty(name, out JsonElement claim) &&
               claim.ValueKind == JsonValueKind.Number &&
               claim.TryGetInt64(out value) && value > 0;
    }

    private static byte[] DecodeSegment(string segment)
    {
        string base64 = segment.Replace('-', '+').Replace('_', '/');
        base64 += new string('=', (4 - base64.Length % 4) % 4);
        return Convert.FromBase64String(base64);
    }
}
