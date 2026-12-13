using System.Security.Cryptography;
using System.Text;

namespace Jesty.Music.Api.Services;

/// <summary>
/// The key a peer server must present to read this library. Keys are random and
/// compared through a hash in constant time, so a wrong key leaks nothing about
/// the right one.
/// </summary>
public static class ServerSyncKeys
{
    public static string Create() =>
        Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();

    public static bool Matches(string? expected, string? provided)
    {
        if (string.IsNullOrWhiteSpace(expected) || string.IsNullOrWhiteSpace(provided))
        {
            return false;
        }

        var expectedHash = SHA256.HashData(Encoding.UTF8.GetBytes(expected));
        var providedHash = SHA256.HashData(Encoding.UTF8.GetBytes(provided));
        return CryptographicOperations.FixedTimeEquals(expectedHash, providedHash);
    }
}
