using Jesty.Music.Api.Contracts;
using Jesty.Music.Api.Services;

namespace Jesty.Local.Tests;

public sealed class PresenceTrackerTests
{
    [Fact]
    public void Snapshot_PrefersTheClientThatIsPlaying()
    {
        var clock = new ManualClock();
        var tracker = new PresenceTracker(clock);
        var user = Guid.NewGuid();
        var pausedSong = Guid.NewGuid();
        var playingSong = Guid.NewGuid();

        tracker.Report(user, "desktop", pausedSong, isPlaying: false);
        tracker.Report(user, "phone", playingSong, isPlaying: true);

        var presence = Assert.Single(tracker.Snapshot());
        Assert.Equal(playingSong, presence.SongId);
        Assert.True(presence.IsPlaying);
    }

    [Fact]
    public void Snapshot_IgnoresClientsThatAreIdle()
    {
        var clock = new ManualClock();
        var tracker = new PresenceTracker(clock);
        var user = Guid.NewGuid();
        var song = Guid.NewGuid();

        tracker.Report(user, "desktop", song, isPlaying: true);
        tracker.Report(user, "browser", null, isPlaying: false);

        var presence = Assert.Single(tracker.Snapshot());
        Assert.Equal(song, presence.SongId);
    }

    [Fact]
    public void Snapshot_ShowsIdleWhileTheOnlyClientIsPaused()
    {
        var clock = new ManualClock();
        var tracker = new PresenceTracker(clock);
        var user = Guid.NewGuid();

        tracker.Report(user, "desktop", Guid.NewGuid(), isPlaying: false);

        var presence = Assert.Single(tracker.Snapshot());
        Assert.Null(presence.SongId);
        Assert.False(presence.IsPlaying);
    }

    [Fact]
    public void Snapshot_ShowsRightAwayForTheFirstReader()
    {
        var clock = new ManualClock();
        var tracker = new PresenceTracker(clock);
        var user = Guid.NewGuid();
        var song = Guid.NewGuid();

        tracker.Report(user, "desktop", song, isPlaying: true);

        Assert.Equal(song, Assert.Single(tracker.Snapshot()).SongId);
    }

    [Fact]
    public void Remove_DropsTheUserFromThePublishedSnapshotImmediately()
    {
        var clock = new ManualClock();
        var tracker = new PresenceTracker(clock);
        var deleted = Guid.NewGuid();
        var other = Guid.NewGuid();

        tracker.Report(deleted, "phone", null, isPlaying: true);
        tracker.Report(other, "desktop", null, isPlaying: true);
        Assert.Equal(2, tracker.Snapshot().Count);

        tracker.Remove(deleted);

        Assert.Equal(other, Assert.Single(tracker.Snapshot()).UserId);
        Assert.Empty(tracker.GetDevices(deleted));
    }

    [Fact]
    public void Snapshot_HoldsThePublishedStatusForThirtySeconds()
    {
        var clock = new ManualClock();
        var tracker = new PresenceTracker(clock);
        var user = Guid.NewGuid();
        var song = Guid.NewGuid();

        tracker.Report(user, "desktop", song, isPlaying: true);
        Assert.Equal(song, Assert.Single(tracker.Snapshot()).SongId);

        tracker.Report(user, "desktop", null, isPlaying: false);
        Assert.Equal(song, Assert.Single(tracker.Snapshot()).SongId);

        clock.Advance(PresenceTracker.PublishInterval + TimeSpan.FromSeconds(1));
        Assert.Null(Assert.Single(tracker.Snapshot()).SongId);
    }

    [Fact]
    public void Snapshot_DropsUsersThatStoppedHeartbeating()
    {
        var clock = new ManualClock();
        var tracker = new PresenceTracker(clock);
        var user = Guid.NewGuid();

        tracker.Report(user, "desktop", Guid.NewGuid(), isPlaying: true);
        Assert.Single(tracker.Snapshot());

        clock.Advance(PresenceTracker.OnlineWindow + PresenceTracker.PublishInterval + TimeSpan.FromSeconds(1));
        Assert.Empty(tracker.Snapshot());
    }

    [Fact]
    public void Snapshot_KeepsUsersOnlinedByASecondDevice()
    {
        var clock = new ManualClock();
        var tracker = new PresenceTracker(clock);
        var user = Guid.NewGuid();

        tracker.Report(user, "desktop", Guid.NewGuid(), isPlaying: true);
        Assert.Single(tracker.Snapshot());

        // Only the phone keeps heartbeating; no song on it.
        clock.Advance(TimeSpan.FromSeconds(100));
        tracker.Report(user, "phone", null, isPlaying: false);
        clock.Advance(TimeSpan.FromSeconds(100));

        var presence = Assert.Single(tracker.Snapshot());
        Assert.Null(presence.SongId);
    }

    [Fact]
    public void Snapshot_ReportsARadioStationWhenThereIsNoSong()
    {
        var clock = new ManualClock();
        var tracker = new PresenceTracker(clock);
        var user = Guid.NewGuid();

        tracker.Report(
            user,
            "desktop",
            null,
            isPlaying: true,
            radioName: "RTL",
            radioDetail: "France · généraliste");

        var presence = Assert.Single(tracker.Snapshot());
        Assert.Null(presence.SongId);
        Assert.Equal("RTL", presence.RadioName);
        Assert.Equal("France · généraliste", presence.RadioDetail);
        Assert.True(presence.IsPlaying);
    }

    [Fact]
    public void Snapshot_PrefersPlayingRadioOverAPausedSong()
    {
        var clock = new ManualClock();
        var tracker = new PresenceTracker(clock);
        var user = Guid.NewGuid();

        tracker.Report(user, "desktop", Guid.NewGuid(), isPlaying: false);
        tracker.Report(user, "phone", null, isPlaying: true, radioName: "RTL");

        var presence = Assert.Single(tracker.Snapshot());
        Assert.Null(presence.SongId);
        Assert.Equal("RTL", presence.RadioName);
    }

    [Fact]
    public void Devices_ListsEachOnlineClientWithItsNameAndCapabilities()
    {
        var clock = new ManualClock();
        var tracker = new PresenceTracker(clock);
        var user = Guid.NewGuid();
        var song = Guid.NewGuid();

        tracker.Report(user, "desktop", song, isPlaying: true, deviceName: "Jesty for Windows", canTransfer: true);
        tracker.Report(user, "phone", null, isPlaying: false, deviceName: "iPhone");

        var devices = tracker.GetDevices(user);
        Assert.Equal(2, devices.Count);
        var desktop = Assert.Single(devices, device => device.ClientId == "desktop");
        Assert.Equal("Jesty for Windows", desktop.DeviceName);
        Assert.True(desktop.IsPlaying);
        Assert.True(desktop.CanTransfer);
        Assert.Equal(song, desktop.SongId);
        Assert.False(Assert.Single(devices, device => device.ClientId == "phone").CanTransfer);
    }

    [Fact]
    public void ActiveClientIsTheOneThatStartedPlayingLast()
    {
        var clock = new ManualClock();
        var tracker = new PresenceTracker(clock);
        var user = Guid.NewGuid();

        tracker.Report(user, "desktop", Guid.NewGuid(), isPlaying: true);
        Assert.Equal("desktop", tracker.GetActiveClientId(user));

        clock.Advance(TimeSpan.FromSeconds(20));
        tracker.Report(user, "phone", Guid.NewGuid(), isPlaying: true);
        Assert.Equal("phone", tracker.GetActiveClientId(user));

        // A later heartbeat from the desktop must not take the active role back.
        clock.Advance(TimeSpan.FromSeconds(20));
        tracker.Report(user, "desktop", Guid.NewGuid(), isPlaying: true);
        Assert.Equal("phone", tracker.GetActiveClientId(user));
    }

    [Fact]
    public void CommandsAreDeliveredOnceAndOnlyToTheirDevice()
    {
        var clock = new ManualClock();
        var tracker = new PresenceTracker(clock);
        var user = Guid.NewGuid();
        var song = Guid.NewGuid();

        tracker.QueueCommand(user, "phone", new DeviceCommand("play", song, 42.5));

        var command = tracker.TakeCommand(user, "phone");
        Assert.NotNull(command);
        Assert.Equal("play", command!.Type);
        Assert.Equal(song, command.SongId);
        Assert.Equal(42.5, command.PositionSeconds);
        Assert.Null(tracker.TakeCommand(user, "phone"));
        Assert.Null(tracker.TakeCommand(user, "desktop"));
    }

    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => now;

        public void Advance(TimeSpan amount) => now += amount;
    }
}
