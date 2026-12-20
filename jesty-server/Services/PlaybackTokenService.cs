using System.Buffers.Binary;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.Tokens;
using Jesty.Music.Api.Contracts;

namespace Jesty.Music.Api.Services;

public sealed class PlaybackTokenService(IConfiguration configuration, TimeProvider? clock = null)
{
    public const string StreamScope = "audio:stream";
    /// <summary>Legacy scope of song-scoped cover JWTs; kept out of user sessions.</summary>
    public const string CoverScope = "cover:read";
    private static readonly TimeSpan TicketLifetime = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan CoverLifetime = TimeSpan.FromDays(7);
    private const byte CoverTokenVersion = 1;
    private const int CoverPayloadLength = 21;
    private const int CoverSignatureLength = 16;
    private readonly TimeProvider time = clock ?? TimeProvider.System;

    public static string CookieName(Guid songId) => $"jesty_playback_{songId:N}";

    public (string Token, PlaybackResponse Response) CreateTicket(Guid userId, Guid songId)
    {
        var expiresAt = time.GetUtcNow().Add(TicketLifetime);
        var token = CreateToken(userId, songId, StreamScope, expiresAt);
        return (
            token,
            new PlaybackResponse($"/api/songs/{songId:D}/stream", expiresAt, token));
    }

    /// <summary>
    /// A compact, long-lived token that grants read access to one song's cover art.
    /// Discord's media proxy fetches the image from outside the local network and
    /// rejects activities whose asset URL is longer than 256 characters, so this
    /// cannot be a full JWT.
    /// </summary>
    public string CreateCoverTicket(Guid songId)
    {
        var expires = checked((uint)time.GetUtcNow().Add(CoverLifetime).ToUnixTimeSeconds());
        Span<byte> payload = stackalloc byte[CoverPayloadLength];
        payload[0] = CoverTokenVersion;
        songId.TryWriteBytes(payload[1..17]);
        BinaryPrimitives.WriteUInt32BigEndian(payload[17..], expires);
        var signature = ComputeCoverMac(payload)[..CoverSignatureLength];
        return $"{Base64Url(payload)}.{Base64Url(signature)}";
    }

    public bool ValidateCoverTicket(string? token, Guid expectedSongId)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        var parts = token.Split('.');
        if (parts.Length != 2)
        {
            return false;
        }

        var payload = FromBase64Url(parts[0]);
        var signature = FromBase64Url(parts[1]);
        if (payload is not { Length: CoverPayloadLength }
            || signature is not { Length: CoverSignatureLength })
        {
            return false;
        }

        var expected = ComputeCoverMac(payload);
        if (!CryptographicOperations.FixedTimeEquals(
                signature,
                expected.AsSpan(0, CoverSignatureLength)))
        {
            return false;
        }

        if (payload[0] != CoverTokenVersion
            || new Guid(payload.AsSpan(1, 16)) != expectedSongId)
        {
            return false;
        }

        var expires = BinaryPrimitives.ReadUInt32BigEndian(payload.AsSpan(17, 4));
        return (uint)time.GetUtcNow().ToUnixTimeSeconds() < expires;
    }

    private byte[] ComputeCoverMac(ReadOnlySpan<byte> payload)
    {
        var key = Encoding.UTF8.GetBytes(
            configuration["Jwt:SigningKey"]
                ?? throw new InvalidOperationException("JWT signing key is not configured."));
        using var hmac = new HMACSHA256(key);
        var input = new byte[6 + payload.Length];
        "cover\0"u8.CopyTo(input);
        payload.CopyTo(input.AsSpan(6));
        return hmac.ComputeHash(input);
    }

    private static string Base64Url(ReadOnlySpan<byte> data) =>
        Convert.ToBase64String(data.ToArray())
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

    private static byte[]? FromBase64Url(string value)
    {
        if (value.Length == 0 || value.Length % 4 == 1)
        {
            return null;
        }

        var base64 = value.Replace('-', '+').Replace('_', '/');
        var padding = base64.Length % 4;
        if (padding > 0)
        {
            base64 = base64.PadRight(base64.Length + 4 - padding, '=');
        }

        try
        {
            return Convert.FromBase64String(base64);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private string CreateToken(Guid userId, Guid songId, string scope, DateTimeOffset expiresAt)
    {
        var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(
            configuration["Jwt:SigningKey"]
                ?? throw new InvalidOperationException("JWT signing key is not configured.")));
        var token = new JwtSecurityToken(
            issuer: configuration["Jwt:Issuer"] ?? "jesty-server",
            audience: configuration["Jwt:Audience"] ?? "jesty-local-clients",
            claims:
            [
                new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()),
                new Claim("scope", scope),
                new Claim("song_id", songId.ToString()),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
            ],
            expires: expiresAt.UtcDateTime,
            signingCredentials: new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256));

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
