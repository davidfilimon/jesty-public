using System.Net;
using System.Net.Http;
using System.Net.Sockets;

namespace Jesty.Music.Api.Services;

/// <summary>
/// Guards admin-configured outbound URLs (server peers, album art) from reaching
/// loopback, link-local, private or cloud-metadata addresses. DNS is resolved again
/// inside the socket callback so a hostname that resolves to an internal address
/// cannot bypass the check.
/// </summary>
public static class OutboundUrlPolicy
{
    public static bool TryParsePeerUrl(string? value, out Uri? uri)
    {
        uri = null;
        if (!Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var parsed)
            || parsed.Scheme is not ("http" or "https")
            || string.IsNullOrWhiteSpace(parsed.Host)
            || !string.IsNullOrEmpty(parsed.UserInfo)
            || IsBlockedHostName(parsed.Host)
            || (IPAddress.TryParse(parsed.Host, out var literal) && IsBlockedAddress(literal)))
        {
            return false;
        }

        uri = parsed;
        return true;
    }

    public static bool IsBlockedHostName(string host)
    {
        var normalized = host.Trim().Trim('[', ']').TrimEnd('.');
        return normalized.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || normalized.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsBlockedAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address)
            || address.Equals(IPAddress.Any)
            || address.Equals(IPAddress.IPv6Any)
            || address.Equals(IPAddress.None)
            || address.IsIPv6LinkLocal
            || address.IsIPv6SiteLocal
            || address.IsIPv6Multicast)
        {
            return true;
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var bytes = address.GetAddressBytes();
            return bytes[0] == 0
                || bytes[0] == 10
                || bytes[0] == 127
                || (bytes[0] == 100 && bytes[1] is >= 64 and <= 127)
                || (bytes[0] == 169 && bytes[1] == 254)
                || (bytes[0] == 172 && bytes[1] is >= 16 and <= 31)
                || (bytes[0] == 192 && bytes[1] == 168)
                || bytes[0] is >= 224;
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var bytes = address.GetAddressBytes();
            return (bytes[0] & 0xFE) == 0xFC
                || bytes[0] == 0xFF;
        }

        return true;
    }

    public static async ValueTask<Stream> ConnectPublicAsync(
        SocketsHttpConnectionContext context,
        CancellationToken cancellationToken)
    {
        var host = context.DnsEndPoint.Host;
        IPAddress[] addresses;
        if (IPAddress.TryParse(host.Trim('[', ']'), out var literal))
        {
            addresses = [literal];
        }
        else
        {
            addresses = await Dns.GetHostAddressesAsync(host, cancellationToken);
        }

        if (addresses.Length == 0)
        {
            throw new HttpRequestException("The host has no network address.");
        }

        // A hostname resolving to a mix of public and private addresses is a DNS
        // rebinding attempt; refuse the whole host instead of picking one.
        if (addresses.Any(IsBlockedAddress))
        {
            throw new HttpRequestException("The host resolves to a private or loopback address.");
        }

        Exception? lastError = null;
        foreach (var address in addresses)
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp)
            {
                NoDelay = true
            };
            try
            {
                await socket.ConnectAsync(
                    new IPEndPoint(address, context.DnsEndPoint.Port),
                    cancellationToken);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (Exception exception) when (exception is SocketException or IOException)
            {
                lastError = exception;
                socket.Dispose();
            }
        }

        throw new HttpRequestException("Could not connect to the host.", lastError);
    }
}
