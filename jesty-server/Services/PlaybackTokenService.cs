using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;
using Jesty.Music.Api.Contracts;

namespace Jesty.Music.Api.Services;

public sealed class PlaybackTokenService(IConfiguration configuration)
{
    public const string StreamScope = "audio:stream";
    private static readonly TimeSpan TicketLifetime = TimeSpan.FromMinutes(30);

    public static string CookieName(Guid songId) => $"jesty_playback_{songId:N}";

    public (string Token, PlaybackResponse Response) CreateTicket(Guid userId, Guid songId)
    {
        var expiresAt = DateTimeOffset.UtcNow.Add(TicketLifetime);
        var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(
            configuration["Jwt:SigningKey"]
                ?? throw new InvalidOperationException("JWT signing key is not configured.")));
        var token = new JwtSecurityToken(
            issuer: configuration["Jwt:Issuer"] ?? "jesty-server",
            audience: configuration["Jwt:Audience"] ?? "jesty-local-clients",
            claims:
            [
                new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()),
                new Claim("scope", StreamScope),
                new Claim("song_id", songId.ToString()),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
            ],
            expires: expiresAt.UtcDateTime,
            signingCredentials: new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256));

        var serialized = new JwtSecurityTokenHandler().WriteToken(token);
        return (
            serialized,
            new PlaybackResponse($"/api/songs/{songId:D}/stream", expiresAt, serialized));
    }
}
