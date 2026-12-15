using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Infrastructure;
using Jesty.Music.Api.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Jesty.Local.Tests;

public sealed class PasswordResetCommandTests
{
    private const string OldPassword = "the-old-long-password";
    private const string NewPassword = "the-new-long-password";

    [Fact]
    public async Task ResetSetsANewPasswordAndSignsOutEverySession()
    {
        await using var database = CreateDatabase();
        var user = SeedUser(database, "admin", "admin@example.com", OldPassword, locked: true);
        var active = SeedToken(database, user, revokedAt: null);
        var alsoActive = SeedToken(database, user, revokedAt: null);
        var oldRevokedAt = DateTimeOffset.UtcNow.AddDays(-1);
        var alreadyRevoked = SeedToken(database, user, revokedAt: oldRevokedAt);
        await database.SaveChangesAsync();

        var result = await PasswordResetCommand.ResetAsync(database, "admin", NewPassword);

        Assert.Equal("admin", result.Username);
        Assert.Null(result.GeneratedPassword);
        var hasher = new PasswordHasher<UserAccount>();
        var stored = await database.Users.AsNoTracking().SingleAsync(item => item.Id == user.Id);
        Assert.NotEqual(
            PasswordVerificationResult.Failed,
            hasher.VerifyHashedPassword(stored, stored.PasswordHash, NewPassword));
        Assert.Equal(
            PasswordVerificationResult.Failed,
            hasher.VerifyHashedPassword(stored, stored.PasswordHash, OldPassword));
        // A forgotten password also comes with a forgotten lockout.
        Assert.Equal(0, stored.FailedLoginCount);
        Assert.Null(stored.LockoutEnd);

        var tokens = await database.RefreshTokens.AsNoTracking().ToListAsync();
        Assert.All(tokens, token => Assert.NotNull(token.RevokedAt));
        Assert.Equal(
            oldRevokedAt,
            tokens.Single(token => token.Id == alreadyRevoked.Id).RevokedAt);
        Assert.NotNull(tokens.Single(token => token.Id == active.Id).RevokedAt);
        Assert.NotNull(tokens.Single(token => token.Id == alsoActive.Id).RevokedAt);
    }

    [Fact]
    public async Task ResetByEmailGeneratesAPasswordThatWorks()
    {
        await using var database = CreateDatabase();
        var user = SeedUser(database, "listener", "listener@example.com", OldPassword);
        await database.SaveChangesAsync();

        var result = await PasswordResetCommand.ResetAsync(database, "Listener@Example.com", null);

        Assert.Equal("listener", result.Username);
        Assert.NotNull(result.GeneratedPassword);
        Assert.True(result.GeneratedPassword!.Length >= 12);
        var hasher = new PasswordHasher<UserAccount>();
        var stored = await database.Users.AsNoTracking().SingleAsync(item => item.Id == user.Id);
        Assert.NotEqual(
            PasswordVerificationResult.Failed,
            hasher.VerifyHashedPassword(stored, stored.PasswordHash, result.GeneratedPassword));
    }

    [Fact]
    public async Task ResetListsAccountsWhenTheNameIsUnknown()
    {
        await using var database = CreateDatabase();
        SeedUser(database, "admin", "admin@example.com", OldPassword);
        SeedUser(database, "listener", "listener@example.com", OldPassword);
        await database.SaveChangesAsync();

        var result = await PasswordResetCommand.ResetAsync(database, "nobody", null);

        Assert.Null(result.Username);
        Assert.Null(result.GeneratedPassword);
        Assert.Equal(new[] { "admin", "listener" }, result.AvailableUsernames);
    }

    [Fact]
    public async Task ResetRejectsAShortPassword()
    {
        await using var database = CreateDatabase();
        SeedUser(database, "admin", "admin@example.com", OldPassword);
        await database.SaveChangesAsync();

        await Assert.ThrowsAsync<ArgumentException>(
            () => PasswordResetCommand.ResetAsync(database, "admin", "short"));
    }

    [Fact]
    public async Task CommandPrintsTheGeneratedPasswordAndParsesTheFlags()
    {
        var options = new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using (var database = new MusicDbContext(options))
        {
            SeedUser(database, "admin", "admin@example.com", OldPassword);
            await database.SaveChangesAsync();
        }

        var output = new StringWriter();
        var exit = await PasswordResetCommand.RunAsync(
            new[] { "--reset-password=admin" },
            options,
            output);

        Assert.Equal(0, exit);
        Assert.Contains("Password updated for 'admin'", output.ToString());
        Assert.Contains("New password: ", output.ToString());
    }

    [Fact]
    public async Task CommandExplainsWhenTheAccountNameIsMissing()
    {
        var options = new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var output = new StringWriter();

        var exit = await PasswordResetCommand.RunAsync(
            new[] { "--reset-password" },
            options,
            output);

        Assert.Equal(2, exit);
        Assert.Contains("Name the account to reset.", output.ToString());
    }

    private static MusicDbContext CreateDatabase() =>
        new(new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    private static UserAccount SeedUser(
        MusicDbContext database,
        string username,
        string email,
        string password,
        bool locked = false)
    {
        var user = new UserAccount
        {
            Id = Guid.NewGuid(),
            Username = username,
            Email = email,
            Role = UserRoles.Admin,
            CreatedAt = DateTimeOffset.UtcNow,
            PasswordHash = new PasswordHasher<UserAccount>().HashPassword(new UserAccount(), password),
            FailedLoginCount = locked ? 5 : 0,
            LockoutEnd = locked ? DateTimeOffset.UtcNow.AddMinutes(5) : null
        };
        database.Users.Add(user);
        return user;
    }

    private static RefreshToken SeedToken(MusicDbContext database, UserAccount user, DateTimeOffset? revokedAt)
    {
        var token = new RefreshToken
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            TokenHash = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
            CreatedAt = DateTimeOffset.UtcNow,
            ExpiresAt = DateTimeOffset.UtcNow.AddDays(90),
            RevokedAt = revokedAt
        };
        database.RefreshTokens.Add(token);
        return token;
    }
}
