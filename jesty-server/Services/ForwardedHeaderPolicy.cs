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

    public static bool IsTrustedProxy(IPAddress? remote, IReadOnlyList<IPAddress> knownProxies) =>
        remote is not null
        && knownProxies.Any(proxy => SameAddress(proxy, remote));

    /// <summary>
    /// The client address from an <c>X-Forwarded-For</c> header. Walks from the
    /// right, skipping hops that are themselves trusted proxies, so both a single
    /// reverse proxy and an explicit multi-hop chain resolve to the real client.
    /// Entries before the last trusted hop are client-supplied and never trusted.
    /// </summary>
    public static IPAddress? ResolveClientAddress(
        string? forwardedFor,
        IReadOnlyList<IPAddress>? knownProxies = null)
    {
        if (string.IsNullOrWhiteSpace(forwardedFor))
        {
            return null;
        }

        var values = forwardedFor.Split(
            ',',
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (values.Length == 0)
        {
            return null;
        }

        for (var index = values.Length - 1; index >= 0; index--)
        {
            if (!IPAddress.TryParse(values[index], out var candidate))
            {
                return null;
            }

            var normalized = Normalize(candidate);
            if (index > 0
                && knownProxies is { Count: > 0 }
                && knownProxies.Any(proxy => SameAddress(proxy, normalized)))
            {
                continue;
            }

            return normalized;
        }

        return null;
    }

    /// <summary>The scheme from an <c>X-Forwarded-Proto</c> header, or null when unknown.</summary>
    public static string? ResolveScheme(string? forwardedProto)
    {
        if (string.IsNullOrWhiteSpace(forwardedProto))
        {
            return null;
        }

        var values = forwardedProto.Split(
            ',',
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var value = values.Length > 0 ? values[^1] : null;
        if (string.Equals(value, "https", StringComparison.OrdinalIgnoreCase))
        {
            return "https";
        }

        return string.Equals(value, "http", StringComparison.OrdinalIgnoreCase) ? "http" : null;
    }

    private static bool SameAddress(IPAddress left, IPAddress right) =>
        Normalize(left).Equals(Normalize(right));

    private static IPAddress Normalize(IPAddress address) =>
        address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
}
