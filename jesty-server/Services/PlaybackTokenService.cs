using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;
using Jesty.Music.Api.Contracts;

namespace Jesty.Music.Api.Services;

public sealed class PlaybackTokenService(IConfiguration configuration)
{
    public const string StreamScope = "audio:stream";
    public const string CoverScope = "cover:read";
    private static readonly TimeSpan TicketLifetime = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan CoverLifetime = TimeSpan.FromDays(7);

    public static string CookieName(Guid songId) => $"jesty_playback_{songId:N}";

    public (string Token, PlaybackResponse Response) CreateTicket(Guid userId, Guid songId)
    {
        var expiresAt = DateTimeOffset.UtcNow.Add(TicketLifetime);
        var token = CreateToken(userId, songId, StreamScope, expiresAt);
        return (
            token,
            new PlaybackResponse($"/api/songs/{songId:D}/stream", expiresAt, token));
    }

    /// <summary>
    /// A long-lived token that grants only read access to one song's cover art.
    /// Discord's media proxy fetches the image from outside the local network,
    /// so the URL cannot carry the normal session credentials.
    /// </summary>
    public string CreateCoverTicket(Guid userId, Guid songId)
    {
        var expiresAt = DateTimeOffset.UtcNow.Add(CoverLifetime);
        return CreateToken(userId, songId, CoverScope, expiresAt);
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
