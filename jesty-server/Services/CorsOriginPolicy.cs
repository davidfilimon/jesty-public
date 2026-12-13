using System.Net;
using System.Net.Sockets;

namespace Jesty.Music.Api.Services;

/// <summary>
/// CORS origins for a self-hosted server: loopback, the Tauri desktop shell,
/// explicitly configured origins, and web UIs opened from a private network
/// address (phones and tablets on the same Wi-Fi, *.local hostnames).
/// </summary>
public static class CorsOriginPolicy
{
    public static bool IsAllowedOrigin(string origin, IEnumerable<string> allowedOrigins)
    {
        if (allowedOrigins.Contains(origin, StringComparer.OrdinalIgnoreCase))
        {
            return true;
        }

        // Tauri serves the desktop UI from its own scheme on macOS/Linux and from a
        // localhost http origin on Windows.
        if (origin is "tauri://localhost" or "http://tauri.localhost" or "https://tauri.localhost")
        {
            return true;
        }

        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https"))
        {
            return false;
        }

        if (uri.IsLoopback || string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return IsPrivateHost(uri.Host);
    }

    public static bool IsPrivateHost(string host)
    {
        if (host.EndsWith(".local", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!IPAddress.TryParse(host, out var address))
        {
            return false;
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var bytes = address.GetAddressBytes();
            return bytes[0] == 10
                || (bytes[0] == 172 && bytes[1] is >= 16 and <= 31)
                || (bytes[0] == 192 && bytes[1] == 168);
        }

        return address.IsIPv6LinkLocal;
    }
}
