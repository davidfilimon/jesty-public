using System.Net;

namespace Jesty.Music.Api.Services;

/// <summary>
/// Chooses which proxies the API trusts for <c>X-Forwarded-For</c> and
/// <c>X-Forwarded-Proto</c>. In tunnel mode the reverse proxy (Cloudflare Tunnel
/// or Tailscale serve) runs on the same host and reaches the API from loopback,
/// so trusting 127.0.0.1 and ::1 lets clients report their real IP and HTTPS
/// scheme. An explicit <c>ForwardedHeaders:KnownProxies</c> list always wins.
/// </summary>
public static class ForwardedHeaderPolicy
{
    private static readonly string[] LoopbackProxies = ["127.0.0.1", "::1"];

    public static IReadOnlyList<IPAddress> ResolveKnownProxies(
        string[]? configured,
        string? networkMode)
    {
        var explicitValues = configured?
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value.Trim())
            .ToArray();

        var values = explicitValues is { Length: > 0 }
            ? explicitValues
            : networkMode == NetworkModes.Tunnel
                ? LoopbackProxies
                : [];

        var addresses = new List<IPAddress>(values.Length);
        foreach (var value in values)
        {
            if (IPAddress.TryParse(value, out var address))
            {
                addresses.Add(address);
            }
        }

        return addresses;
    }
}
