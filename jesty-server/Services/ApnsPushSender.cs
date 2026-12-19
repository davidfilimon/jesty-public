using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Jesty.Music.Api.Services;

public enum PushSendResult
{
    Sent,
    /// <summary>The token is dead (app uninstalled or token rotated) and can be dropped.</summary>
    InvalidToken,
    Failed
}

/// <summary>Sends one alert to one phone. Abstracted so the refresh job is testable.</summary>
public interface IPushSender
{
    bool IsConfigured { get; }

    Task<PushSendResult> SendAsync(
        string deviceToken,
        string title,
        string body,
        IReadOnlyDictionary<string, string>? data = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// APNs over its token-based HTTP/2 API: no third-party package, the JWT is signed
/// with the .p8 key from the Apple Developer account. Without a key the sender is
/// simply not configured and the in-app bell still works.
/// </summary>
public sealed class ApnsPushSender(
    IConfiguration configuration,
    IHttpClientFactory httpClientFactory,
    IHostEnvironment environment,
    ILogger<ApnsPushSender> logger) : IPushSender
{
    private const string HttpClientName = "apns";
    /// <summary>Apple rejects tokens older than an hour; renew well before that.</summary>
    private static readonly TimeSpan TokenLifetime = TimeSpan.FromMinutes(45);

    private readonly object _gate = new();
    private string? _cachedJwt;
    private DateTimeOffset _cachedJwtAt;

    private bool Enabled => configuration.GetValue("Push:Enabled", false);
    private string? KeyId => configuration["Push:KeyId"];
    private string? TeamId => configuration["Push:TeamId"];
    private string? BundleId => configuration["Push:BundleId"];

    private string Host => string.Equals(
        configuration["Push:Environment"],
        "sandbox",
        StringComparison.OrdinalIgnoreCase)
        ? "api.sandbox.push.apple.com"
        : "api.push.apple.com";

    /// <summary>The .p8 file, relative to the content root unless it is absolute.</summary>
    private string? KeyPath
    {
        get
        {
            var configured = configuration["Push:KeyPath"];
            if (string.IsNullOrWhiteSpace(configured))
            {
                return null;
            }

            return Path.IsPathRooted(configured)
                ? configured
                : Path.Combine(environment.ContentRootPath, configured);
        }
    }

    /// <summary>APNs tokens are 64+ hexadecimal characters; nothing else is a valid device token.</summary>
    public static bool IsValidDeviceToken(string? token)
    {
        if (string.IsNullOrEmpty(token) || token.Length is < 64 or > 200)
        {
            return false;
        }

        foreach (var character in token)
        {
            if (!char.IsAsciiHexDigit(character))
            {
                return false;
            }
        }

        return true;
    }

    public bool IsConfigured =>
        Enabled
        && !string.IsNullOrWhiteSpace(KeyId)
        && !string.IsNullOrWhiteSpace(TeamId)
        && !string.IsNullOrWhiteSpace(BundleId)
        && KeyPath is { } path
        && File.Exists(path);

    public async Task<PushSendResult> SendAsync(
        string deviceToken,
        string title,
        string body,
        IReadOnlyDictionary<string, string>? data = null,
        CancellationToken cancellationToken = default)
    {
        if (!IsConfigured || string.IsNullOrWhiteSpace(deviceToken))
        {
            return PushSendResult.Failed;
        }

        string jwt;
        try
        {
            jwt = GetOrCreateJwt(DateTimeOffset.UtcNow);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or CryptographicException)
        {
            logger.LogError(exception, "Could not read the APNs signing key.");
            return PushSendResult.Failed;
        }

        var client = httpClientFactory.CreateClient(HttpClientName);
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"https://{Host}/3/device/{Uri.EscapeDataString(deviceToken)}");
        request.Headers.Authorization = new AuthenticationHeaderValue("bearer", jwt);
        request.Headers.TryAddWithoutValidation("apns-topic", BundleId);
        request.Headers.TryAddWithoutValidation("apns-push-type", "alert");
        request.Headers.TryAddWithoutValidation("apns-priority", "10");
        request.Content = JsonContent.Create(new
        {
            aps = new
            {
                alert = new { title, body },
                sound = "default"
            },
            // Lets the app open the new-releases sheet or the matching chat when
            // the alert is tapped.
            jesty = data ?? new Dictionary<string, string> { ["kind"] = "releases" }
        });

        try
        {
            using var response = await client.SendAsync(request, cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                return PushSendResult.Sent;
            }

            if (response.StatusCode is HttpStatusCode.Gone or HttpStatusCode.BadRequest)
            {
                var reason = await ReadReasonAsync(response, cancellationToken);
                if (reason is "BadDeviceToken" or "DeviceTokenNotForTopic" or "Unregistered")
                {
                    return PushSendResult.InvalidToken;
                }
            }

            logger.LogWarning(
                "APNs answered {Status} for a notification.",
                (int)response.StatusCode);
            return PushSendResult.Failed;
        }
        catch (Exception exception) when (
            exception is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(exception, "Could not reach APNs.");
            return PushSendResult.Failed;
        }
    }

    private string GetOrCreateJwt(DateTimeOffset now)
    {
        lock (_gate)
        {
            if (_cachedJwt is not null && now - _cachedJwtAt < TokenLifetime)
            {
                return _cachedJwt;
            }

            var header = Base64Url(JsonSerializer.SerializeToUtf8Bytes(new
            {
                alg = "ES256",
                kid = KeyId
            }));
            var payload = Base64Url(JsonSerializer.SerializeToUtf8Bytes(new
            {
                iss = TeamId,
                iat = now.ToUnixTimeSeconds()
            }));
            var unsigned = Encoding.ASCII.GetBytes($"{header}.{payload}");

            using var key = ECDsa.Create();
            key.ImportFromPem(File.ReadAllText(KeyPath!));
            // APNs wants the raw R||S form, not the DER signature .NET uses by default.
            var signature = key.SignData(
                unsigned,
                HashAlgorithmName.SHA256,
                DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

            _cachedJwt = $"{header}.{payload}.{Base64Url(signature)}";
            _cachedJwtAt = now;
            return _cachedJwt;
        }
    }

    private static async Task<string?> ReadReasonAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        try
        {
            var body = await response.Content.ReadFromJsonAsync<ApnsError>(cancellationToken);
            return body?.Reason;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Base64Url(byte[] value) =>
        Convert.ToBase64String(value)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

    private sealed class ApnsError
    {
        public string? Reason { get; init; }
    }
}
