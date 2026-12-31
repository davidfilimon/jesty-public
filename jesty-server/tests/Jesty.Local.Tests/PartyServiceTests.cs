using Jesty.Music.Api.Contracts;
using Jesty.Music.Api.Services;

namespace Jesty.Local.Tests;

public sealed class PartyServiceTests
{
    [Fact]
    public void HostAndGuestShareTheQueueAndRequests()
    {
        var clock = new TestClock(new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero));
        var parties = new PartyService(clock);
        var hostId = Guid.NewGuid();
        var guestId = Guid.NewGuid();
        var songId = Guid.NewGuid();
        var nextSongId = Guid.NewGuid();

        var created = parties.Create(hostId, "david", hasAvatar: true, "host-client");
        Assert.Equal(hostId, created.HostUserId);
        Assert.Equal("david", created.HostUsername);
        Assert.Single(created.Members);
        Assert.True(created.Members[0].IsHost);
        Assert.Equal(6, created.Code.Length);

        var joined = parties.Join(created.Code.ToLowerInvariant(), guestId, "ana", hasAvatar: false, out var joinError);
        Assert.NotNull(joined);
        Assert.Null(joinError);
        Assert.Equal(2, joined!.Members.Length);
        Assert.Equal(hostId, joined.Members[0].UserId);
        Assert.False(joined.Members[1].IsHost);

        var updated = parties.UpdateState(
            created.Id,
            hostId,
            "host-client",
            new PartyPlaybackUpdate(
                songId,
                [songId, nextSongId],
                0,
                "Evening mix",
                12.5,
                true),
            out var updateError);
        Assert.Null(updateError);
        Assert.NotNull(updated);
        Assert.Equal(songId, updated!.SongId);
        Assert.Equal(new[] { songId, nextSongId }, updated.Queue);
        Assert.Equal("Evening mix", updated.QueueName);
        Assert.True(updated.IsPlaying);

        var otherTab = parties.UpdateState(
            created.Id,
            hostId,
            "another-tab",
            new PartyPlaybackUpdate(nextSongId, null, null, null, null, null),
            out var otherTabError);
        Assert.Null(otherTab);
        Assert.Equal("Only the host can control playback.", otherTabError);

        var refused = parties.UpdateState(
            created.Id,
            guestId,
            "guest-client",
            new PartyPlaybackUpdate(nextSongId, null, null, null, null, null),
            out var refusedError);
        Assert.Null(refused);
        Assert.Equal("Only the host can control playback.", refusedError);

        var requested = parties.RequestSong(
            created.Id,
            guestId,
            nextSongId,
            PartySongModes.Next,
            out var requestError);
        Assert.Null(requestError);
        Assert.NotNull(requested);
        Assert.Single(requested!.Requests);
        Assert.Equal(guestId, requested.Requests[0].RequestedByUserId);
        Assert.Equal("ana", requested.Requests[0].RequestedByUsername);
        Assert.Equal(PartySongModes.Next, requested.Requests[0].Mode);

        var acknowledged = parties.Acknowledge(
            created.Id,
            hostId,
            "host-client",
            requested.Requests[0].Id,
            out var ackError);
        Assert.Null(ackError);
        Assert.Empty(acknowledged!.Requests);

        Assert.True(parties.Leave(created.Id, guestId));
        var hostOnly = parties.Get(created.Id, hostId);
        Assert.Single(hostOnly!.Members);

        Assert.True(parties.Leave(created.Id, hostId));
        Assert.Null(parties.Get(created.Id, hostId));
        Assert.Null(parties.GetCurrent(hostId));
        Assert.Null(parties.Join(created.Code, guestId, "ana", false, out var afterEndError));
        Assert.Equal("That party code is not active.", afterEndError);
    }

    [Fact]
    public void AnyMemberCanAskForATransportChangeAndOnlyTheHostAcknowledgesIt()
    {
        var clock = new TestClock(new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero));
        var parties = new PartyService(clock);
        var hostId = Guid.NewGuid();
        var guestId = Guid.NewGuid();
        var songId = Guid.NewGuid();
        var nextSongId = Guid.NewGuid();

        var created = parties.Create(hostId, "david", hasAvatar: false, "host-client");
        parties.Join(created.Code, guestId, "ana", hasAvatar: false, out _);
        parties.UpdateState(
            created.Id,
            hostId,
            "host-client",
            new PartyPlaybackUpdate(songId, [songId, nextSongId], 0, "Evening mix", 0, true),
            out _);

        var requested = parties.RequestCommand(
            created.Id,
            guestId,
            new PartyCommandInput(PartyCommands.Next, null, null, null, null),
            out var commandError);
        Assert.Null(commandError);
        Assert.Single(requested!.Commands);
        Assert.Equal(guestId, requested.Commands[0].RequestedByUserId);
        Assert.Equal("ana", requested.Commands[0].RequestedByUsername);
        Assert.Equal(PartyCommands.Next, requested.Commands[0].Action);

        // A guest cannot acknowledge its own command; only the host applies it.
        var refused = parties.AcknowledgeCommand(
            created.Id,
            guestId,
            "guest-client",
            requested.Commands[0].Id,
            out var refusedError);
        Assert.Null(refused);
        Assert.Equal("Only the host can apply playback changes.", refusedError);

        var acknowledged = parties.AcknowledgeCommand(
            created.Id,
            hostId,
            "host-client",
            requested.Commands[0].Id,
            out var ackError);
        Assert.Null(ackError);
        Assert.Empty(acknowledged!.Commands);

        // A playSong command carries the song and the queue the guest picked from.
        var play = parties.RequestCommand(
            created.Id,
            guestId,
            new PartyCommandInput(PartyCommands.PlaySong, nextSongId, [nextSongId], 0, 0),
            out var playError);
        Assert.Null(playError);
        Assert.Equal(nextSongId, play!.Commands[0].SongId);
        Assert.Equal(new[] { nextSongId }, play.Commands[0].Queue);

        // Adding a song to the queue goes through the same path, so the host
        // applies it automatically instead of the guest waiting for approval.
        var queueNext = parties.RequestCommand(
            created.Id,
            guestId,
            new PartyCommandInput(PartyCommands.QueueNext, nextSongId, null, null, null),
            out var queueNextError);
        Assert.Null(queueNextError);
        Assert.Equal(PartyCommands.QueueNext, queueNext!.Commands[^1].Action);
        Assert.Equal(nextSongId, queueNext.Commands[^1].SongId);

        var queueEnd = parties.RequestCommand(
            created.Id,
            guestId,
            new PartyCommandInput(PartyCommands.QueueEnd, nextSongId, null, null, null),
            out var queueEndError);
        Assert.Null(queueEndError);
        Assert.Equal(PartyCommands.QueueEnd, queueEnd!.Commands[^1].Action);

        // A guest can reorder the shared queue; the host applies the new position.
        var queueMove = parties.RequestCommand(
            created.Id,
            guestId,
            new PartyCommandInput(PartyCommands.QueueMove, nextSongId, null, 3, null),
            out var queueMoveError);
        Assert.Null(queueMoveError);
        Assert.Equal(PartyCommands.QueueMove, queueMove!.Commands[^1].Action);
        Assert.Equal(nextSongId, queueMove.Commands[^1].SongId);
        Assert.Equal(3, queueMove.Commands[^1].QueueIndex);

        Assert.Null(parties.RequestCommand(
            created.Id,
            guestId,
            new PartyCommandInput(PartyCommands.QueueMove, nextSongId, null, null, null),
            out var missingMovePosition));
        Assert.Equal("Choose a position first.", missingMovePosition);

        Assert.Null(parties.RequestCommand(
            created.Id,
            guestId,
            new PartyCommandInput(PartyCommands.QueueNext, null, null, null, null),
            out var missingSongError));
        Assert.Equal("Choose a song first.", missingSongError);

        Assert.Null(parties.RequestCommand(
            created.Id,
            guestId,
            new PartyCommandInput("bogus", null, null, null, null),
            out var invalidError));
        Assert.Equal("Choose a playback action.", invalidError);
    }

    [Fact]
    public void PositionAdvancesWhilePlayingAndStopsWhenPaused()
    {
        var clock = new TestClock(new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero));
        var parties = new PartyService(clock);
        var hostId = Guid.NewGuid();
        var songId = Guid.NewGuid();
        var party = parties.Create(hostId, "david", hasAvatar: false, "host-client");

        parties.UpdateState(
            party.Id,
            hostId,
            "host-client",
            new PartyPlaybackUpdate(songId, [songId], 0, "Mix", 10, true),
            out _);

        clock.Advance(TimeSpan.FromSeconds(5));
        var playing = parties.GetCurrent(hostId);
        Assert.NotNull(playing);
        Assert.Equal(15, playing!.PositionSeconds, 3);

        parties.UpdateState(
            party.Id,
            hostId,
            "host-client",
            new PartyPlaybackUpdate(songId, [songId], 0, "Mix", 15, false),
            out _);

        clock.Advance(TimeSpan.FromSeconds(5));
        var paused = parties.GetCurrent(hostId);
        Assert.NotNull(paused);
        Assert.Equal(15, paused!.PositionSeconds, 3);
    }

    [Fact]
    public void JoiningNeedsAnActiveCodeAndOnePartyAtATime()
    {
        var parties = new PartyService(new TestClock(DateTimeOffset.UtcNow));
        var firstHost = Guid.NewGuid();
        var secondHost = Guid.NewGuid();
        var guest = Guid.NewGuid();

        var first = parties.Create(firstHost, "david", hasAvatar: false, "first-client");
        var second = parties.Create(secondHost, "mara", hasAvatar: false, "second-client");

        Assert.Null(parties.Join("NOPE", guest, "ana", false, out var unknownError));
        Assert.Equal("That party code is not active.", unknownError);

        Assert.NotNull(parties.Join(first.Code, guest, "ana", false, out _));
        Assert.NotNull(parties.Join(first.Code, guest, "ana", false, out _));
        Assert.Null(parties.Join(second.Code, guest, "ana", false, out var busyError));
        Assert.Equal("Leave your current party before joining another one.", busyError);
    }

    [Fact]
    public void ReportsActiveListenersWhileAGuestIsInAParty()
    {
        var parties = new PartyService(new TestClock(DateTimeOffset.UtcNow));
        var hostId = Guid.NewGuid();
        var guestId = Guid.NewGuid();

        var created = parties.Create(hostId, "david", hasAvatar: false, "host-client");
        Assert.False(parties.HasActiveListeners());

        Assert.NotNull(parties.Join(created.Code, guestId, "ana", hasAvatar: false, out _));
        Assert.True(parties.HasActiveListeners());

        Assert.True(parties.Leave(created.Id, guestId));
        Assert.False(parties.HasActiveListeners());
    }

    [Fact]
    public void StaleGuestsStopBlockingUpdatesAndAreDropped()
    {
        var clock = new TestClock(new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero));
        var parties = new PartyService(clock);
        var hostId = Guid.NewGuid();
        var guestId = Guid.NewGuid();

        var created = parties.Create(hostId, "david", hasAvatar: false, "host-client");
        Assert.NotNull(parties.Join(created.Code, guestId, "ana", hasAvatar: false, out _));
        Assert.True(parties.HasActiveListeners());

        // The host keeps publishing, but the guest disappeared without sending
        // DELETE (the old client bug, a crash or a closed app).
        for (var tick = 0; tick < 91; tick++)
        {
            clock.Advance(TimeSpan.FromSeconds(10));
            Assert.NotNull(parties.UpdateState(
                created.Id,
                hostId,
                "host-client",
                new PartyPlaybackUpdate(null, null, null, null, 10 + tick, true),
                out _));
        }

        Assert.False(parties.HasActiveListeners());
        var hostOnly = parties.Get(created.Id, hostId);
        Assert.NotNull(hostOnly);
        Assert.Single(hostOnly!.Members);
        Assert.Equal(hostId, hostOnly.Members[0].UserId);
    }

    [Fact]
    public void StaleHostEndsThePartyAndFreesItsGuests()
    {
        var clock = new TestClock(new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero));
        var parties = new PartyService(clock);
        var hostId = Guid.NewGuid();
        var guestId = Guid.NewGuid();

        var created = parties.Create(hostId, "david", hasAvatar: false, "host-client");
        Assert.NotNull(parties.Join(created.Code, guestId, "ana", hasAvatar: false, out _));

        // A short sleep or locked phone is within the grace window and keeps the
        // party alive for both the host and the guest.
        clock.Advance(TimeSpan.FromMinutes(10));
        Assert.NotNull(parties.Get(created.Id, guestId));
        Assert.True(parties.HasActiveListeners());

        clock.Advance(TimeSpan.FromMinutes(6));

        Assert.False(parties.HasActiveListeners());
        Assert.Null(parties.Get(created.Id, guestId));
        Assert.Null(parties.GetCurrent(hostId));
        Assert.NotNull(parties.Create(guestId, "ana", hasAvatar: false, "guest-client"));
    }

    [Fact]
    public void RadioDjClipIsPublishedToThePartyAndClearedWhenItEnds()
    {
        var clock = new TestClock(new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero));
        var parties = new PartyService(clock);
        var hostId = Guid.NewGuid();
        var guestId = Guid.NewGuid();
        var outsiderId = Guid.NewGuid();
        var clipId = Guid.NewGuid();

        var created = parties.Create(hostId, "david", hasAvatar: false, "host-client");
        parties.Join(created.Code, guestId, "ana", hasAvatar: false, out _);
        Assert.True(parties.ShareActiveParty(hostId, guestId));
        Assert.False(parties.ShareActiveParty(hostId, outsiderId));

        var playing = parties.UpdateState(
            created.Id,
            hostId,
            "host-client",
            new PartyPlaybackUpdate(
                null, null, null, null, null, null,
                RadioDjActive: true,
                RadioDj: new PartyRadioDjUpdate(clipId, "Good evening!", "Jesty FM", 2.5)),
            out var updateError);
        Assert.Null(updateError);
        Assert.NotNull(playing?.RadioDj);
        Assert.Equal(clipId, playing!.RadioDj!.ClipId);
        Assert.Equal("Good evening!", playing.RadioDj.Script);
        Assert.Equal("Jesty FM", playing.RadioDj.VoiceLabel);

        clock.Advance(TimeSpan.FromSeconds(2));
        var guestView = parties.Get(created.Id, guestId);
        Assert.NotNull(guestView?.RadioDj);
        Assert.Equal(4.5, guestView!.RadioDj!.PositionSeconds, precision: 2);

        var cleared = parties.UpdateState(
            created.Id,
            hostId,
            "host-client",
            new PartyPlaybackUpdate(null, null, null, null, null, null, RadioDjActive: false),
            out _);
        Assert.NotNull(cleared);
        Assert.Null(cleared!.RadioDj);
    }

    [Fact]
    public void HostCanKeepAudioOnTheirOwnDevice()
    {
        var clock = new TestClock(new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero));
        var parties = new PartyService(clock);
        var hostId = Guid.NewGuid();
        var guestId = Guid.NewGuid();

        var created = parties.Create(hostId, "david", hasAvatar: false, "host-client");
        parties.Join(created.Code, guestId, "ana", hasAvatar: false, out _);
        Assert.False(created.HostOnlyAudio);

        var refused = parties.SetHostOnlyAudio(created.Id, guestId, "guest-client", true, out var refusedError);
        Assert.Null(refused);
        Assert.Equal("Only the host can change where the audio plays.", refusedError);
        Assert.False(parties.Get(created.Id, guestId)!.HostOnlyAudio);

        var enabled = parties.SetHostOnlyAudio(created.Id, hostId, "host-client", true, out var enableError);
        Assert.Null(enableError);
        Assert.True(enabled!.HostOnlyAudio);
        Assert.True(parties.Get(created.Id, guestId)!.HostOnlyAudio);

        // A regular playback heartbeat must not overwrite the host's choice.
        var updated = parties.UpdateState(
            created.Id,
            hostId,
            "host-client",
            new PartyPlaybackUpdate(null, null, null, null, 4, true),
            out _);
        Assert.True(updated!.HostOnlyAudio);

        var disabled = parties.SetHostOnlyAudio(created.Id, hostId, "host-client", false, out _);
        Assert.False(disabled!.HostOnlyAudio);
        Assert.False(parties.Get(created.Id, guestId)!.HostOnlyAudio);
    }


    [Fact]
    public void HostSwitchingDeviceTakesOverAStalePartyInsteadOfCreatingAZombie()
    {
        var clock = new TestClock(new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero));
        var parties = new PartyService(clock);
        var hostId = Guid.NewGuid();
        var guestId = Guid.NewGuid();
        var songId = Guid.NewGuid();

        var created = parties.Create(hostId, "david", hasAvatar: false, "laptop-client");
        parties.Join(created.Code, guestId, "ana", hasAvatar: false, out _);

        // The host stopped publishing a while ago; the phone polling as a follower
        // must not renew the host member and keep the party alive.
        clock.Advance(TimeSpan.FromSeconds(20));
        Assert.NotNull(parties.GetCurrent(hostId, "phone-client"));

        // A new device creating a party after the old host went stale takes over
        // the same party, can publish, and can end it.
        var takenOver = parties.Create(hostId, "david", hasAvatar: false, "phone-client");
        Assert.Equal(created.Id, takenOver.Id);
        Assert.Equal("phone-client", takenOver.HostClientId);
        Assert.NotNull(parties.UpdateState(
            created.Id,
            hostId,
            "phone-client",
            new PartyPlaybackUpdate(songId, [songId], 0, null, 0, true),
            out var error));
        Assert.Null(error);
        Assert.True(parties.Leave(created.Id, hostId, "phone-client"));
        Assert.Null(parties.Get(created.Id, guestId, "guest-client"));
    }

    [Fact]
    public void AnotherClientOfTheHostDoesNotEndAnActiveParty()
    {
        var clock = new TestClock(new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero));
        var parties = new PartyService(clock);
        var hostId = Guid.NewGuid();
        var guestId = Guid.NewGuid();

        var created = parties.Create(hostId, "david", hasAvatar: false, "laptop-client");
        parties.Join(created.Code, guestId, "ana", hasAvatar: false, out _);
        clock.Advance(TimeSpan.FromSeconds(2));

        // The phone leaves the party being hosted on the laptop: the laptop stays.
        Assert.True(parties.Leave(created.Id, hostId, "phone-client"));
        var stillLive = parties.Get(created.Id, guestId, "guest-client");
        Assert.NotNull(stillLive);
        Assert.Equal("laptop-client", stillLive!.HostClientId);
    }

    private sealed class TestClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset now = start;

        public override DateTimeOffset GetUtcNow() => now;

        public void Advance(TimeSpan amount) => now += amount;
    }
}
