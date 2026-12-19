using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Jesty.Music.Api.Contracts;
using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Infrastructure;

namespace Jesty.Music.Api.Services;

public enum AccountDeletionResult
{
    Deleted,
    NotFound,
    LastAdmin
}

public sealed class AuthService(
    MusicDbContext database,
    IConfiguration configuration,
    IPasswordHasher<UserAccount> passwordHasher,
    PresenceTracker presence,
    PartyService? parties = null)
{
    private static readonly TimeSpan AccessTokenLifetime = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan RefreshTokenLifetime = TimeSpan.FromDays(90);

    // Two tabs (or a tab and the desktop window) can refresh at the same instant and
    // one still holds the pair the other just rotated. Replaying a token that was
    // rotated this recently is a race, not a stolen token, so it gets a fresh pair.
    private static readonly TimeSpan RefreshReuseGrace = TimeSpan.FromMinutes(1);
    private const int MaxFailedLogins = 5;
    private static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(5);

    // Registration reads the invite usage counter and decides whether the account is
    // the very first one (the owner), then writes. Two concurrent sign-ups must not
    // interleave, or they can exceed MaxUses or both become the owner.
    private static readonly SemaphoreSlim RegistrationGate = new(1, 1);

    // Deleting the last administrator checks the remaining count before removing
    // the row; two concurrent deletes must not both pass the check.
    private static readonly SemaphoreSlim AccountDeleteGate = new(1, 1);

    // Ambiguous characters (I, O, 0, 1) are left out so codes are easy to read aloud.
    private const string InviteAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    private const int InviteCodeLength = 12;

    private static class DummyHash
    {
        public static readonly string Value =
            new PasswordHasher<UserAccount>().HashPassword(new UserAccount(), "jesty-timing-placeholder");
    }

    public async Task<AuthTokens?> RegisterAsync(
        RegisterRequest request,
        CancellationToken cancellationToken = default)
    {
        var (username, email, password) = ValidateRegistration(request);

        await RegistrationGate.WaitAsync(cancellationToken);
        try
        {
            var hasUsers = await database.Users.AnyAsync(cancellationToken);

            InviteCode? invite = null;
            if (hasUsers)
            {
                if (!configuration.GetValue("Registration:Enabled", true))
                {
                    throw new ArgumentException("Registration is closed on this server.");
                }

                if (await RequireInviteAsync(cancellationToken))
                {
                    invite = await FindUsableInviteAsync(request.InviteCode, cancellationToken);
                }
            }

            if (await database.Users.AnyAsync(
                    user => user.Username == username || user.Email == email,
                    cancellationToken))
            {
                return null;
            }

            var user = new UserAccount
            {
                Id = Guid.NewGuid(),
                Username = username,
                Email = email,
                CreatedAt = DateTimeOffset.UtcNow,
                // The first account on a fresh server owns the library.
                Role = hasUsers ? UserRoles.User : UserRoles.Admin
            };
            user.PasswordHash = passwordHasher.HashPassword(user, password);
            database.Users.Add(user);

            if (invite is not null)
            {
                invite.UseCount++;
                invite.LastUsedAt = DateTimeOffset.UtcNow;
                invite.LastUsedByUserId = user.Id;
            }

            await database.SaveChangesAsync(cancellationToken);

            return await IssueTokensAsync(
                user,
                cancellationToken,
                clientId: request.ClientId,
                deviceName: request.DeviceName);
        }
        finally
        {
            RegistrationGate.Release();
        }
    }

    public async Task<RegistrationStatus> GetRegistrationStatusAsync(
        CancellationToken cancellationToken = default)
    {
        var hasUsers = await database.Users.AnyAsync(cancellationToken);
        var registrationEnabled = configuration.GetValue("Registration:Enabled", true);
        return new RegistrationStatus(
            RegistrationOpen: !hasUsers || registrationEnabled,
            RequiresInvite: hasUsers
                && registrationEnabled
                && await RequireInviteAsync(cancellationToken));
    }

    public async Task<ServerSettingsResponse> GetServerSettingsAsync(
        CancellationToken cancellationToken = default)
    {
        var settings = await database.ServerSettings
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.Id == ServerSettings.SingletonId,
                cancellationToken);
        return new ServerSettingsResponse(
            settings?.RequireInvite ?? configuration.GetValue("Registration:RequireInvite", false));
    }

    public async Task<ServerSettingsResponse> UpdateServerSettingsAsync(
        bool requireInvite,
        CancellationToken cancellationToken = default)
    {
        var settings = await database.ServerSettings.SingleOrDefaultAsync(
            item => item.Id == ServerSettings.SingletonId,
            cancellationToken);
        if (settings is null)
        {
            settings = new ServerSettings { Id = ServerSettings.SingletonId };
            database.ServerSettings.Add(settings);
        }

        settings.RequireInvite = requireInvite;
        await database.SaveChangesAsync(cancellationToken);
        return new ServerSettingsResponse(settings.RequireInvite);
    }

    public async Task<InviteResponse> CreateInviteAsync(
        Guid createdByUserId,
        CreateInviteRequest request,
        CancellationToken cancellationToken = default)
    {
        var note = string.IsNullOrWhiteSpace(request?.Note) ? null : request.Note.Trim();
        if (note is { Length: > 200 })
        {
            throw new ArgumentException("Invite note must be 200 characters or fewer.");
        }

        DateTimeOffset? expiresAt = null;
        if (request?.ExpiresInDays is { } days)
        {
            if (days is < 1 or > 365)
            {
                throw new ArgumentException("Invite expiry must be between 1 and 365 days.");
            }

            expiresAt = DateTimeOffset.UtcNow.AddDays(days);
        }

        int? maxUses = null;
        if (request?.MaxUses is { } uses)
        {
            if (uses is < 1 or > 1000)
            {
                throw new ArgumentException("Max uses must be between 1 and 1000.");
            }

            maxUses = uses;
        }

        var invite = new InviteCode
        {
            Id = Guid.NewGuid(),
            Code = await GenerateUniqueInviteCodeAsync(cancellationToken),
            Note = note,
            CreatedByUserId = createdByUserId,
            CreatedAt = DateTimeOffset.UtcNow,
            ExpiresAt = expiresAt,
            MaxUses = maxUses
        };
        database.InviteCodes.Add(invite);
        await database.SaveChangesAsync(cancellationToken);
        return ToInviteResponse(invite, null);
    }

    public async Task<IReadOnlyList<InviteResponse>> ListInvitesAsync(
        CancellationToken cancellationToken = default)
    {
        var invites = await database.InviteCodes
            .AsNoTracking()
            .OrderByDescending(invite => invite.CreatedAt)
            .ToArrayAsync(cancellationToken);

        var usedByIds = invites
            .Where(invite => invite.LastUsedByUserId is not null)
            .Select(invite => invite.LastUsedByUserId!.Value)
            .Distinct()
            .ToArray();
        var usernames = await database.Users
            .AsNoTracking()
            .Where(user => usedByIds.Contains(user.Id))
            .ToDictionaryAsync(user => user.Id, user => user.Username, cancellationToken);

        return invites
            .Select(invite => ToInviteResponse(
                invite,
                invite.LastUsedByUserId is { } id && usernames.TryGetValue(id, out var username)
                    ? username
                    : null))
            .ToArray();
    }

    public async Task<bool> RevokeInviteAsync(
        Guid inviteId,
        CancellationToken cancellationToken = default)
    {
        var invite = await database.InviteCodes.SingleOrDefaultAsync(
            candidate => candidate.Id == inviteId,
            cancellationToken);
        if (invite is null)
        {
            return false;
        }

        database.InviteCodes.Remove(invite);
        await database.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<AccountProfile?> GetAccountProfileAsync(
        Guid userId,
        CancellationToken cancellationToken = default) =>
        await database.Users
            .AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(user => new AccountProfile(
                user.Id,
                user.Username,
                user.Email,
                user.Role,
                user.AvatarData != null))
            .SingleOrDefaultAsync(cancellationToken);

    /// <summary>
    /// Permanently removes a listener's account. Owned playlists, likes, ratings,
    /// listening history, tokens, devices and sync imports cascade with the user.
    /// The last administrator cannot be deleted or the server would be locked out
    /// of its admin panel.
    /// </summary>
    public async Task<AccountDeletionResult> DeleteAccountAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        await AccountDeleteGate.WaitAsync(cancellationToken);
        try
        {
            // Serialized with refreshes so a concurrent rotation cannot insert a
            // token row for a user that this delete just removed.
            await SessionMutationGate.WaitAsync(cancellationToken);
            try
            {
                var user = await database.Users.SingleOrDefaultAsync(
                    candidate => candidate.Id == userId,
                    cancellationToken);
                if (user is null)
                {
                    return AccountDeletionResult.NotFound;
                }

                if (user.Role == UserRoles.Admin)
                {
                    var hasAnotherAdmin = await database.Users.AnyAsync(
                        candidate => candidate.Id != userId && candidate.Role == UserRoles.Admin,
                        cancellationToken);
                    if (!hasAnotherAdmin)
                    {
                        return AccountDeletionResult.LastAdmin;
                    }
                }

                database.Users.Remove(user);
                await database.SaveChangesAsync(cancellationToken);
                presence.Remove(userId);
                parties?.RemoveUser(userId);
                return AccountDeletionResult.Deleted;
            }
            finally
            {
                SessionMutationGate.Release();
            }
        }
        finally
        {
            AccountDeleteGate.Release();
        }
    }

    public async Task<bool> SetAvatarAsync(
        Guid userId,
        string contentType,
        byte[] data,
        CancellationToken cancellationToken = default)
    {
        var user = await database.Users.SingleOrDefaultAsync(
            candidate => candidate.Id == userId,
            cancellationToken);
        if (user is null)
        {
            return false;
        }

        user.AvatarContentType = contentType;
        user.AvatarData = data;
        await database.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> ClearAvatarAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var user = await database.Users.SingleOrDefaultAsync(
            candidate => candidate.Id == userId,
            cancellationToken);
        if (user is null)
        {
            return false;
        }

        user.AvatarContentType = null;
        user.AvatarData = null;
        await database.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<(string ContentType, byte[] Data)?> GetAvatarAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var avatar = await database.Users
            .AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(user => new { user.AvatarContentType, user.AvatarData })
            .SingleOrDefaultAsync(cancellationToken);
        if (avatar?.AvatarData is null || avatar.AvatarContentType is null)
        {
            return null;
        }

        return (avatar.AvatarContentType, avatar.AvatarData);
    }

    public async Task<EmailUpdateResult> UpdateEmailAsync(
        Guid userId,
        string email,
        CancellationToken cancellationToken = default)
    {
        var normalizedEmail = NormalizeEmail(email);
        var user = await database.Users.SingleOrDefaultAsync(
            candidate => candidate.Id == userId,
            cancellationToken);
        if (user is null)
        {
            return EmailUpdateResult.UserNotFound;
        }

        if (string.Equals(user.Email, normalizedEmail, StringComparison.Ordinal))
        {
            return EmailUpdateResult.Updated;
        }

        if (await database.Users.AnyAsync(
                candidate => candidate.Id != userId && candidate.Email == normalizedEmail,
                cancellationToken))
        {
            return EmailUpdateResult.EmailInUse;
        }

        user.Email = normalizedEmail;
        await database.SaveChangesAsync(cancellationToken);
        return EmailUpdateResult.Updated;
    }

    public async Task<AuthTokens?> ChangePasswordAsync(
        Guid userId,
        ChangePasswordRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request is null ||
            string.IsNullOrEmpty(request.CurrentPassword) ||
            request.CurrentPassword.Length > 1024 ||
            string.IsNullOrEmpty(request.NewPassword) ||
            request.NewPassword.Length is < 12 or > 1024)
        {
            throw new ArgumentException(
                "Current password is required and the new password must contain 12-1024 characters.");
        }

        // Serialized with refreshes so a refresh already between revoking its old
        // token and inserting its replacement cannot mint an active session after
        // this password change.
        await SessionMutationGate.WaitAsync(cancellationToken);
        try
        {
            var user = await database.Users.SingleOrDefaultAsync(
                candidate => candidate.Id == userId,
                cancellationToken);
            if (user is null ||
                passwordHasher.VerifyHashedPassword(
                    user,
                    user.PasswordHash,
                    request.CurrentPassword) == PasswordVerificationResult.Failed)
            {
                return null;
            }

            user.PasswordHash = passwordHasher.HashPassword(user, request.NewPassword);
            var now = DateTimeOffset.UtcNow;
            var activeTokens = await database.RefreshTokens
                .Where(token => token.UserId == userId
                    && (token.RevokedAt == null || token.GraceUsedAt == null))
                .ToArrayAsync(cancellationToken);
            foreach (var activeToken in activeTokens)
            {
                // Mark a rotated token's grace window as consumed too, otherwise a
                // recently rotated token could still be replayed inside the 60s grace
                // window after the password changed.
                activeToken.RevokedAt ??= now;
                activeToken.GraceUsedAt ??= now;
            }

            var (refreshToken, plainRefreshToken) = CreateRefreshToken(
                userId,
                clientId: request.ClientId,
                deviceName: request.DeviceName);
            database.RefreshTokens.Add(refreshToken);
            await database.SaveChangesAsync(cancellationToken);
            return CreateTokenResponse(user, refreshToken, plainRefreshToken);
        }
        finally
        {
            SessionMutationGate.Release();
        }
    }

    /// <summary>The active sessions for one account, one row per signed-in device.</summary>
    public async Task<IReadOnlyList<SessionInfo>> ListSessionsAsync(
        Guid userId,
        Guid? currentSessionId,
        CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        var active = await database.RefreshTokens
            .AsNoTracking()
            .Where(token => token.UserId == userId
                && token.RevokedAt == null
                && token.ExpiresAt > now)
            .ToArrayAsync(cancellationToken);
        if (active.Length == 0)
        {
            return Array.Empty<SessionInfo>();
        }

        var sessionIds = active.Select(token => token.SessionId).Distinct().ToArray();
        var starts = await database.RefreshTokens
            .AsNoTracking()
            .Where(token => token.UserId == userId && sessionIds.Contains(token.SessionId))
            .GroupBy(token => token.SessionId)
            .Select(group => new { SessionId = group.Key, StartedAt = group.Min(token => token.CreatedAt) })
            .ToDictionaryAsync(item => item.SessionId, item => item.StartedAt, cancellationToken);

        return active
            .GroupBy(token => token.SessionId)
            .Select(group => group
                .OrderByDescending(token => token.LastSeenAt ?? token.CreatedAt)
                .First())
            .OrderByDescending(token => token.LastSeenAt ?? token.CreatedAt)
            .Select(token => new SessionInfo(
                token.SessionId,
                token.DeviceName,
                token.ClientId,
                starts.TryGetValue(token.SessionId, out var started) ? started : token.CreatedAt,
                token.LastSeenAt ?? token.CreatedAt,
                token.ExpiresAt,
                currentSessionId == token.SessionId))
            .ToArray();
    }

    /// <summary>Signs one device out by revoking every token that belongs to its session.</summary>
    public async Task<bool> RevokeSessionAsync(
        Guid userId,
        Guid sessionId,
        CancellationToken cancellationToken = default)
    {
        await SessionMutationGate.WaitAsync(cancellationToken);
        try
        {
            var tokens = await database.RefreshTokens
                .Where(token => token.UserId == userId && token.SessionId == sessionId)
                .ToArrayAsync(cancellationToken);
            if (tokens.Length == 0)
            {
                return false;
            }

            var now = DateTimeOffset.UtcNow;
            foreach (var token in tokens)
            {
                token.RevokedAt ??= now;
                token.GraceUsedAt ??= now;
            }

            await database.SaveChangesAsync(cancellationToken);
            return true;
        }
        finally
        {
            SessionMutationGate.Release();
        }
    }

    /// <summary>The account list an admin sees on the server tab.</summary>
    public async Task<IReadOnlyList<AdminUserSummary>> ListUsersAsync(
        CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        var users = await database.Users
            .AsNoTracking()
            .OrderBy(user => user.Username)
            .ToListAsync(cancellationToken);
        return users
            .Select(user => new AdminUserSummary(
                user.Id,
                user.Username,
                user.Email,
                user.Role,
                user.CreatedAt,
                user.LockoutEnd is { } lockoutEnd && lockoutEnd > now))
            .ToList();
    }

    /// <summary>
    /// Gives another account a fresh one-time password and signs its existing
    /// sessions out. The admin reads the password once and shares it with the
    /// listener; they can change it from their own account page afterwards.
    /// </summary>
    public async Task<AdminPasswordResetResponse?> ResetUserPasswordAsync(
        Guid actorUserId,
        Guid targetUserId,
        CancellationToken cancellationToken = default)
    {
        if (actorUserId == targetUserId)
        {
            throw new ArgumentException(
                "Change your own password from your account settings.");
        }

        var target = await database.Users
            .AsNoTracking()
            .SingleOrDefaultAsync(user => user.Id == targetUserId, cancellationToken);
        if (target is null)
        {
            return null;
        }

        var result = await PasswordResetCommand.ResetAsync(
            database,
            target.Username,
            password: null,
            cancellationToken);
        return result.GeneratedPassword is null
            ? null
            : new AdminPasswordResetResponse(
                target.Id,
                target.Username,
                result.GeneratedPassword);
    }

    public async Task<AuthTokens?> LoginAsync(
        LoginRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request is null ||
            string.IsNullOrWhiteSpace(request.Username) ||
            request.Username.Trim().Length > 254 ||
            string.IsNullOrEmpty(request.Password) ||
            request.Password.Length > 1024)
        {
            return null;
        }

        // The identifier is either a username or an email address.
        var identifier = request.Username.Trim().ToLowerInvariant();
        var user = await database.Users.FirstOrDefaultAsync(
            candidate => candidate.Username == identifier || candidate.Email == identifier,
            cancellationToken);
        if (user is null)
        {
            // Spend roughly the same time as a real check so usernames can't be probed by timing.
            passwordHasher.VerifyHashedPassword(
                new UserAccount(),
                DummyHash.Value,
                request.Password);
            return null;
        }

        if (user.LockoutEnd is { } lockoutEnd && lockoutEnd > DateTimeOffset.UtcNow)
        {
            return null;
        }

        var verification = passwordHasher.VerifyHashedPassword(
            user,
            user.PasswordHash,
            request.Password);
        if (verification == PasswordVerificationResult.Failed)
        {
            var now = DateTimeOffset.UtcNow;
            if (database.Database.IsRelational())
            {
                // Parallel guesses must not overwrite each other's counter: count
                // and lock in one conditional statement so the threshold holds.
                await database.Users
                    .Where(candidate => candidate.Id == user.Id)
                    .ExecuteUpdateAsync(
                        setters => setters
                            .SetProperty(
                                candidate => candidate.LockoutEnd,
                                candidate => candidate.FailedLoginCount + 1 >= MaxFailedLogins
                                    ? now.Add(LockoutDuration)
                                    : candidate.LockoutEnd)
                            .SetProperty(
                                candidate => candidate.FailedLoginCount,
                                candidate => candidate.FailedLoginCount + 1 >= MaxFailedLogins
                                    ? 0
                                    : candidate.FailedLoginCount + 1),
                        cancellationToken);
            }
            else
            {
                user.FailedLoginCount++;
                if (user.FailedLoginCount >= MaxFailedLogins)
                {
                    user.LockoutEnd = now.Add(LockoutDuration);
                    user.FailedLoginCount = 0;
                }

                await database.SaveChangesAsync(cancellationToken);
            }

            return null;
        }

        user.FailedLoginCount = 0;
        user.LockoutEnd = null;

        if (verification == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PasswordHash = passwordHasher.HashPassword(user, request.Password);
        }

        return await IssueTokensAsync(
            user,
            cancellationToken,
            clientId: request.ClientId,
            deviceName: request.DeviceName);
    }

    public async Task<AuthTokens?> RefreshAsync(
        RefreshRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.RefreshToken))
        {
            return null;
        }

        await SessionMutationGate.WaitAsync(cancellationToken);
        try
        {
            var hash = HashToken(request.RefreshToken);
            var storedToken = await database.RefreshTokens
                .Include(token => token.User)
                .SingleOrDefaultAsync(token => token.TokenHash == hash, cancellationToken);
            if (storedToken is null)
            {
                return null;
            }

            var now = DateTimeOffset.UtcNow;
            if (storedToken.ExpiresAt <= now
                || (storedToken.User.LockoutEnd is { } lockoutEnd && lockoutEnd > now))
            {
                return null;
            }

            if (storedToken.RevokedAt is not null)
            {
                if (storedToken.ReplacedById is not null
                    && storedToken.GraceUsedAt is null
                    && now - storedToken.RevokedAt.Value <= RefreshReuseGrace)
                {
                    // Two tabs can refresh at the same instant and one still holds the
                    // pair the other just rotated, so the first replay gets a pair.
                    // The conditional update is the claim: only one request can consume
                    // the grace window, even with more than one server process.
                    if (database.Database.IsRelational())
                    {
                        var claimed = await database.RefreshTokens
                            .Where(token => token.Id == storedToken.Id
                                && token.ReplacedById != null
                                && token.GraceUsedAt == null
                                && token.RevokedAt != null)
                            .ExecuteUpdateAsync(
                                setters => setters.SetProperty(token => token.GraceUsedAt, now),
                                cancellationToken);
                        if (claimed == 0)
                        {
                            return null;
                        }
                    }
                    else
                    {
                        storedToken.GraceUsedAt = now;
                    }

                    var (graceToken, plainGraceToken) = CreateRefreshToken(
                        storedToken.UserId,
                        sessionId: storedToken.SessionId,
                        clientId: request.ClientId ?? storedToken.ClientId,
                        deviceName: request.DeviceName ?? storedToken.DeviceName);
                    database.RefreshTokens.Add(graceToken);
                    await database.SaveChangesAsync(cancellationToken);
                    return CreateTokenResponse(storedToken.User, graceToken, plainGraceToken);
                }

                // A replay outside the grace window (or a second replay of the same
                // token) is stale, not proof of theft: reject only this request. The
                // active tokens used to be revoked here, which signed out every tab,
                // phone and desktop window as soon as one client woke up holding a
                // token the server had already rotated.
                return null;
            }

            var (replacement, plainRefreshToken) = CreateRefreshToken(
                storedToken.UserId,
                sessionId: storedToken.SessionId,
                clientId: request.ClientId ?? storedToken.ClientId,
                deviceName: request.DeviceName ?? storedToken.DeviceName);
            if (database.Database.IsRelational())
            {
                var claimed = await database.RefreshTokens
                    .Where(token => token.Id == storedToken.Id
                        && token.RevokedAt == null
                        && token.ExpiresAt > now)
                    .ExecuteUpdateAsync(
                        setters => setters
                            .SetProperty(token => token.RevokedAt, now)
                            .SetProperty(token => token.LastSeenAt, now)
                            .SetProperty(token => token.ReplacedById, replacement.Id),
                        cancellationToken);
                if (claimed == 0)
                {
                    return null;
                }
            }
            else
            {
                storedToken.RevokedAt = now;
                storedToken.LastSeenAt = now;
                storedToken.ReplacedById = replacement.Id;
            }

            database.RefreshTokens.Add(replacement);
            await database.SaveChangesAsync(cancellationToken);

            return CreateTokenResponse(storedToken.User, replacement, plainRefreshToken);
        }
        finally
        {
            SessionMutationGate.Release();
        }
    }

    public async Task RevokeRefreshTokenAsync(
        LogoutRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.RefreshToken))
        {
            return;
        }

        await SessionMutationGate.WaitAsync(cancellationToken);
        try
        {
            var hash = HashToken(request.RefreshToken);
            var token = await database.RefreshTokens.SingleOrDefaultAsync(
                item => item.TokenHash == hash,
                cancellationToken);
            if (token is null)
            {
                return;
            }

            var now = DateTimeOffset.UtcNow;
            var sessionTokens = await database.RefreshTokens
                .Where(item => item.UserId == token.UserId && item.SessionId == token.SessionId)
                .ToArrayAsync(cancellationToken);
            foreach (var sessionToken in sessionTokens)
            {
                // Block the reuse grace window and revoke every token of the session;
                // logging out with a just-rotated token must also kill its active
                // replacement instead of leaving that session signed in.
                sessionToken.GraceUsedAt ??= now;
                sessionToken.RevokedAt ??= now;
            }

            await database.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            SessionMutationGate.Release();
        }
    }

    public async Task RecordPresenceAsync(
        Guid userId,
        Guid? songId,
        string? clientId = null,
        bool isPlaying = false,
        string? radioName = null,
        string? radioDetail = null,
        string? deviceName = null,
        bool canTransfer = false,
        CancellationToken cancellationToken = default)
    {
        // Presence is tracked per client so an idle device cannot overwrite the
        // song reported by the device that is actually playing.
        presence.Report(
            userId,
            clientId,
            songId,
            isPlaying,
            radioName,
            radioDetail,
            deviceName,
            canTransfer);

        var user = await database.Users.SingleOrDefaultAsync(
            candidate => candidate.Id == userId,
            cancellationToken);
        if (user is null)
        {
            return;
        }

        // Keep the persisted snapshot for "last seen" history and as a fallback
        // until the in-memory sessions are populated again after a restart. Only
        // a playing client may publish a track, so a paused player cannot keep a
        // song in the activity list through the database fallback either.
        user.LastSeenAt = DateTimeOffset.UtcNow;
        user.CurrentSongId = isPlaying ? songId : null;
        await database.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ActivityUser>> GetActivityAsync(
        CancellationToken cancellationToken = default)
    {
        var presences = presence.Snapshot().ToDictionary(entry => entry.UserId);
        var cutoff = DateTimeOffset.UtcNow.Subtract(PresenceTracker.OnlineWindow);

        // The friends bar lists every account, not only the ones online right now;
        // the online flag lets the client show Offline instead of hiding them.
        var users = await database.Users
            .AsNoTracking()
            .Select(user => new
            {
                user.Id,
                user.Username,
                user.Role,
                user.CurrentSongId,
                HasAvatar = user.AvatarData != null,
                user.LastSeenAt
            })
            .ToArrayAsync(cancellationToken);

        var onlineIds = users
            .Where(user => presences.ContainsKey(user.Id)
                || (user.LastSeenAt is { } lastSeen && lastSeen >= cutoff))
            .Select(user => user.Id)
            .ToHashSet();

        Guid? SongFor(Guid userId, Guid? storedSongId) =>
            presences.TryGetValue(userId, out var live) ? live.SongId : storedSongId;

        var songIds = users
            .Where(user => onlineIds.Contains(user.Id))
            .Select(user => SongFor(user.Id, user.CurrentSongId))
            .Where(songId => songId is not null)
            .Select(songId => songId!.Value)
            .Distinct()
            .ToArray();
        var songs = await database.Songs
            .AsNoTracking()
            .Where(song => songIds.Contains(song.Id))
            .ToDictionaryAsync(song => song.Id, song => song, cancellationToken);

        return users
            .Select(user =>
            {
                var online = onlineIds.Contains(user.Id);
                presences.TryGetValue(user.Id, out var live);
                Song? song = null;
                if (online
                    && SongFor(user.Id, user.CurrentSongId) is { } id
                    && songs.TryGetValue(id, out var found))
                {
                    song = found;
                }

                // A radio station has no library song, so presence carries its name
                // in the same title/artist fields the activity list already renders.
                var title = online ? live?.RadioName ?? song?.Title : null;
                var artist = online
                    ? (live?.RadioName is not null ? live.RadioDetail : song?.Artist)
                    : null;

                return new ActivityUser(
                    user.Id,
                    user.Username,
                    user.Role,
                    online ? song?.Id : null,
                    title,
                    artist,
                    user.HasAvatar,
                    online);
            })
            .OrderByDescending(user => user.IsOnline)
            .ThenBy(user => user.Username, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private async Task<AuthTokens> IssueTokensAsync(
        UserAccount user,
        CancellationToken cancellationToken,
        string? clientId = null,
        string? deviceName = null)
    {
        var (refreshToken, plainRefreshToken) = CreateRefreshToken(
            user.Id,
            clientId: clientId,
            deviceName: deviceName);
        database.RefreshTokens.Add(refreshToken);
        await database.SaveChangesAsync(cancellationToken);
        return CreateTokenResponse(user, refreshToken, plainRefreshToken);
    }

    private AuthTokens CreateTokenResponse(
        UserAccount user,
        RefreshToken refreshToken,
        string plainRefreshToken)
    {
        var accessExpiresAt = DateTimeOffset.UtcNow.Add(AccessTokenLifetime);
        var claims = new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new Claim(JwtRegisteredClaimNames.UniqueName, user.Username),
            new Claim("role", user.Role),
            new Claim("sid", refreshToken.SessionId.ToString()),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
        };
        var signingKey = new SymmetricSecurityKey(
            Encoding.UTF8.GetBytes(configuration["Jwt:SigningKey"]
                ?? throw new InvalidOperationException("JWT signing key is not configured.")));
        var token = new JwtSecurityToken(
            issuer: configuration["Jwt:Issuer"] ?? "jesty-server",
            audience: configuration["Jwt:Audience"] ?? "jesty-local-clients",
            claims: claims,
            expires: accessExpiresAt.UtcDateTime,
            signingCredentials: new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256));

        return new AuthTokens(
            user.Id,
            user.Username,
            new JwtSecurityTokenHandler().WriteToken(token),
            accessExpiresAt,
            plainRefreshToken,
            refreshToken.ExpiresAt,
            user.Role);
    }

    private async Task<InviteCode> FindUsableInviteAsync(
        string? code,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            throw new ArgumentException(
                "An invite code is required to create an account on this server.");
        }

        var normalized = NormalizeInviteCode(code);
        var invite = await database.InviteCodes.SingleOrDefaultAsync(
            candidate => candidate.Code == normalized,
            cancellationToken);
        if (invite is null)
        {
            throw new ArgumentException("That invite code is not valid.");
        }

        if (invite.MaxUses is { } maxUses && invite.UseCount >= maxUses)
        {
            throw new ArgumentException(
                "That invite code has already been used the maximum number of times.");
        }

        if (invite.ExpiresAt is { } expiresAt && expiresAt <= DateTimeOffset.UtcNow)
        {
            throw new ArgumentException("That invite code has expired.");
        }

        return invite;
    }

    private async Task<bool> RequireInviteAsync(CancellationToken cancellationToken)
    {
        var settings = await database.ServerSettings
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.Id == ServerSettings.SingletonId,
                cancellationToken);
        return settings?.RequireInvite
            ?? configuration.GetValue("Registration:RequireInvite", true);
    }

    private async Task<string> GenerateUniqueInviteCodeAsync(CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var code = GenerateInviteCode();
            if (!await database.InviteCodes.AnyAsync(
                    invite => invite.Code == code,
                    cancellationToken))
            {
                return code;
            }
        }

        throw new InvalidOperationException("Could not generate a unique invite code.");
    }

    private static string GenerateInviteCode()
    {
        var bytes = RandomNumberGenerator.GetBytes(InviteCodeLength);
        var characters = new char[InviteCodeLength];
        for (var index = 0; index < characters.Length; index++)
        {
            characters[index] = InviteAlphabet[bytes[index] % InviteAlphabet.Length];
        }

        return new string(characters);
    }

    private static string NormalizeInviteCode(string code) =>
        new(code.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    private static InviteResponse ToInviteResponse(InviteCode invite, string? lastUsedByUsername) =>
        new(
            invite.Id,
            invite.Code,
            invite.Note,
            invite.CreatedAt,
            invite.ExpiresAt,
            invite.MaxUses,
            invite.UseCount,
            invite.LastUsedAt,
            lastUsedByUsername);

    private static (string Username, string Email, string Password) ValidateRegistration(
        RegisterRequest request)
    {
        if (request is null ||
            request.Username is null ||
            request.Email is null ||
            request.Password is null)
        {
            throw new ArgumentException("Username, email, and password are required.");
        }

        var username = request.Username.Trim().ToLowerInvariant();
        if (username.Length is < 3 or > 64 ||
            username.Any(character =>
                !char.IsLetterOrDigit(character) && character is not '_' and not '-' and not '.'))
        {
            throw new ArgumentException(
                "Username must be 3-64 characters and use letters, numbers, '.', '_' or '-'.");
        }

        var email = NormalizeEmail(request.Email);
        if (request.Password.Length is < 12 or > 1024)
        {
            throw new ArgumentException("Password must contain 12-1024 characters.");
        }

        return (username, email, request.Password);
    }

    private static string NormalizeEmail(string email)
    {
        var normalizedEmail = email?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(normalizedEmail) ||
            normalizedEmail.Length > 254 ||
            !new EmailAddressAttribute().IsValid(normalizedEmail))
        {
            throw new ArgumentException("Enter a valid email address (maximum 254 characters).");
        }

        return normalizedEmail;
    }

    private static (RefreshToken Entity, string PlainToken) CreateRefreshToken(
        Guid userId,
        Guid? sessionId = null,
        string? clientId = null,
        string? deviceName = null)
    {
        var plainToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
        var now = DateTimeOffset.UtcNow;
        var token = new RefreshToken
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            TokenHash = HashToken(plainToken),
            SessionId = sessionId ?? Guid.NewGuid(),
            ClientId = NormalizeDeviceField(clientId, 100),
            DeviceName = NormalizeDeviceField(deviceName, 200),
            CreatedAt = now,
            ExpiresAt = now.Add(RefreshTokenLifetime),
            LastSeenAt = now
        };
        return (token, plainToken);
    }

    private static string? NormalizeDeviceField(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    private static string HashToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();
}

public enum EmailUpdateResult
{
    Updated,
    EmailInUse,
    UserNotFound
}
