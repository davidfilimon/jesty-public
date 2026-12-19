using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Jesty.Music.Api.Services;

/// <summary>
/// A one-line code that hands another server everything it needs to pull from
/// this one: the address, the sync key and a display name. It is shown only when
/// an admin asks for it, and it is the server equivalent of a party code.
/// </summary>
public static class ServerPairing
{
    private const string Prefix = "JST1.";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private static readonly TimeSpan CodeLifetime = TimeSpan.FromHours(24);

    private sealed record Payload(
        [property: JsonPropertyName("u")] string Url,
        [property: JsonPropertyName("k")] string Key,
        [property: JsonPropertyName("n")] string? Name,
        [property: JsonPropertyName("e")] DateTimeOffset ExpiresAt);

    public static string Create(string url, string key, string? name)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(
            new Payload(url.TrimEnd('/'), key, name, DateTimeOffset.UtcNow.Add(CodeLifetime)),
            JsonOptions);
        return Prefix + Convert.ToBase64String(payload)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    public static (string Url, string Key, string? Name)? TryParse(string? code)
    {
        var trimmed = code?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed)
            || !trimmed.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        try
        {
            var body = trimmed[Prefix.Length..].Replace('-', '+').Replace('_', '/');
            body = body.PadRight(body.Length + ((4 - (body.Length % 4)) % 4), '=');
            var payload = JsonSerializer.Deserialize<Payload>(
                Convert.FromBase64String(body),
                JsonOptions);
            if (payload is null
                || string.IsNullOrWhiteSpace(payload.Key)
                || payload.Key.Length < 16
                || payload.ExpiresAt <= DateTimeOffset.UtcNow
                || !OutboundUrlPolicy.TryParsePeerUrl(payload.Url, out var uri)
                || uri is null)
            {
                return null;
            }

            var name = payload.Name?.Trim();
            return (
                payload.Url.TrimEnd('/'),
                payload.Key.Trim(),
                string.IsNullOrWhiteSpace(name) ? null : name.Length > 100 ? name[..100] : name);
        }
        catch (Exception exception) when (exception is FormatException or JsonException or ArgumentException)
        {
            return null;
        }
    }
}
