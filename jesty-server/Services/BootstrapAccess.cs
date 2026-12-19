using System.Net;
using System.Net.Sockets;

namespace Jesty.Music.Api.Services;

/// <summary>
/// Guards the first-run window. Until the first account exists, creating that
/// account or changing the network setup must not be possible from another
/// machine: whoever reaches a freshly installed server first would otherwise
/// become the administrator.
/// </summary>
public static class BootstrapAccess
{
    public const string AllowRemoteKey = "Setup:AllowRemoteFirstAdmin";

    public static bool IsLoopback(IPAddress? address)
    {
        if (address is null)
        {
            return false;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        return IPAddress.IsLoopback(address);
    }

    /// <summary>
    /// The requests that can claim the server or change how it is exposed.
    /// Reading the setup state is allowed, so a browser can explain what to do.
    /// </summary>
    public static bool IsBootstrapPath(string path, string method)
    {
        // Minimal API routes also accept a trailing slash, so /api/auth/register/
        // must be guarded exactly like /api/auth/register.
        var normalized = path.Length > 1 ? path.TrimEnd('/') : path;
        if (normalized.Equals("/api/auth/register", StringComparison.OrdinalIgnoreCase))
        {
            return method.Equals("POST", StringComparison.OrdinalIgnoreCase);
        }

        return (normalized.Equals("/api/setup", StringComparison.OrdinalIgnoreCase)
                || normalized.StartsWith("/api/setup/", StringComparison.OrdinalIgnoreCase))
            && !method.Equals("GET", StringComparison.OrdinalIgnoreCase)
            && !method.Equals("HEAD", StringComparison.OrdinalIgnoreCase);
    }

    public static bool Allows(bool hasUsers, bool allowRemote, IPAddress? remoteAddress) =>
        hasUsers || allowRemote || IsLoopback(remoteAddress);
}
