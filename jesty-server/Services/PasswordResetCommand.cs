using System.Security.Cryptography;
using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Jesty.Music.Api.Services;

public sealed record PasswordResetResult(
    string? Username,
    string? GeneratedPassword,
    IReadOnlyList<string> AvailableUsernames);

/// <summary>
/// Operator command for a forgotten password: runs before the web host starts,
/// sets a new password for one account, clears its lockout and signs every
/// session of that account out. Because it never starts the API it also works
/// while the service is down or the password is lost.
/// </summary>
public static class PasswordResetCommand
{
    public const string Flag = "--reset-password";
    public const string PasswordFlag = "--password";

    private const int MinPasswordLength = 12;
    private const int MaxPasswordLength = 1024;
    private const int GeneratedPasswordLength = 18;
    // No 0/O, 1/l/I: the generated password is read from a console and typed back.
    private const string PasswordAlphabet =
        "abcdefghijkmnopqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    private const string Usage =
        "Usage: Jesty.Music.Api --reset-password <username-or-email> [--password <new-password>]\n" +
        "Without --password a strong random password is generated and printed.";

    public static bool IsRequested(IReadOnlyList<string> args) =>
        args.Any(arg => arg.Equals(Flag, StringComparison.OrdinalIgnoreCase)
            || arg.StartsWith(Flag + "=", StringComparison.OrdinalIgnoreCase));

    public static async Task<int> RunAsync(
        IReadOnlyList<string> args,
        string connectionString,
        TextWriter output,
        CancellationToken cancellationToken = default)
    {
        var options = new DbContextOptionsBuilder<MusicDbContext>()
            .UseNpgsql(connectionString)
            .Options;
        return await RunAsync(args, options, output, cancellationToken);
    }

    public static async Task<int> RunAsync(
        IReadOnlyList<string> args,
        DbContextOptions<MusicDbContext> options,
        TextWriter output,
        CancellationToken cancellationToken = default)
    {
        if (!TryParse(args, out var identifier, out var password, out var error))
        {
            output.WriteLine(error);
            output.WriteLine(Usage);
            return 2;
        }

        try
        {
            await using var database = new MusicDbContext(options);
            var result = await ResetAsync(database, identifier, password, cancellationToken);
            if (result.Username is null)
            {
                output.WriteLine($"No account matches '{identifier}'.");
                if (result.AvailableUsernames.Count > 0)
                {
                    output.WriteLine(
                        $"Accounts on this server: {string.Join(", ", result.AvailableUsernames)}.");
                }

                return 1;
            }

            output.WriteLine(
                $"Password updated for '{result.Username}'. Every session of that account was signed out.");
            if (result.GeneratedPassword is not null)
            {
                output.WriteLine($"New password: {result.GeneratedPassword}");
            }

            return 0;
        }
        catch (ArgumentException exception)
        {
            output.WriteLine(exception.Message);
            return 2;
        }
        catch (Exception exception)
        {
            output.WriteLine($"Could not reach the database: {exception.Message}");
            return 1;
        }
    }

    /// <summary>
    /// Sets a new password for one account (matched by username or email) and
    /// revokes its active refresh tokens. A null password generates a new one
    /// and returns it, so the caller can show it once.
    /// </summary>
    public static async Task<PasswordResetResult> ResetAsync(
        MusicDbContext database,
        string identifier,
        string? password,
        CancellationToken cancellationToken = default)
    {
        // A reset must not interleave with a refresh that has revoked its old
        // token but not yet inserted the replacement.
        await SessionMutationGate.WaitAsync(cancellationToken);
        try
        {
            return await ResetUnlockedAsync(database, identifier, password, cancellationToken);
        }
        finally
        {
            SessionMutationGate.Release();
        }
    }

    private static async Task<PasswordResetResult> ResetUnlockedAsync(
        MusicDbContext database,
        string identifier,
        string? password,
        CancellationToken cancellationToken)
    {
        var normalized = (identifier ?? string.Empty).Trim().ToLowerInvariant();
        var user = normalized.Length == 0
            ? null
            : await database.Users.FirstOrDefaultAsync(
                candidate => candidate.Username == normalized || candidate.Email == normalized,
                cancellationToken);

        if (user is null)
        {
            var usernames = await database.Users
                .OrderBy(candidate => candidate.Username)
                .Select(candidate => candidate.Username)
                .ToArrayAsync(cancellationToken);
            return new PasswordResetResult(null, null, usernames);
        }

        if (password is not null && password.Length is < MinPasswordLength or > MaxPasswordLength)
        {
            throw new ArgumentException(
                $"Password must contain {MinPasswordLength}-{MaxPasswordLength} characters.");
        }

        var generated = password is null;
        var newPassword = password ?? GeneratePassword();

        user.PasswordHash = new PasswordHasher<UserAccount>().HashPassword(user, newPassword);
        user.FailedLoginCount = 0;
        user.LockoutEnd = null;

        var now = DateTimeOffset.UtcNow;
        var activeTokens = await database.RefreshTokens
            .Where(token => token.UserId == user.Id
                && (token.RevokedAt == null || token.GraceUsedAt == null))
            .ToArrayAsync(cancellationToken);
        foreach (var token in activeTokens)
        {
            // A password reset must also close the 60s reuse grace of tokens
            // rotated just before the operator ran it.
            token.RevokedAt ??= now;
            token.GraceUsedAt ??= now;
        }

        await database.SaveChangesAsync(cancellationToken);
        return new PasswordResetResult(
            user.Username,
            generated ? newPassword : null,
            Array.Empty<string>());
    }

    private static bool TryParse(
        IReadOnlyList<string> args,
        out string identifier,
        out string? password,
        out string? error)
    {
        identifier = string.Empty;
        password = null;
        error = null;

        for (var index = 0; index < args.Count; index++)
        {
            var arg = args[index];
            if (arg.Equals(Flag, StringComparison.OrdinalIgnoreCase))
            {
                if (index + 1 >= args.Count || args[index + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    error = "Name the account to reset.";
                    return false;
                }

                identifier = args[++index].Trim();
            }
            else if (arg.StartsWith(Flag + "=", StringComparison.OrdinalIgnoreCase))
            {
                identifier = arg[(Flag.Length + 1)..].Trim();
            }
            else if (arg.Equals(PasswordFlag, StringComparison.OrdinalIgnoreCase))
            {
                if (index + 1 >= args.Count)
                {
                    error = "The --password option needs a value.";
                    return false;
                }

                password = args[++index];
            }
            else if (arg.StartsWith(PasswordFlag + "=", StringComparison.OrdinalIgnoreCase))
            {
                password = arg[(PasswordFlag.Length + 1)..];
            }
        }

        if (string.IsNullOrWhiteSpace(identifier))
        {
            error = "Name the account to reset.";
            return false;
        }

        return true;
    }

    private static string GeneratePassword()
    {
        var characters = new char[GeneratedPasswordLength];
        for (var index = 0; index < characters.Length; index++)
        {
            characters[index] =
                PasswordAlphabet[RandomNumberGenerator.GetInt32(PasswordAlphabet.Length)];
        }

        return new string(characters);
    }
}
