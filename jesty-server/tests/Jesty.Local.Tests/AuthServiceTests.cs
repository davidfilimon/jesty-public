using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Jesty.Music.Api.Contracts;
using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Infrastructure;
using Jesty.Music.Api.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Jesty.Local.Tests;

public sealed class AuthServiceTests
{
    private const string SigningKey = "test-signing-key-with-at-least-32-bytes-long";

    [Fact]
    public async Task RegisterAndLogin_HashPasswordAndIssueJwt()
    {
        await using var database = CreateDatabase();
        var service = CreateService(database);

        var registered = await service.RegisterAsync(
            new RegisterRequest("Listener.One", "listener@example.com", "correct-horse-battery"));
        var user = await database.Users.SingleAsync();
        var invalidLogin = await service.LoginAsync(
            new LoginRequest("listener.one", "incorrect-password"));
        var login = await service.LoginAsync(
            new LoginRequest("LISTENER.ONE", "correct-horse-battery"));
        var principal = ValidateAccessToken(registered!.AccessToken);

        Assert.NotEqual("correct-horse-battery", user.PasswordHash);
        Assert.Null(invalidLogin);
        Assert.NotNull(login);
        Assert.Equal("listener.one", login.Username);
        Assert.Equal(user.Id.ToString(), principal.FindFirstValue(ClaimTypes.NameIdentifier));
    }

    [Fact]
    public async Task Register_DuplicateUsernameIsRejected()
    {
        await using var database = CreateDatabase();
        var service = CreateService(database);
        await service.RegisterAsync(
            new RegisterRequest("listener", "listener@example.com", "correct-horse-battery"));

        var duplicate = await service.RegisterAsync(
            new RegisterRequest("LISTENER", "another@example.com", "another-correct-password"));

        Assert.Null(duplicate);
        Assert.Single(await database.Users.ToArrayAsync());
    }

    [Fact]
    public async Task Register_DuplicateEmailIsRejectedCaseInsensitively()
    {
        await using var database = CreateDatabase();
        var service = CreateService(database);
        await service.RegisterAsync(
            new RegisterRequest("listener", "listener@example.com", "correct-horse-battery"));

        var duplicate = await service.RegisterAsync(
            new RegisterRequest("another-user", " LISTENER@EXAMPLE.COM ", "another-correct-password"));

        Assert.Null(duplicate);
        Assert.Single(await database.Users.ToArrayAsync());
    }

    [Fact]
    public async Task ProfileEmailCanBeUpdatedAndPasswordChangeRotatesRefreshTokens()
    {
        await using var database = CreateDatabase();
        var service = CreateService(database);
        var session = await service.RegisterAsync(
            new RegisterRequest("listener", "listener@example.com", "correct-horse-battery"));
        var profile = await service.GetAccountProfileAsync(session!.UserId);

        var emailUpdate = await service.UpdateEmailAsync(session.UserId, " NEW@EXAMPLE.COM ");
        var changedProfile = await service.GetAccountProfileAsync(session.UserId);
        var wrongPassword = await service.ChangePasswordAsync(
            session.UserId,
            new ChangePasswordRequest("incorrect-password", "another-secure-password"));
        var changedSession = await service.ChangePasswordAsync(
            session.UserId,
            new ChangePasswordRequest("correct-horse-battery", "another-secure-password"));
        var oldPasswordLogin = await service.LoginAsync(
            new LoginRequest("listener", "correct-horse-battery"));
        var newPasswordLogin = await service.LoginAsync(
            new LoginRequest("listener", "another-secure-password"));
        var oldRefresh = await service.RefreshAsync(new RefreshRequest(session.RefreshToken));
        var newRefresh = await service.RefreshAsync(new RefreshRequest(changedSession!.RefreshToken));

        Assert.Equal("listener@example.com", profile!.Email);
        Assert.Equal(EmailUpdateResult.Updated, emailUpdate);
        Assert.Equal("new@example.com", changedProfile!.Email);
        Assert.Null(wrongPassword);
        Assert.Null(oldPasswordLogin);
        Assert.NotNull(newPasswordLogin);
        Assert.Null(oldRefresh);
        Assert.NotNull(newRefresh);
    }

    [Fact]
    public async Task UpdateEmail_RejectsAnEmailOwnedByAnotherAccount()
    {
        await using var database = CreateDatabase();
        var service = CreateService(database);
        var first = await service.RegisterAsync(
            new RegisterRequest("first-user", "first@example.com", "correct-horse-battery"));
        await service.RegisterAsync(
            new RegisterRequest("second-user", "second@example.com", "another-correct-password"));

        var result = await service.UpdateEmailAsync(first!.UserId, "second@example.com");

        Assert.Equal(EmailUpdateResult.EmailInUse, result);
    }

    [Fact]
    public async Task Refresh_RotatesTokenAndParallelReplayKeepsSessions()
    {
        await using var database = CreateDatabase();
        var service = CreateService(database);
        var firstSession = await service.RegisterAsync(
            new RegisterRequest("listener", "listener@example.com", "correct-horse-battery"));
        var otherSession = await service.LoginAsync(
            new LoginRequest("listener", "correct-horse-battery"));

        var rotated = await service.RefreshAsync(new RefreshRequest(firstSession!.RefreshToken));
        var replay = await service.RefreshAsync(new RefreshRequest(firstSession.RefreshToken));
        var otherSessionRefresh = await service.RefreshAsync(
            new RefreshRequest(otherSession!.RefreshToken));

        Assert.NotNull(rotated);
        Assert.NotEqual(firstSession.RefreshToken, rotated.RefreshToken);
        // A second tab replaying the same token right after rotation is a race, not abuse.
        Assert.NotNull(replay);
        Assert.NotEqual(rotated.RefreshToken, replay.RefreshToken);
        Assert.NotNull(otherSessionRefresh);
    }

    [Fact]
    public async Task Refresh_ReplayOutsideGraceDoesNotRevokeActiveSessions()
    {
        await using var database = CreateDatabase();
        var service = CreateService(database);
        var firstSession = await service.RegisterAsync(
            new RegisterRequest("listener", "listener@example.com", "correct-horse-battery"));
        var otherSession = await service.LoginAsync(
            new LoginRequest("listener", "correct-horse-battery"));

        var rotated = await service.RefreshAsync(new RefreshRequest(firstSession!.RefreshToken));

        // Pretend the rotation happened long ago so the grace window no longer applies.
        var rotatedToken = await database.RefreshTokens.SingleAsync(token => token.RevokedAt != null);
        rotatedToken.RevokedAt = DateTimeOffset.UtcNow.AddMinutes(-5);
        await database.SaveChangesAsync();

        var replay = await service.RefreshAsync(new RefreshRequest(firstSession.RefreshToken));
        var otherSessionRefresh = await service.RefreshAsync(
            new RefreshRequest(otherSession!.RefreshToken));
        var rotatedRefresh = await service.RefreshAsync(new RefreshRequest(rotated!.RefreshToken));

        Assert.Null(replay);
        // A stale client must not sign the account out everywhere.
        Assert.NotNull(otherSessionRefresh);
        Assert.NotNull(rotatedRefresh);
    }

    [Fact]
    public async Task Refresh_SecondGraceReplayIsRejectedButKeepsSessions()
    {
        await using var database = CreateDatabase();
        var service = CreateService(database);
        var firstSession = await service.RegisterAsync(
            new RegisterRequest("listener", "listener@example.com", "correct-horse-battery"));
        var otherSession = await service.LoginAsync(
            new LoginRequest("listener", "correct-horse-battery"));

        var rotated = await service.RefreshAsync(new RefreshRequest(firstSession!.RefreshToken));
        // The first replay of a just-rotated token is the race between two tabs.
        var grace = await service.RefreshAsync(new RefreshRequest(firstSession.RefreshToken));
        // A third use of the same token is no longer a race.
        var secondReplay = await service.RefreshAsync(new RefreshRequest(firstSession.RefreshToken));

        Assert.NotNull(rotated);
        Assert.NotNull(grace);
        Assert.Null(secondReplay);
        // Only the stale request is rejected; the grace pair and other sessions stay valid.
        Assert.NotNull(await service.RefreshAsync(new RefreshRequest(grace!.RefreshToken)));
        Assert.NotNull(await service.RefreshAsync(new RefreshRequest(otherSession!.RefreshToken)));
    }

    [Fact]
    public async Task SessionsAreListedPerDeviceAndRotationKeepsTheSameSession()
    {
        await using var database = CreateDatabase();
        var service = CreateService(database);
        var first = await service.RegisterAsync(
            new RegisterRequest(
                "listener",
                "listener@example.com",
                "correct-horse-battery",
                ClientId: "phone-1",
                DeviceName: "iPhone"));
        var second = await service.LoginAsync(
            new LoginRequest(
                "listener",
                "correct-horse-battery",
                ClientId: "laptop",
                DeviceName: "Work laptop"));
        Assert.NotNull(first);
        Assert.NotNull(second);

        // Rotating a token keeps the same session id and device label.
        var before = await database.RefreshTokens
            .AsNoTracking()
            .SingleAsync(token => token.RevokedAt == null && token.ClientId == "phone-1");
        var rotated = await service.RefreshAsync(new RefreshRequest(first!.RefreshToken));
        Assert.NotNull(rotated);
        var after = await database.RefreshTokens
            .AsNoTracking()
            .SingleAsync(token => token.RevokedAt == null && token.ClientId == "phone-1");
        Assert.Equal(before.SessionId, after.SessionId);
        Assert.Equal("iPhone", after.DeviceName);

        var sessions = await service.ListSessionsAsync(first.UserId, after.SessionId);
        Assert.Equal(2, sessions.Count);
        var phone = sessions.Single(session => session.Id == after.SessionId);
        Assert.True(phone.Current);
        Assert.Equal("iPhone", phone.DeviceName);
        var laptop = sessions.Single(session => session.Id != after.SessionId);
        Assert.False(laptop.Current);
        Assert.Equal("Work laptop", laptop.DeviceName);

        Assert.True(await service.RevokeSessionAsync(first.UserId, laptop.Id));
        Assert.Null(await service.RefreshAsync(new RefreshRequest(second!.RefreshToken)));
        Assert.NotNull(await service.RefreshAsync(new RefreshRequest(rotated!.RefreshToken)));
    }

    [Fact]
    public async Task RevokeSession_DoesNotTouchAnotherUsersSession()
    {
        await using var database = CreateDatabase();
        var service = CreateService(database);
        var owner = await service.RegisterAsync(
            new RegisterRequest(
                "owner",
                "owner@example.com",
                "correct-horse-battery",
                ClientId: "a",
                DeviceName: "A"));
        var other = await service.RegisterAsync(
            new RegisterRequest(
                "other",
                "other@example.com",
                "another-correct-password",
                ClientId: "b",
                DeviceName: "B"));
        var otherToken = await database.RefreshTokens
            .AsNoTracking()
            .SingleAsync(token => token.ClientId == "b");

        Assert.False(await service.RevokeSessionAsync(owner!.UserId, otherToken.SessionId));

        var sessions = await service.ListSessionsAsync(other!.UserId, otherToken.SessionId);
        Assert.Single(sessions);
    }

    [Fact]
    public async Task Logout_RevokesRefreshToken()
    {
        await using var database = CreateDatabase();
        var service = CreateService(database);
        var session = await service.RegisterAsync(
            new RegisterRequest("listener", "listener@example.com", "correct-horse-battery"));

        await service.RevokeRefreshTokenAsync(new LogoutRequest(session!.RefreshToken));

        Assert.Null(await service.RefreshAsync(new RefreshRequest(session.RefreshToken)));
    }

    [Fact]
    public async Task PasswordChangeBlocksGraceReplayOfARecentlyRotatedToken()
    {
        await using var database = CreateDatabase();
        var service = CreateService(database);
        var session = await service.RegisterAsync(
            new RegisterRequest("listener", "listener@example.com", "correct-horse-battery"));
        var rotated = await service.RefreshAsync(new RefreshRequest(session!.RefreshToken));
        Assert.NotNull(rotated);

        var changed = await service.ChangePasswordAsync(
            session.UserId,
            new ChangePasswordRequest("correct-horse-battery", "another-secure-password"));
        var replay = await service.RefreshAsync(new RefreshRequest(session.RefreshToken));

        Assert.NotNull(changed);
        Assert.Null(replay);
    }

    [Fact]
    public async Task LogoutBlocksGraceReplayOfARecentlyRotatedToken()
    {
        await using var database = CreateDatabase();
        var service = CreateService(database);
        var session = await service.RegisterAsync(
            new RegisterRequest("listener", "listener@example.com", "correct-horse-battery"));
        var rotated = await service.RefreshAsync(new RefreshRequest(session!.RefreshToken));
        Assert.NotNull(rotated);

        await service.RevokeRefreshTokenAsync(new LogoutRequest(rotated.RefreshToken));
        var replay = await service.RefreshAsync(new RefreshRequest(session.RefreshToken));

        Assert.Null(replay);
    }

    [Fact]
    public async Task LogoutWithTheJustRotatedTokenAlsoRevokesTheActiveReplacement()
    {
        await using var database = CreateDatabase();
        var service = CreateService(database);
        var session = await service.RegisterAsync(
            new RegisterRequest("listener", "listener@example.com", "correct-horse-battery"));
        var rotated = await service.RefreshAsync(new RefreshRequest(session!.RefreshToken));
        Assert.NotNull(rotated);

        // The client logged out with the old token that was just rotated while the
        // replacement in the same session was still active.
        await service.RevokeRefreshTokenAsync(new LogoutRequest(session.RefreshToken));
        var replay = await service.RefreshAsync(new RefreshRequest(rotated.RefreshToken));

        Assert.Null(replay);
    }

    [Theory]
    [InlineData("ab", "password-is-long-enough")]
    [InlineData("valid-user", "short")]
    public async Task Register_InvalidCredentialsAreRejected(string username, string password)
    {
        await using var database = CreateDatabase();
        var service = CreateService(database);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.RegisterAsync(new RegisterRequest(username, "valid@example.com", password)));
    }

    [Fact]
    public async Task Register_RejectsInvalidEmail()
    {
        await using var database = CreateDatabase();
        var service = CreateService(database);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.RegisterAsync(
                new RegisterRequest("listener", "not-an-email", "correct-horse-battery")));
    }

    [Fact]
    public async Task Register_RequiresInviteCodeAfterFirstAccount()
    {
        await using var database = CreateDatabase();
        var service = CreateService(database, RequireInvite());
        var owner = await service.RegisterAsync(
            new RegisterRequest("owner", "owner@example.com", "correct-horse-battery"));

        var withoutCode = await Assert.ThrowsAsync<ArgumentException>(() =>
            service.RegisterAsync(
                new RegisterRequest("friend", "friend@example.com", "another-correct-password")));

        var invite = await service.CreateInviteAsync(
            owner!.UserId,
            new CreateInviteRequest("for a friend", null));
        var registered = await service.RegisterAsync(
            new RegisterRequest(
                "friend",
                "friend@example.com",
                "another-correct-password",
                invite.Code));

        Assert.Contains("invite", withoutCode.Message, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(registered);
        Assert.Equal(2, await database.Users.CountAsync());
        var stored = await database.InviteCodes.SingleAsync();
        Assert.Equal(1, stored.UseCount);
        Assert.NotNull(stored.LastUsedAt);
        Assert.Equal(registered!.UserId, stored.LastUsedByUserId);
    }

    [Fact]
    public async Task Register_AllowsTheSameCodeForMultiplePeopleUpToMaxUses()
    {
        await using var database = CreateDatabase();
        var service = CreateService(database, RequireInvite());
        var owner = await service.RegisterAsync(
            new RegisterRequest("owner", "owner@example.com", "correct-horse-battery"));
        var invite = await service.CreateInviteAsync(
            owner!.UserId,
            new CreateInviteRequest(null, null, 3));

        var first = await service.RegisterAsync(
            new RegisterRequest("friend-one", "one@example.com", "another-correct-password", invite.Code));
        var second = await service.RegisterAsync(
            new RegisterRequest("friend-two", "two@example.com", "another-correct-password", invite.Code));
        var third = await service.RegisterAsync(
            new RegisterRequest("friend-three", "three@example.com", "another-correct-password", invite.Code));
        var fourth = await Assert.ThrowsAsync<ArgumentException>(() =>
            service.RegisterAsync(
                new RegisterRequest("friend-four", "four@example.com", "another-correct-password", invite.Code)));

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.NotNull(third);
        Assert.Contains("maximum", fourth.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(3, (await database.InviteCodes.SingleAsync()).UseCount);
    }

    [Fact]
    public async Task Register_UnlimitedCodeWorksForManyAccounts()
    {
        await using var database = CreateDatabase();
        var service = CreateService(database, RequireInvite());
        var owner = await service.RegisterAsync(
            new RegisterRequest("owner", "owner@example.com", "correct-horse-battery"));
        var invite = await service.CreateInviteAsync(
            owner!.UserId,
            new CreateInviteRequest(null, null));

        for (var index = 0; index < 5; index++)
        {
            var registered = await service.RegisterAsync(
                new RegisterRequest(
                    $"friend-{index}",
                    $"friend{index}@example.com",
                    "another-correct-password",
                    invite.Code));
            Assert.NotNull(registered);
        }

        Assert.Equal(5, (await database.InviteCodes.SingleAsync()).UseCount);
    }

    [Fact]
    public async Task Register_AcceptsInviteCodeWithDashesAndLowercase()
    {
        await using var database = CreateDatabase();
        var service = CreateService(database, RequireInvite());
        var owner = await service.RegisterAsync(
            new RegisterRequest("owner", "owner@example.com", "correct-horse-battery"));
        var invite = await service.CreateInviteAsync(
            owner!.UserId,
            new CreateInviteRequest(null, null));
        var typed = invite.Code.ToLowerInvariant().Insert(4, "-");

        var registered = await service.RegisterAsync(
            new RegisterRequest("friend", "friend@example.com", "another-correct-password", typed));

        Assert.NotNull(registered);
    }

    [Fact]
    public async Task Register_RejectsAnInviteCodeThatReachedItsMaxUses()
    {
        await using var database = CreateDatabase();
        var service = CreateService(database, RequireInvite());
        var owner = await service.RegisterAsync(
            new RegisterRequest("owner", "owner@example.com", "correct-horse-battery"));
        var invite = await service.CreateInviteAsync(
            owner!.UserId,
            new CreateInviteRequest(null, null, 1));
        await service.RegisterAsync(
            new RegisterRequest(
                "friend",
                "friend@example.com",
                "another-correct-password",
                invite.Code));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.RegisterAsync(
                new RegisterRequest(
                    "other",
                    "other@example.com",
                    "yet-another-password",
                    invite.Code)));
    }

    [Fact]
    public async Task Login_AcceptsEmailAsWellAsUsername()
    {
        await using var database = CreateDatabase();
        var service = CreateService(database);
        await service.RegisterAsync(
            new RegisterRequest("listener", "listener@example.com", "correct-horse-battery"));

        var byEmail = await service.LoginAsync(
            new LoginRequest(" LISTENER@EXAMPLE.COM ", "correct-horse-battery"));
        var byUsername = await service.LoginAsync(
            new LoginRequest("listener", "correct-horse-battery"));

        Assert.NotNull(byEmail);
        Assert.NotNull(byUsername);
    }

    [Fact]
    public async Task ServerSettings_ToggleRequireInvite()
    {
        await using var database = CreateDatabase();
        var service = CreateService(database);

        var initial = await service.GetServerSettingsAsync();
        var updated = await service.UpdateServerSettingsAsync(true);
        var reloaded = await service.GetServerSettingsAsync();

        Assert.False(initial.RequireInvite);
        Assert.True(updated.RequireInvite);
        Assert.True(reloaded.RequireInvite);
    }

    [Fact]
    public async Task Avatar_CanBeSetAndCleared()
    {
        await using var database = CreateDatabase();
        var service = CreateService(database);
        var session = await service.RegisterAsync(
            new RegisterRequest("listener", "listener@example.com", "correct-horse-battery"));

        var before = await service.GetAccountProfileAsync(session!.UserId);
        var set = await service.SetAvatarAsync(session.UserId, "image/png", new byte[] { 1, 2, 3 });
        var withAvatar = await service.GetAccountProfileAsync(session.UserId);
        var avatar = await service.GetAvatarAsync(session.UserId);
        var cleared = await service.ClearAvatarAsync(session.UserId);
        var afterClear = await service.GetAvatarAsync(session.UserId);

        Assert.False(before!.HasAvatar);
        Assert.True(set);
        Assert.True(withAvatar!.HasAvatar);
        Assert.NotNull(avatar);
        Assert.Equal("image/png", avatar!.Value.ContentType);
        Assert.Equal(new byte[] { 1, 2, 3 }, avatar.Value.Data);
        Assert.True(cleared);
        Assert.Null(afterClear);
    }

    [Fact]
    public async Task Activity_ReportsRecentlySeenUsersAndTheirSong()
    {
        await using var database = CreateDatabase();
        var service = CreateService(database);
        var session = await service.RegisterAsync(
            new RegisterRequest("listener", "listener@example.com", "correct-horse-battery"));
        var song = new Song
        {
            Id = Guid.NewGuid(),
            Title = "First Train",
            Artist = "Someone",
            FilePath = "/music/first-train.mp3",
            Format = "mp3",
            SizeBytes = 1024,
            ModifiedAt = DateTimeOffset.UtcNow,
            IndexedAt = DateTimeOffset.UtcNow
        };
        database.Songs.Add(song);
        await database.SaveChangesAsync();

        await service.RecordPresenceAsync(session!.UserId, song.Id, isPlaying: true);
        var activity = await service.GetActivityAsync();

        var entry = Assert.Single(activity);
        Assert.Equal("listener", entry.Username);
        Assert.Equal("First Train", entry.SongTitle);
        Assert.Equal(song.Id, entry.SongId);
    }

    [Fact]
    public async Task Activity_ShowsIdleWhenTheClientIsPausedOnASong()
    {
        await using var database = CreateDatabase();
        var service = CreateService(database);
        var session = await service.RegisterAsync(
            new RegisterRequest("listener", "listener@example.com", "correct-horse-battery"));
        var song = new Song
        {
            Id = Guid.NewGuid(),
            Title = "First Train",
            Artist = "Someone",
            FilePath = "/music/first-train.mp3",
            Format = "mp3",
            SizeBytes = 1024,
            ModifiedAt = DateTimeOffset.UtcNow,
            IndexedAt = DateTimeOffset.UtcNow
        };
        database.Songs.Add(song);
        await database.SaveChangesAsync();

        await service.RecordPresenceAsync(
            session!.UserId,
            song.Id,
            "desktop",
            isPlaying: false);

        var entry = Assert.Single(await service.GetActivityAsync());
        Assert.Null(entry.SongId);
        Assert.Null(entry.SongTitle);
    }

    [Fact]
    public async Task Activity_KeepsTheSongWhenAnotherClientIsIdle()
    {
        await using var database = CreateDatabase();
        var service = CreateService(database);
        var session = await service.RegisterAsync(
            new RegisterRequest("listener", "listener@example.com", "correct-horse-battery"));
        var song = new Song
        {
            Id = Guid.NewGuid(),
            Title = "First Train",
            Artist = "Someone",
            FilePath = "/music/first-train.mp3",
            Format = "mp3",
            SizeBytes = 1024,
            ModifiedAt = DateTimeOffset.UtcNow,
            IndexedAt = DateTimeOffset.UtcNow
        };
        database.Songs.Add(song);
        await database.SaveChangesAsync();

        await service.RecordPresenceAsync(session!.UserId, song.Id, "desktop", isPlaying: true);
        await service.RecordPresenceAsync(session.UserId, null, "browser", isPlaying: false);

        var activity = await service.GetActivityAsync();

        var entry = Assert.Single(activity);
        Assert.Equal(song.Id, entry.SongId);
        Assert.Equal("First Train", entry.SongTitle);
    }

    [Fact]
    public async Task Activity_ShowsIdleWhenNoClientIsPlaying()
    {
        await using var database = CreateDatabase();
        var service = CreateService(database);
        var session = await service.RegisterAsync(
            new RegisterRequest("listener", "listener@example.com", "correct-horse-battery"));

        await service.RecordPresenceAsync(session!.UserId, null, "desktop", isPlaying: false);

        var entry = Assert.Single(await service.GetActivityAsync());
        Assert.Null(entry.SongId);
        Assert.Null(entry.SongTitle);
    }

    [Fact]
    public async Task Activity_ShowsTheRadioStationWhenThereIsNoSong()
    {
        await using var database = CreateDatabase();
        var service = CreateService(database);
        var session = await service.RegisterAsync(
            new RegisterRequest("listener", "listener@example.com", "correct-horse-battery"));

        await service.RecordPresenceAsync(
            session!.UserId,
            null,
            "desktop",
            isPlaying: true,
            radioName: "RTL",
            radioDetail: "France · généraliste");

        var entry = Assert.Single(await service.GetActivityAsync());
        Assert.Null(entry.SongId);
        Assert.Equal("RTL", entry.SongTitle);
        Assert.Equal("France · généraliste", entry.SongArtist);
    }

    [Fact]
    public async Task Register_RejectsAnExpiredInviteCode()
    {
        await using var database = CreateDatabase();
        var service = CreateService(database, RequireInvite());
        var owner = await service.RegisterAsync(
            new RegisterRequest("owner", "owner@example.com", "correct-horse-battery"));
        var invite = await service.CreateInviteAsync(
            owner!.UserId,
            new CreateInviteRequest(null, null));
        var stored = await database.InviteCodes.SingleAsync();
        stored.ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1);
        await database.SaveChangesAsync();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.RegisterAsync(
                new RegisterRequest(
                    "friend",
                    "friend@example.com",
                    "another-correct-password",
                    invite.Code)));
    }

    [Fact]
    public async Task Register_FirstAccountNeedsNoInviteEvenWhenRequired()
    {
        await using var database = CreateDatabase();
        var service = CreateService(database, RequireInvite());

        var owner = await service.RegisterAsync(
            new RegisterRequest("owner", "owner@example.com", "correct-horse-battery"));

        Assert.NotNull(owner);
        Assert.Equal(UserRoles.Admin, owner!.Role);
    }

    [Fact]
    public async Task TheSeededServerSettingsRequireAnInviteAfterTheOwner()
    {
        await using var database = CreateDatabase();
        database.ServerSettings.Add(new ServerSettings
        {
            Id = ServerSettings.SingletonId,
            RequireInvite = true
        });
        await database.SaveChangesAsync();
        // The test configuration defaults to false, so the stored row is what makes
        // the invite mandatory: exactly what startup seeds for a new installation.
        var service = CreateService(database);

        var owner = await service.RegisterAsync(
            new RegisterRequest("owner", "owner@example.com", "correct-horse-battery"));
        var withoutCode = await Assert.ThrowsAsync<ArgumentException>(() =>
            service.RegisterAsync(
                new RegisterRequest("friend", "friend@example.com", "another-correct-password")));

        Assert.NotNull(owner);
        Assert.Contains("invite", withoutCode.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RegistrationStatus_ReflectsInviteRequirement()
    {
        await using var database = CreateDatabase();
        var service = CreateService(database, RequireInvite());

        var beforeFirst = await service.GetRegistrationStatusAsync();
        await service.RegisterAsync(
            new RegisterRequest("owner", "owner@example.com", "correct-horse-battery"));
        var afterFirst = await service.GetRegistrationStatusAsync();

        Assert.True(beforeFirst.RegistrationOpen);
        Assert.False(beforeFirst.RequiresInvite);
        Assert.True(afterFirst.RegistrationOpen);
        Assert.True(afterFirst.RequiresInvite);
    }

    [Fact]
    public async Task RevokeInvite_RemovesIt()
    {
        await using var database = CreateDatabase();
        var service = CreateService(database, RequireInvite());
        var owner = await service.RegisterAsync(
            new RegisterRequest("owner", "owner@example.com", "correct-horse-battery"));
        var invite = await service.CreateInviteAsync(
            owner!.UserId,
            new CreateInviteRequest(null, null));

        var revoked = await service.RevokeInviteAsync(invite.Id);
        var missing = await service.RevokeInviteAsync(Guid.NewGuid());

        Assert.True(revoked);
        Assert.False(missing);
        Assert.Empty(await service.ListInvitesAsync());
    }

    [Fact]
    public async Task AdminReset_GivesTheOtherAccountAWorkingOneTimePassword()
    {
        await using var database = CreateDatabase();
        var service = CreateService(database);
        var admin = await service.RegisterAsync(
            new RegisterRequest("owner", "owner@example.com", "correct-horse-battery"));
        var listener = await service.RegisterAsync(
            new RegisterRequest("listener", "listener@example.com", "another-correct-password"));

        var reset = await service.ResetUserPasswordAsync(admin!.UserId, listener!.UserId);

        Assert.NotNull(reset);
        Assert.Equal("listener", reset!.Username);
        Assert.True(reset.Password.Length >= 12);
        // The old password stops working; the one shown to the admin signs in.
        Assert.Null(await service.LoginAsync(
            new LoginRequest("listener", "another-correct-password")));
        var signedIn = await service.LoginAsync(new LoginRequest("listener", reset.Password));
        Assert.NotNull(signedIn);
        Assert.Equal(listener.UserId, signedIn!.UserId);
        // Every session the listener had before is gone.
        Assert.Null(await service.RefreshAsync(new RefreshRequest(listener.RefreshToken)));
        // The admin's own session is untouched.
        Assert.NotNull(await service.RefreshAsync(new RefreshRequest(admin.RefreshToken)));
    }

    [Fact]
    public async Task AdminReset_RejectsSelfAndUnknownAccounts()
    {
        await using var database = CreateDatabase();
        var service = CreateService(database);
        var admin = await service.RegisterAsync(
            new RegisterRequest("owner", "owner@example.com", "correct-horse-battery"));

        await Assert.ThrowsAsync<ArgumentException>(
            () => service.ResetUserPasswordAsync(admin!.UserId, admin.UserId));
        Assert.Null(await service.ResetUserPasswordAsync(admin!.UserId, Guid.NewGuid()));
    }

    [Fact]
    public async Task ListUsers_ReportsLockedAccounts()
    {
        await using var database = CreateDatabase();
        var service = CreateService(database);
        await service.RegisterAsync(
            new RegisterRequest("owner", "owner@example.com", "correct-horse-battery"));
        var listener = await service.RegisterAsync(
            new RegisterRequest("listener", "listener@example.com", "another-correct-password"));
        var user = await database.Users.SingleAsync(item => item.Id == listener!.UserId);
        user.LockoutEnd = DateTimeOffset.UtcNow.AddMinutes(5);
        await database.SaveChangesAsync();

        var users = await service.ListUsersAsync();

        Assert.Equal(new[] { "listener", "owner" }, users.Select(item => item.Username).ToArray());
        Assert.True(users.Single(item => item.Id == listener!.UserId).Locked);
        Assert.False(users.Single(item => item.Username == "owner").Locked);
    }

    [Fact]
    public async Task DeleteAccount_RemovesTheUserAndTheirTokens()
    {
        await using var database = CreateDatabase();
        var presence = new PresenceTracker(TimeProvider.System);
        var service = CreateService(database, presence: presence);
        var registered = await service.RegisterAsync(
            new RegisterRequest("owner", "owner@example.com", "correct-horse-battery"));
        var listener = await service.RegisterAsync(
            new RegisterRequest("listener", "listener@example.com", "another-correct-password"));
        presence.Report(listener!.UserId, "phone", null, isPlaying: false);

        var result = await service.DeleteAccountAsync(listener.UserId);

        Assert.Equal(AccountDeletionResult.Deleted, result);
        Assert.DoesNotContain(await database.Users.ToArrayAsync(), user => user.Id == listener.UserId);
        Assert.DoesNotContain(await database.RefreshTokens.ToArrayAsync(), token => token.UserId == listener.UserId);
        Assert.Empty(presence.Snapshot());
        Assert.NotNull(await database.Users.SingleOrDefaultAsync(user => user.Id == registered!.UserId));
    }

    [Fact]
    public async Task DeleteAccount_RefusesToRemoveTheLastAdmin()
    {
        await using var database = CreateDatabase();
        var service = CreateService(database);
        var owner = await service.RegisterAsync(
            new RegisterRequest("owner", "owner@example.com", "correct-horse-battery"));

        var result = await service.DeleteAccountAsync(owner!.UserId);

        Assert.Equal(AccountDeletionResult.LastAdmin, result);
        Assert.NotNull(await database.Users.SingleOrDefaultAsync(user => user.Id == owner.UserId));
        Assert.NotNull(await service.LoginAsync(new LoginRequest("owner", "correct-horse-battery")));
    }

    [Fact]
    public async Task DeleteAccount_AllowsAnAdminWhenAnotherAdminExists()
    {
        await using var database = CreateDatabase();
        var service = CreateService(database);
        var owner = await service.RegisterAsync(
            new RegisterRequest("owner", "owner@example.com", "correct-horse-battery"));
        var second = await service.RegisterAsync(
            new RegisterRequest("second", "second@example.com", "another-correct-password"));
        var secondUser = await database.Users.SingleAsync(user => user.Id == second!.UserId);
        secondUser.Role = UserRoles.Admin;
        await database.SaveChangesAsync();

        var result = await service.DeleteAccountAsync(owner!.UserId);

        Assert.Equal(AccountDeletionResult.Deleted, result);
        Assert.NotNull(await database.Users.SingleOrDefaultAsync(user => user.Id == second!.UserId));
    }

    private static MusicDbContext CreateDatabase() =>
        new(new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    private static Dictionary<string, string?> RequireInvite() =>
        new() { ["Registration:RequireInvite"] = "true" };

    private static AuthService CreateService(
        MusicDbContext database,
        IDictionary<string, string?>? overrides = null,
        PresenceTracker? presence = null)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Jwt:SigningKey"] = SigningKey,
            ["Jwt:Issuer"] = "jesty-tests",
            ["Jwt:Audience"] = "jesty-test-clients",
            // The suite creates several accounts per scenario, so it opts out of
            // the invite requirement unless a test asks for it explicitly.
            ["Registration:RequireInvite"] = "false"
        };
        if (overrides is not null)
        {
            foreach (var pair in overrides)
            {
                settings[pair.Key] = pair.Value;
            }
        }

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build();
        return new AuthService(
            database,
            configuration,
            new PasswordHasher<UserAccount>(),
            presence ?? new PresenceTracker(TimeProvider.System));
    }

    private static ClaimsPrincipal ValidateAccessToken(string accessToken)
    {
        var handler = new JwtSecurityTokenHandler();
        return handler.ValidateToken(
            accessToken,
            new Microsoft.IdentityModel.Tokens.TokenValidationParameters
            {
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new Microsoft.IdentityModel.Tokens.SymmetricSecurityKey(
                    System.Text.Encoding.UTF8.GetBytes(SigningKey)),
                ValidateIssuer = true,
                ValidIssuer = "jesty-tests",
                ValidateAudience = true,
                ValidAudience = "jesty-test-clients",
                ValidateLifetime = true,
                ClockSkew = TimeSpan.Zero
            },
            out _);
    }
}
