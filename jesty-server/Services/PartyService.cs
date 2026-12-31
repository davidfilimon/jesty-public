using System.Collections.Concurrent;
using System.Security.Cryptography;
using Jesty.Music.Api.Contracts;

namespace Jesty.Music.Api.Services;

public static class PartySongModes
{
    public const string Next = "next";
    public const string End = "end";

    public static bool IsValid(string? mode) => mode is Next or End;
}

/// <summary>
/// Transport actions a member can ask the host to apply. Keeping them here (and
/// acked by the host) means the shared queue still has one writer, but anybody
/// in the party can skip or choose what plays.
/// </summary>
public static class PartyCommands
{
    public const string Next = "next";
    public const string Previous = "previous";
    public const string Play = "play";
    public const string Pause = "pause";
    public const string Seek = "seek";
    public const string PlaySong = "playSong";
    /// <summary>Puts a song right after the one playing; the host applies it.</summary>
    public const string QueueNext = "queueNext";
    /// <summary>Appends a song to the shared queue; the host applies it.</summary>
    public const string QueueEnd = "queueEnd";
    /// <summary>Moves a queued song to another position; the host applies it.</summary>
    public const string QueueMove = "queueMove";

    public static bool IsValid(string? action) =>
        action is Next or Previous or Play or Pause or Seek or PlaySong or QueueNext or QueueEnd
            or QueueMove;
}

/// <summary>
/// In-memory listening parties. The host owns playback; everyone else follows the
/// state the host publishes. Any member can ask for a song to be played next or
/// added to the queue, or send a transport change such as next, previous, play,
/// pause, seek or picking a song. Only the host's client applies those, so the
/// queue has a single writer and two people cannot overwrite each other.
///
/// Parties are deliberately ephemeral: a server restart ends them.
/// </summary>
public sealed class PartyService(TimeProvider clock)
{
    /// <summary>Shown when a party expired, restarted with the server or was ended.</summary>
    public const string GoneMessage = "That party is no longer active.";

    private const int MaxQueueLength = 500;
    private const int MaxPendingRequests = 50;
    private const int MaxPendingCommands = 30;
    private const int MaxPartyNameLength = 200;
    private const int MaxRadioDjScriptLength = 1000;
    private const int MaxRadioDjVoiceLabelLength = 120;
    private const double MaxRadioDjPositionSeconds = 300;
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromHours(8);
    // Guests poll every half second while a party is open. A guest that stopped
    // polling (the app was closed or crashed, or an old client left without a
    // DELETE) must not keep blocking a server update forever. Keep the same
    // grace window as the host so a laptop sleep or a locked phone does not end
    // the party (or drop the guest) before they come back.
    private static readonly TimeSpan MemberTimeout = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan HostTimeout = TimeSpan.FromMinutes(15);
    // A host that closed the laptop keeps its member row alive; a new device for
    // the same account that starts a party after this grace takes the host role
    // over instead of following a party nobody can control.
    private static readonly TimeSpan HostTakeoverGrace = TimeSpan.FromSeconds(15);
    private const string CodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    // Well-known codes are easier to read out loud without 0/O and 1/I.
    private readonly ConcurrentDictionary<Guid, Party> parties = new();
    private readonly ConcurrentDictionary<string, Guid> codes = new(StringComparer.OrdinalIgnoreCase);
    // Serializes create/join/leave/prune so a party cannot be removed between the
    // lookup and the membership change, and two creates for one user cannot both
    // win. Every path takes this before a party's own gate, never the other way.
    private readonly object _membershipGate = new();

    public PartyState Create(Guid userId, string username, bool hasAvatar, string clientId)
    {
        lock (_membershipGate)
        {
            Prune();
            var now = clock.GetUtcNow();

            // Creating twice from an old tab should return the same party instead of
            // leaving the first one unreachable.
            var existing = FindForUser(userId);
            if (existing is not null)
            {
                lock (existing.Gate)
                {
                    if (existing.Members.TryGetValue(userId, out var existingMember))
                    {
                        // The same account coming from a new client while the old
                        // host stopped publishing takes the host role over, so the
                        // party can be controlled or ended from this device.
                        if (existing.HostUserId == userId
                            && !string.Equals(existing.HostClientId, clientId, StringComparison.Ordinal)
                            && now - existingMember.LastSeenAt > HostTakeoverGrace)
                        {
                            existing.HostClientId = clientId;
                        }
                        existingMember.LastSeenAt = now;
                    }

                    return SnapshotLocked(existing);
                }
            }

            var party = new Party(Guid.NewGuid(), NewCode(), userId, username, clientId, now);
            party.Members[userId] = new Member(userId, username, true, hasAvatar, now);
            parties[party.Id] = party;
            codes[party.Code] = party.Id;
            return SnapshotLocked(party);
        }
    }

    public PartyState? Join(
        string code,
        Guid userId,
        string username,
        bool hasAvatar,
        out string? error)
    {
        lock (_membershipGate)
        {
            error = null;
            Prune();

            var normalized = NormalizeCode(code);
            if (normalized.Length == 0)
            {
                error = "Enter a party code.";
                return null;
            }

            var current = FindForUser(userId);
            if (current is not null)
            {
                if (string.Equals(current.Code, normalized, StringComparison.OrdinalIgnoreCase))
                {
                    lock (current.Gate)
                    {
                        if (current.Ended)
                        {
                            error = GoneMessage;
                            return null;
                        }

                        if (current.Members.TryGetValue(userId, out var currentMember))
                        {
                            currentMember.LastSeenAt = clock.GetUtcNow();
                        }

                        return SnapshotLocked(current);
                    }
                }

                error = "Leave your current party before joining another one.";
                return null;
            }

            if (!codes.TryGetValue(normalized, out var partyId)
                || !parties.TryGetValue(partyId, out var party))
            {
                error = "That party code is not active.";
                return null;
            }

            lock (party.Gate)
            {
                if (party.Ended)
                {
                    error = GoneMessage;
                    return null;
                }

                var now = clock.GetUtcNow();
                if (party.Members.TryGetValue(userId, out var member))
                {
                    member.LastSeenAt = now;
                }
                else
                {
                    party.Members[userId] = new Member(
                        userId,
                        username,
                        false,
                        hasAvatar,
                        now);
                    party.UpdatedAt = now;
                }

                return SnapshotLocked(party);
            }
        }
    }

    /// <summary>
    /// Drops an account from every live party without touching the database.
    /// Removing the host ends the party for everyone, matching a host leaving.
    /// </summary>
    public void RemoveUser(Guid userId)
    {
        lock (_membershipGate)
        {
            Prune();
            foreach (var party in parties.Values.ToArray())
            {
                var ended = false;
                lock (party.Gate)
                {
                    if (party.Ended)
                    {
                        continue;
                    }

                    if (party.HostUserId == userId)
                    {
                        party.Members.Remove(userId);
                        party.Ended = true;
                        ended = true;
                    }
                    else if (party.Members.Remove(userId))
                    {
                        party.UpdatedAt = clock.GetUtcNow();
                    }
                }

                if (ended)
                {
                    parties.TryRemove(party.Id, out _);
                    codes.TryRemove(party.Code, out _);
                }
            }
        }
    }

    public PartyState? GetCurrent(Guid userId, string? clientId = null)
    {
        lock (_membershipGate)
        {
            Prune();
            var party = FindForUser(userId);
            if (party is null)
            {
                return null;
            }

            lock (party.Gate)
            {
                if (party.Ended)
                {
                    return null;
                }

                if (party.Members.TryGetValue(userId, out var member)
                    && ShouldTouchMember(party, userId, clientId))
                {
                    member.LastSeenAt = clock.GetUtcNow();
                }

                return SnapshotLocked(party);
            }
        }
    }

    // Another device of the host account must not keep the host member alive:
    // otherwise a closed laptop's party never times out and cannot be controlled.
    private static bool ShouldTouchMember(Party party, Guid userId, string? clientId)
    {
        if (clientId is null || party.HostUserId != userId)
        {
            return true;
        }

        return string.Equals(party.HostClientId, clientId, StringComparison.Ordinal);
    }

    /// <summary>
    /// True when a live party has at least one listener besides its host. An
    /// update restarts the server, and parties are in-memory, so it would drop
    /// everyone listening.
    /// </summary>
    public bool HasActiveListeners()
    {
        lock (_membershipGate)
        {
            Prune();
            foreach (var party in parties.Values)
            {
                lock (party.Gate)
                {
                    if (!party.Ended && party.Members.Values.Any(member => !member.IsHost))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    public PartyState? Get(Guid partyId, Guid userId, string? clientId = null)
    {
        lock (_membershipGate)
        {
            Prune();
            if (!parties.TryGetValue(partyId, out var party))
            {
                return null;
            }

            lock (party.Gate)
            {
                if (party.Ended
                    || !party.Members.TryGetValue(userId, out var member))
                {
                    return null;
                }

                if (ShouldTouchMember(party, userId, clientId))
                {
                    member.LastSeenAt = clock.GetUtcNow();
                }
                return SnapshotLocked(party);
            }
        }
    }

    public bool Leave(Guid partyId, Guid userId, string? clientId = null)
    {
        lock (_membershipGate)
        {
            if (!parties.TryGetValue(partyId, out var party))
            {
                return false;
            }

            var host = false;
            lock (party.Gate)
            {
                if (party.Ended || !party.Members.ContainsKey(userId))
                {
                    return false;
                }

                // Same account from another client: if the real host is still
                // publishing, this is only the follower leaving and the party must
                // survive. If the host went stale, the new device may end it.
                if (party.HostUserId == userId
                    && clientId is not null
                    && !string.Equals(party.HostClientId, clientId, StringComparison.Ordinal)
                    && party.Members.TryGetValue(userId, out var hostMember)
                    && clock.GetUtcNow() - hostMember.LastSeenAt <= HostTakeoverGrace)
                {
                    return true;
                }

                if (!party.Members.Remove(userId))
                {
                    return false;
                }

                host = party.HostUserId == userId;
                party.UpdatedAt = clock.GetUtcNow();
                if (host)
                {
                    // A stale reference must not be able to mutate the party after it
                    // has been removed from the maps.
                    party.Ended = true;
                }
            }

            if (host)
            {
                // Ending the party is immediate for everyone; their next poll gets 404.
                parties.TryRemove(partyId, out _);
                codes.TryRemove(party.Code, out _);
            }

            return true;
        }
    }

    public PartyState? UpdateState(
        Guid partyId,
        Guid userId,
        string clientId,
        PartyPlaybackUpdate update,
        out string? error)
    {
        error = null;
        if (!parties.TryGetValue(partyId, out var party))
        {
            error = GoneMessage;
            return null;
        }

        lock (party.Gate)
        {
            if (party.Ended)
            {
                error = GoneMessage;
                return null;
            }

            if (party.HostUserId != userId
                || !string.Equals(party.HostClientId, clientId, StringComparison.Ordinal))
            {
                error = "Only the host can control playback.";
                return null;
            }

            var now = clock.GetUtcNow();
            if (party.Members.TryGetValue(userId, out var hostMember))
            {
                hostMember.LastSeenAt = now;
            }

            if (party.SongId != update.SongId)
            {
                party.SongId = update.SongId;
                party.Revision++;
            }

            if (update.Queue is not null)
            {
                var (queue, windowIndex) = WindowQueue(
                    update.Queue,
                    update.QueueIndex ?? party.QueueIndex);
                if (!queue.SequenceEqual(party.Queue))
                {
                    party.Queue = queue;
                    party.Revision++;
                }

                party.QueueIndex = queue.Length == 0
                    ? 0
                    : Math.Clamp(windowIndex, 0, queue.Length - 1);
            }
            else
            {
                var index = update.QueueIndex ?? party.QueueIndex;
                party.QueueIndex = party.Queue.Length == 0
                    ? 0
                    : Math.Clamp(index, 0, party.Queue.Length - 1);
            }

            if (update.QueueName is not null)
            {
                var name = update.QueueName.Trim();
                party.QueueName = name.Length == 0
                    ? null
                    : name.Length > MaxPartyNameLength ? name[..MaxPartyNameLength] : name;
            }

            if (update.PositionSeconds is { } position && double.IsFinite(position))
            {
                party.PositionSeconds = Math.Clamp(position, 0, 86_400);
            }

            if (update.IsPlaying is { } isPlaying)
            {
                party.IsPlaying = isPlaying;
            }

            if (update.RadioDjActive == false)
            {
                if (party.RadioDj is not null)
                {
                    party.RadioDj = null;
                    party.Revision++;
                }
            }
            else if (update.RadioDjActive == true
                && update.RadioDj is { } radio
                && radio.ClipId != Guid.Empty)
            {
                var script = (radio.Script ?? string.Empty).Trim();
                if (script.Length > MaxRadioDjScriptLength)
                {
                    script = script[..MaxRadioDjScriptLength];
                }

                var voiceLabel = (radio.VoiceLabel ?? string.Empty).Trim();
                if (voiceLabel.Length > MaxRadioDjVoiceLabelLength)
                {
                    voiceLabel = voiceLabel[..MaxRadioDjVoiceLabelLength];
                }

                var radioPosition = double.IsFinite(radio.PositionSeconds)
                    ? Math.Clamp(radio.PositionSeconds, 0, MaxRadioDjPositionSeconds)
                    : 0;
                party.RadioDj = new RadioDjState(
                    radio.ClipId,
                    script,
                    voiceLabel,
                    radioPosition,
                    now);
                party.Revision++;
            }

            // PublishedAt is when this position was true; readers add the elapsed
            // time so a guest joining mid-song starts in the right place.
            party.PublishedAt = now;
            party.UpdatedAt = now;
            return SnapshotLocked(party);
        }
    }

    /// <summary>
    /// Lets the host keep the sound on their own device (for example a speaker
    /// connected to it) while everyone else keeps controlling the shared queue.
    /// </summary>
    public PartyState? SetHostOnlyAudio(
        Guid partyId,
        Guid userId,
        string clientId,
        bool enabled,
        out string? error)
    {
        error = null;
        if (!parties.TryGetValue(partyId, out var party))
        {
            error = GoneMessage;
            return null;
        }

        lock (party.Gate)
        {
            if (party.Ended)
            {
                error = GoneMessage;
                return null;
            }

            if (party.HostUserId != userId
                || !string.Equals(party.HostClientId, clientId, StringComparison.Ordinal))
            {
                error = "Only the host can change where the audio plays.";
                return null;
            }

            var now = clock.GetUtcNow();
            if (party.Members.TryGetValue(userId, out var hostMember))
            {
                hostMember.LastSeenAt = now;
            }

            if (party.HostOnlyAudio != enabled)
            {
                party.HostOnlyAudio = enabled;
                party.Revision++;
            }

            party.UpdatedAt = now;
            return SnapshotLocked(party);
        }
    }

    public PartyState? RequestSong(
        Guid partyId,
        Guid userId,
        Guid songId,
        string mode,
        out string? error)
    {
        error = null;
        if (!parties.TryGetValue(partyId, out var party))
        {
            error = GoneMessage;
            return null;
        }

        if (songId == Guid.Empty)
        {
            error = "Choose a song first.";
            return null;
        }

        if (!PartySongModes.IsValid(mode))
        {
            error = "Choose play next or add to the queue.";
            return null;
        }

        lock (party.Gate)
        {
            if (party.Ended)
            {
                error = GoneMessage;
                return null;
            }

            if (!party.Members.TryGetValue(userId, out var member))
            {
                error = "You are not in this party.";
                return null;
            }

            member.LastSeenAt = clock.GetUtcNow();
            if (party.Requests.Count >= MaxPendingRequests)
            {
                party.Requests.RemoveAt(0);
            }

            party.Requests.Add(new Request(
                Guid.NewGuid(),
                songId,
                mode,
                userId,
                member.Username,
                clock.GetUtcNow()));
            party.UpdatedAt = clock.GetUtcNow();
            return SnapshotLocked(party);
        }
    }

    public PartyState? Acknowledge(
        Guid partyId,
        Guid userId,
        string clientId,
        Guid requestId,
        out string? error)
    {
        error = null;
        if (!parties.TryGetValue(partyId, out var party))
        {
            error = GoneMessage;
            return null;
        }

        lock (party.Gate)
        {
            if (party.Ended)
            {
                error = GoneMessage;
                return null;
            }

            if (party.HostUserId != userId
                || !string.Equals(party.HostClientId, clientId, StringComparison.Ordinal))
            {
                error = "Only the host can apply requests.";
                return null;
            }

            if (party.Members.TryGetValue(userId, out var hostMember))
            {
                hostMember.LastSeenAt = clock.GetUtcNow();
            }

            party.Requests.RemoveAll(request => request.Id == requestId);
            party.UpdatedAt = clock.GetUtcNow();
            return SnapshotLocked(party);
        }
    }

    public PartyState? RequestCommand(
        Guid partyId,
        Guid userId,
        PartyCommandInput input,
        out string? error)
    {
        error = null;
        if (!parties.TryGetValue(partyId, out var party))
        {
            error = GoneMessage;
            return null;
        }

        var action = (input.Action ?? string.Empty).Trim();
        if (!PartyCommands.IsValid(action))
        {
            error = "Choose a playback action.";
            return null;
        }

        if (action == PartyCommands.PlaySong && (input.SongId is null || input.SongId == Guid.Empty))
        {
            error = "Choose a song first.";
            return null;
        }

        if (action is PartyCommands.QueueNext or PartyCommands.QueueEnd
            && (input.SongId is null || input.SongId == Guid.Empty))
        {
            error = "Choose a song first.";
            return null;
        }

        if (action == PartyCommands.QueueMove)
        {
            if (input.SongId is null || input.SongId == Guid.Empty)
            {
                error = "Choose a song first.";
                return null;
            }

            if (input.QueueIndex is null or < 0)
            {
                error = "Choose a position first.";
                return null;
            }
        }

        if (action == PartyCommands.Seek
            && (input.PositionSeconds is null || !double.IsFinite(input.PositionSeconds.Value)))
        {
            error = "Choose a position first.";
            return null;
        }

        lock (party.Gate)
        {
            if (party.Ended)
            {
                error = GoneMessage;
                return null;
            }

            if (!party.Members.TryGetValue(userId, out var member))
            {
                error = "You are not in this party.";
                return null;
            }

            member.LastSeenAt = clock.GetUtcNow();
            if (party.Commands.Count >= MaxPendingCommands)
            {
                party.Commands.RemoveAt(0);
            }

            Guid[]? queue = null;
            var queueIndex = input.QueueIndex;
            if (input.Queue is not null)
            {
                var window = WindowQueue(input.Queue, input.QueueIndex ?? 0);
                queue = window.Queue;
                queueIndex = window.Index;
            }
            party.Commands.Add(new Command(
                Guid.NewGuid(),
                action,
                input.SongId,
                queue,
                queueIndex,
                input.PositionSeconds,
                userId,
                member.Username,
                clock.GetUtcNow()));
            party.UpdatedAt = clock.GetUtcNow();
            return SnapshotLocked(party);
        }
    }

    /// <summary>
    /// Caps a shared queue without losing the song that is playing. A plain
    /// truncation kept the first 500 entries and left queueIndex pointing past
    /// the end, so guests followed the wrong track; this keeps a window centered
    /// on the current index and returns the index inside that window.
    /// </summary>
    private static (Guid[] Queue, int Index) WindowQueue(
        IReadOnlyList<Guid> source,
        int desiredIndex)
    {
        var filtered = source.Where(songId => songId != Guid.Empty).ToArray();
        if (filtered.Length == 0)
        {
            return (filtered, 0);
        }

        if (filtered.Length <= MaxQueueLength)
        {
            return (filtered, Math.Clamp(desiredIndex, 0, filtered.Length - 1));
        }

        var current = Math.Clamp(desiredIndex, 0, filtered.Length - 1);
        var start = Math.Clamp(
            current - MaxQueueLength / 2,
            0,
            filtered.Length - MaxQueueLength);
        var window = new Guid[MaxQueueLength];
        Array.Copy(filtered, start, window, 0, MaxQueueLength);
        return (window, current - start);
    }

    public PartyState? AcknowledgeCommand(
        Guid partyId,
        Guid userId,
        string clientId,
        Guid commandId,
        out string? error)
    {
        error = null;
        if (!parties.TryGetValue(partyId, out var party))
        {
            error = GoneMessage;
            return null;
        }

        lock (party.Gate)
        {
            if (party.Ended)
            {
                error = GoneMessage;
                return null;
            }

            if (party.HostUserId != userId
                || !string.Equals(party.HostClientId, clientId, StringComparison.Ordinal))
            {
                error = "Only the host can apply playback changes.";
                return null;
            }

            if (party.Members.TryGetValue(userId, out var hostMember))
            {
                hostMember.LastSeenAt = clock.GetUtcNow();
            }

            party.Commands.RemoveAll(command => command.Id == commandId);
            party.UpdatedAt = clock.GetUtcNow();
            return SnapshotLocked(party);
        }
    }

    private Party? FindForUser(Guid userId)
    {
        foreach (var party in parties.Values)
        {
            lock (party.Gate)
            {
                if (!party.Ended && party.Members.ContainsKey(userId))
                {
                    return party;
                }
            }
        }

        return null;
    }

    private void Prune()
    {
        lock (_membershipGate)
        {
            var now = clock.GetUtcNow();
            foreach (var party in parties.Values)
            {
                bool stale;
                lock (party.Gate)
                {
                    foreach (var member in party.Members.Values
                        .Where(member => !member.IsHost
                            && now - member.LastSeenAt > MemberTimeout)
                        .ToArray())
                    {
                        party.Members.Remove(member.UserId);
                    }

                    var hostStale = !party.Members.TryGetValue(party.HostUserId, out var host)
                        || now - host.LastSeenAt > HostTimeout;
                    stale = hostStale || now - party.UpdatedAt > IdleTimeout;
                    if (stale)
                    {
                        party.Ended = true;
                    }
                }

                if (stale && parties.TryRemove(party.Id, out _))
                {
                    codes.TryRemove(party.Code, out _);
                }
            }
        }
    }

    private PartyState SnapshotLocked(Party party)
    {
        var now = clock.GetUtcNow();
        var position = party.PositionSeconds;
        if (party.IsPlaying)
        {
            position += Math.Max(0, (now - party.PublishedAt).TotalSeconds);
        }

        var radioDj = party.RadioDj is { } radio
            ? new PartyRadioDjInfo(
                radio.ClipId,
                radio.Script,
                radio.VoiceLabel,
                Math.Clamp(
                    radio.PositionSeconds + Math.Max(0, (now - radio.PublishedAt).TotalSeconds),
                    0,
                    MaxRadioDjPositionSeconds))
            : null;

        return new PartyState(
            party.Id,
            party.Code,
            party.HostUserId,
            party.HostUsername,
            party.HostClientId,
            party.Members.Values
                .OrderByDescending(member => member.IsHost)
                .ThenBy(member => member.JoinedAt)
                .Select(member => new PartyMemberInfo(
                    member.UserId,
                    member.Username,
                    member.IsHost,
                    member.HasAvatar,
                    member.JoinedAt))
                .ToArray(),
            party.SongId,
            party.Queue,
            party.QueueIndex,
            party.QueueName,
            Math.Clamp(position, 0, 86_400),
            party.IsPlaying,
            party.Requests
                .OrderBy(request => request.CreatedAt)
                .Select(request => new PartyRequestInfo(
                    request.Id,
                    request.SongId,
                    request.Mode,
                    request.RequestedByUserId,
                    request.RequestedByUsername,
                    request.CreatedAt))
                .ToArray(),
            party.UpdatedAt,
            party.Commands
                .OrderBy(command => command.CreatedAt)
                .Select(command => new PartyCommandInfo(
                    command.Id,
                    command.Action,
                    command.SongId,
                    command.Queue,
                    command.QueueIndex,
                    command.PositionSeconds,
                    command.RequestedByUserId,
                    command.RequestedByUsername,
                    command.CreatedAt))
                .ToArray(),
            radioDj,
            party.HostOnlyAudio);
    }

    /// <summary>
    /// A Radio DJ clip belongs to the listener who generated it, but members of
    /// that listener's active party may fetch it so everyone hears the host.
    /// </summary>
    public bool ShareActiveParty(Guid firstUserId, Guid secondUserId)
    {
        if (firstUserId == secondUserId)
        {
            return true;
        }

        foreach (var party in parties.Values)
        {
            lock (party.Gate)
            {
                if (!party.Ended
                    && party.Members.ContainsKey(firstUserId)
                    && party.Members.ContainsKey(secondUserId))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private string NewCode()
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            var characters = new char[6];
            for (var index = 0; index < characters.Length; index++)
            {
                characters[index] = CodeAlphabet[RandomNumberGenerator.GetInt32(CodeAlphabet.Length)];
            }

            var code = new string(characters);
            if (!codes.ContainsKey(code))
            {
                return code;
            }
        }

        // Practically unreachable; a longer fallback still fits the join input.
        return Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
    }

    private static string NormalizeCode(string? code) =>
        new string((code ?? string.Empty)
            .Trim()
            .ToUpperInvariant()
            .Where(character => char.IsLetterOrDigit(character))
            .ToArray());

    private sealed class Party(
        Guid id,
        string code,
        Guid hostUserId,
        string hostUsername,
        string hostClientId,
        DateTimeOffset createdAt)
    {
        public object Gate { get; } = new();
        public Guid Id { get; } = id;
        public string Code { get; } = code;
        public Guid HostUserId { get; } = hostUserId;
        public string HostUsername { get; } = hostUsername;
        public string HostClientId { get; set; } = hostClientId;
        public DateTimeOffset CreatedAt { get; } = createdAt;
        public Dictionary<Guid, Member> Members { get; } = new();
        public List<Request> Requests { get; } = new();
        public List<Command> Commands { get; } = new();
        public Guid? SongId { get; set; }
        public Guid[] Queue { get; set; } = [];
        public int QueueIndex { get; set; }
        public string? QueueName { get; set; }
        public double PositionSeconds { get; set; }
        public bool IsPlaying { get; set; }
        public bool HostOnlyAudio { get; set; }
        public RadioDjState? RadioDj { get; set; }
        public DateTimeOffset PublishedAt { get; set; } = createdAt;
        public DateTimeOffset UpdatedAt { get; set; } = createdAt;
        public long Revision { get; set; }
        /// <summary>Set under the gate before the party leaves the maps.</summary>
        public bool Ended { get; set; }
    }

    private sealed class Member(
        Guid userId,
        string username,
        bool isHost,
        bool hasAvatar,
        DateTimeOffset joinedAt)
    {
        public Guid UserId { get; } = userId;
        public string Username { get; } = username;
        public bool IsHost { get; } = isHost;
        public bool HasAvatar { get; } = hasAvatar;
        public DateTimeOffset JoinedAt { get; } = joinedAt;
        public DateTimeOffset LastSeenAt { get; set; } = joinedAt;
    }

    private sealed record RadioDjState(
        Guid ClipId,
        string Script,
        string VoiceLabel,
        double PositionSeconds,
        DateTimeOffset PublishedAt);

    private sealed record Request(
        Guid Id,
        Guid SongId,
        string Mode,
        Guid RequestedByUserId,
        string RequestedByUsername,
        DateTimeOffset CreatedAt);

    private sealed record Command(
        Guid Id,
        string Action,
        Guid? SongId,
        Guid[]? Queue,
        int? QueueIndex,
        double? PositionSeconds,
        Guid RequestedByUserId,
        string RequestedByUsername,
        DateTimeOffset CreatedAt);
}
