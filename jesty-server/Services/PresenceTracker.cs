using System.Collections.Concurrent;
using Jesty.Music.Api.Contracts;

namespace Jesty.Music.Api.Services;

/// <summary>
/// Keeps one presence entry per signed-in client instead of one per user.
/// Without that, every heartbeat that carried no song (a second device sitting
/// on the library, a background tab) overwrote the song reported by the client
/// that was actually playing, so people mostly showed up as "Idle".
///
/// It also remembers which client started playing last, so the other clients of
/// the same account can pause, and carries one-shot transfer commands between
/// them.
/// </summary>
public sealed class PresenceTracker(TimeProvider clock)
{
    /// <summary>
    /// How long a client may stay quiet before it is considered offline. Clients
    /// heartbeat every 20-45 seconds; three minutes leaves room for browser and
    /// iOS timer throttling without keeping closed apps online for long.
    /// </summary>
    public static readonly TimeSpan OnlineWindow = TimeSpan.FromSeconds(180);

    // Sessions are kept a bit longer than the online window so a client that
    // comes back keeps its identity, but memory stays bounded.
    private static readonly TimeSpan SessionRetention = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan PruneInterval = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan CommandRetention = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Status shown to other users is published in 30 second windows instead of
    /// live. The delay keeps the list stable (a skipped track or a throttled
    /// heartbeat no longer flickers between the song and "Idle") at the cost of
    /// updates landing up to half a minute late.
    /// </summary>
    public static readonly TimeSpan PublishInterval = TimeSpan.FromSeconds(30);

    private const int MaxSessionsPerUser = 12;
    private const int MaxDeviceNameLength = 60;
    private const int MaxClientIdLength = 64;
    private const int MaxRadioNameLength = 200;
    private const int MaxRadioDetailLength = 300;

    private readonly ConcurrentDictionary<string, PresenceSession> sessions = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<Guid, ActiveClient> activeClients = new();
    private readonly ConcurrentDictionary<string, PendingCommand> commands = new(StringComparer.Ordinal);
    private readonly Lock publishGate = new();
    private IReadOnlyList<UserPresence> published = [];
    private DateTimeOffset publishedAt = DateTimeOffset.MinValue;
    private long lastPruneTicks;

    public void Report(
        Guid userId,
        string? clientId,
        Guid? songId,
        bool isPlaying,
        string? radioName = null,
        string? radioDetail = null,
        string? deviceName = null,
        bool canTransfer = false)
    {
        var now = clock.GetUtcNow();
        var normalizedClientId = NormalizeClientId(clientId);
        var key = Key(userId, normalizedClientId);
        sessions.TryGetValue(key, out var previous);
        sessions[key] = new PresenceSession(
            userId,
            normalizedClientId,
            NormalizeDeviceName(deviceName),
            canTransfer,
            songId,
            NormalizeRadioName(radioName),
            NormalizeRadioDetail(radioDetail),
            isPlaying,
            now);

        // Only a client that starts playing becomes the active one; a heartbeat
        // from a client that was already playing must not steal it back.
        if (isPlaying && previous?.IsPlaying != true)
        {
            activeClients[userId] = new ActiveClient(normalizedClientId, now);
        }
        else if (!isPlaying
            && activeClients.TryGetValue(userId, out var active)
            && active.ClientId == normalizedClientId)
        {
            activeClients.TryRemove(userId, out _);
        }

        TrimSessions(userId);
        PruneStale(now);
    }

    /// <summary>
    /// Presence for a single user, aggregated over their live clients. Reads go
    /// through the same 30 second window as the activity list so every screen
    /// shows the same status.
    /// </summary>
    public UserPresence? Get(Guid userId) =>
        Snapshot().FirstOrDefault(entry => entry.UserId == userId);

    /// <summary>Every user that currently has at least one online client.</summary>
    public IReadOnlyList<UserPresence> Snapshot()
    {
        var now = clock.GetUtcNow();
        lock (publishGate)
        {
            if (now - publishedAt < PublishInterval)
            {
                return published;
            }

            PruneStale(now);
            published = sessions.Values
                .Where(session => IsOnline(session, now))
                .GroupBy(session => session.UserId)
                .Select(group => Aggregate(group.Key, group.ToArray(), now))
                .ToArray();
            publishedAt = now;
            return published;
        }
    }

    /// <summary>The online clients of one account, most recently active first.</summary>
    public IReadOnlyList<DeviceSession> GetDevices(Guid userId)
    {
        var now = clock.GetUtcNow();
        PruneStale(now);
        return sessions.Values
            .Where(session => session.UserId == userId && IsOnline(session, now))
            .OrderByDescending(session => session.IsPlaying)
            .ThenByDescending(session => session.LastSeenAt)
            .Select(session => new DeviceSession(
                session.ClientId,
                session.DeviceName,
                session.CanTransfer,
                session.SongId,
                session.RadioName,
                session.RadioDetail,
                session.IsPlaying,
                session.LastSeenAt))
            .ToArray();
    }

    /// <summary>
    /// The client that started playback last. Null when nothing is playing, or
    /// when the remembered client went offline (another playing client is used
    /// as a fallback so a dead session cannot block the account forever).
    /// </summary>
    public string? GetActiveClientId(Guid userId)
    {
        var now = clock.GetUtcNow();
        if (activeClients.TryGetValue(userId, out var active)
            && sessions.TryGetValue(Key(userId, active.ClientId), out var current)
            && current.IsPlaying
            && IsOnline(current, now))
        {
            if (now - active.Since > OnlineWindow)
            {
                // A device playing continuously is still active; only a device that
                // stopped playing or went offline should fall back.
                activeClients[userId] = active with { Since = now };
            }

            return active.ClientId;
        }

        activeClients.TryRemove(userId, out _);
        return sessions.Values
            .Where(session => session.UserId == userId && session.IsPlaying && IsOnline(session, now))
            .OrderByDescending(session => session.LastSeenAt)
            .Select(session => session.ClientId)
            .FirstOrDefault();
    }

    /// <summary>
    /// Drops every live session, active-client marker and queued command for an
    /// account that was deleted, and removes it from the published snapshot so
    /// other listeners stop seeing it immediately.
    /// </summary>
    /// <summary>Drops one client right away, used when a client signs out.</summary>
    public void RemoveClient(Guid userId, string? clientId)
    {
        var normalizedClientId = NormalizeClientId(clientId);
        sessions.TryRemove(Key(userId, normalizedClientId), out _);
        if (activeClients.TryGetValue(userId, out var active)
            && string.Equals(active.ClientId, normalizedClientId, StringComparison.Ordinal))
        {
            activeClients.TryRemove(userId, out _);
        }
    }

    public void Remove(Guid userId)
    {
        var prefix = $"{userId:N}|";
        foreach (var pair in sessions)
        {
            if (pair.Value.UserId == userId)
            {
                sessions.TryRemove(pair.Key, out _);
            }
        }
        activeClients.TryRemove(userId, out _);
        foreach (var pair in commands)
        {
            if (pair.Key.StartsWith(prefix, StringComparison.Ordinal))
            {
                commands.TryRemove(pair.Key, out _);
            }
        }
        lock (publishGate)
        {
            published = published.Where(entry => entry.UserId != userId).ToArray();
        }
    }

    /// <summary>Leaves a one-shot command for a device; the newest one wins.</summary>
    public void QueueCommand(Guid userId, string? clientId, DeviceCommand command)
    {
        commands[Key(userId, NormalizeClientId(clientId))] = new PendingCommand(command, clock.GetUtcNow());
    }

    /// <summary>Returns and clears the command waiting for this device.</summary>
    public DeviceCommand? TakeCommand(Guid userId, string? clientId)
    {
        var now = clock.GetUtcNow();
        foreach (var pair in commands)
        {
            if (now - pair.Value.CreatedAt > CommandRetention)
            {
                commands.TryRemove(pair.Key, out _);
            }
        }

        return commands.TryRemove(Key(userId, NormalizeClientId(clientId)), out var pending)
            ? pending.Command
            : null;
    }

    public static string NormalizeClientId(string? clientId)
    {
        var normalized = clientId?.Trim();
        if (string.IsNullOrEmpty(normalized))
        {
            return "default";
        }

        return normalized.Length > MaxClientIdLength ? normalized[..MaxClientIdLength] : normalized;
    }

    private static string? NormalizeDeviceName(string? deviceName) =>
        NormalizeOptionalText(deviceName, MaxDeviceNameLength);

    private static string? NormalizeRadioName(string? radioName) =>
        NormalizeOptionalText(radioName, MaxRadioNameLength);

    private static string? NormalizeRadioDetail(string? radioDetail) =>
        NormalizeOptionalText(radioDetail, MaxRadioDetailLength);

    private static string? NormalizeOptionalText(string? value, int maxLength)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        return trimmed.Length > maxLength ? trimmed[..maxLength] : trimmed;
    }

    private static UserPresence Aggregate(
        Guid userId,
        IReadOnlyCollection<PresenceSession> online,
        DateTimeOffset now)
    {
        var lastSeenAt = online.Max(session => session.LastSeenAt);

        // Only a client that is actually playing counts as listening. A paused
        // player keeps its loaded track in the UI, but its heartbeat would
        // otherwise publish that song for as long as the tab or tray window stays
        // open, so an account could look like it was listening hours after the
        // last play. Between tracks the 30 second publish window still smooths
        // the gap out.
        var active = online
            .Where(session => session.IsPlaying
                && (session.SongId is not null || session.RadioName is not null))
            .OrderByDescending(session => session.LastSeenAt)
            .FirstOrDefault();

        return new UserPresence(
            userId,
            lastSeenAt,
            active?.SongId,
            active?.RadioName,
            active?.RadioDetail,
            active?.IsPlaying ?? false);
    }

    private static bool IsOnline(PresenceSession session, DateTimeOffset now) =>
        now - session.LastSeenAt <= OnlineWindow;

    private void TrimSessions(Guid userId)
    {
        var mine = sessions
            .Where(pair => pair.Value.UserId == userId)
            .ToArray();
        if (mine.Length <= MaxSessionsPerUser)
        {
            return;
        }

        // Keep memory bounded if a client keeps inventing new ids.
        foreach (var pair in mine
            .OrderBy(pair => pair.Value.LastSeenAt)
            .Take(mine.Length - MaxSessionsPerUser))
        {
            sessions.TryRemove(pair.Key, out _);
        }
    }

    private void PruneStale(DateTimeOffset now)
    {
        var lastPrune = Interlocked.Read(ref lastPruneTicks);
        if (now.UtcTicks - lastPrune < PruneInterval.Ticks)
        {
            return;
        }

        Interlocked.Exchange(ref lastPruneTicks, now.UtcTicks);
        foreach (var pair in sessions)
        {
            if (now - pair.Value.LastSeenAt > SessionRetention)
            {
                sessions.TryRemove(pair.Key, out _);
            }
        }
    }

    private static string Key(Guid userId, string normalizedClientId) =>
        $"{userId:N}|{normalizedClientId}";

    private sealed record PresenceSession(
        Guid UserId,
        string ClientId,
        string? DeviceName,
        bool CanTransfer,
        Guid? SongId,
        string? RadioName,
        string? RadioDetail,
        bool IsPlaying,
        DateTimeOffset LastSeenAt);

    private sealed record ActiveClient(string ClientId, DateTimeOffset Since);

    private sealed record PendingCommand(DeviceCommand Command, DateTimeOffset CreatedAt);
}

/// <summary>Aggregated presence of one user across all of their clients.</summary>
public sealed record UserPresence(
    Guid UserId,
    DateTimeOffset LastSeenAt,
    Guid? SongId,
    string? RadioName,
    string? RadioDetail,
    bool IsPlaying);

/// <summary>One online client of a user, as used by the device menu.</summary>
public sealed record DeviceSession(
    string ClientId,
    string? DeviceName,
    bool CanTransfer,
    Guid? SongId,
    string? RadioName,
    string? RadioDetail,
    bool IsPlaying,
    DateTimeOffset LastSeenAt);
