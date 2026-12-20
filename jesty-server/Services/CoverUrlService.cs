using System.Net;
using System.Net.Sockets;
using Jesty.Music.Api.Domain;

namespace Jesty.Music.Api.Services;

/// <summary>
/// Picks the image URL to publish to Discord Rich Presence. Discord's media
/// proxy fetches the image from the public internet, so a private server URL
/// cannot be used. Prefer the stored Deezer CDN URL, fall back to a signed
/// public cover route when the server has a public address, and resolve the
/// Deezer URL on demand for local-only setups.
/// </summary>
public sealed class CoverUrlService(
    TunnelService tunnel,
    SetupService setup,
    PlaybackTokenService tokens,
    GenreLookupService genres)
{
    // Discord rejects SET_ACTIVITY with an ERROR when large_image is longer
    // than 256 characters, which would make Rich Presence disappear entirely.
    private const int DiscordAssetUrlMaxLength = 256;

    public async Task<string?> ResolveForDiscordAsync(
        HttpContext context,
        Song song,
        CancellationToken cancellationToken)
    {
        if (IsPublicHttpsUrl(song.CoverSourceUrl))
        {
            return song.CoverSourceUrl;
        }

        if (PublicServerBase(context) is { } baseUrl)
        {
            var ticket = tokens.CreateCoverTicket(song.Id);
            var url = $"{baseUrl}/api/songs/{song.Id:D}/cover-public?token={Uri.EscapeDataString(ticket)}";
            if (url.Length <= DiscordAssetUrlMaxLength)
            {
                return url;
            }
        }

        return await genres.ResolveCoverUrlAsync(song.Id, cancellationToken);
    }

    private string? PublicServerBase(HttpContext context)
    {
        var status = tunnel.GetStatus();
        if (status.State == "running"
            && !string.IsNullOrWhiteSpace(status.PublicHostname)
            && (status.Provider != TunnelProviders.Tailscale
                || setup.Snapshot().TailscaleMode == TailscaleModes.Funnel))
        {
            return NormalizeHttpsHost(status.PublicHostname);
        }

        var host = context.Request.Host.Host;
        if (context.Request.IsHttps && IsPublicHost(host))
        {
            return $"{context.Request.Scheme}://{context.Request.Host.Value}";
        }

        return null;
    }

    private static string? NormalizeHttpsHost(string value)
    {
        var trimmed = value.Trim().TrimEnd('/');
        var candidate = trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? trimmed
            : $"https://{trimmed}";
        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri)
            || uri.Scheme is not "https"
            || string.IsNullOrWhiteSpace(uri.Host)
            || !IsPublicHost(uri.Host))
        {
            return null;
        }

        return uri.GetLeftPart(UriPartial.Authority);
    }

    private static bool IsPublicHttpsUrl(string? value) =>
        !string.IsNullOrWhiteSpace(value)
        && value.Length <= DiscordAssetUrlMaxLength
        && Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && uri.Scheme is "https"
        && IsPublicHost(uri.Host);

    private static bool IsPublicHost(string host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return false;
        }

        var normalized = host.Trim().Trim('[', ']').ToLowerInvariant();
        if (normalized is "localhost" or "127.0.0.1" or "::1")
        {
            return false;
        }

        if (normalized.EndsWith(".local", StringComparison.Ordinal)
            || normalized.EndsWith(".internal", StringComparison.Ordinal)
            || normalized.EndsWith(".lan", StringComparison.Ordinal)
            || normalized.EndsWith(".home.arpa", StringComparison.Ordinal))
        {
            return false;
        }

        if (!IPAddress.TryParse(normalized, out var address))
        {
            // A public DNS name: Cloudflare tunnel, Tailscale funnel or a custom domain.
            return normalized.Contains('.');
        }

        if (IPAddress.IsLoopback(address)
            || address.IsIPv6LinkLocal
            || address.IsIPv6SiteLocal
            || address.IsIPv6UniqueLocal)
        {
            return false;
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var bytes = address.GetAddressBytes();
            return !(bytes[0] == 10
                || bytes[0] == 127
                || (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31)
                || (bytes[0] == 192 && bytes[1] == 168)
                || (bytes[0] == 169 && bytes[1] == 254)
                || (bytes[0] == 100 && bytes[1] >= 64 && bytes[1] <= 127));
        }

        return true;
    }
}
