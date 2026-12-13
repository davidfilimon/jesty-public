using Jesty.Music.Api.Contracts;
using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Infrastructure;
using Jesty.Music.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace Jesty.Local.Tests;

public sealed class PlaylistSharingTests
{
    [Fact]
    public async Task Private_playlists_are_hidden_from_other_viewers()
    {
        await using var database = CreateDatabase();
        var ownerId = Guid.NewGuid();
        var viewerId = Guid.NewGuid();
        await SeedUsersAsync(database, ("david", ownerId), ("ana", viewerId));

        var library = new UserLibraryService(database);
        var publicPlaylist = await library.CreatePlaylistAsync(
            ownerId,
            new CreatePlaylistRequest("Public"));
        var privatePlaylist = await library.CreatePlaylistAsync(
            ownerId,
            new CreatePlaylistRequest("Private", IsPublic: false));

        Assert.True(publicPlaylist.IsPublic);
        Assert.False(privatePlaylist.IsPublic);

        var profiles = new UserProfileService(database, new PresenceTracker(TimeProvider.System));

        var asViewer = await profiles.GetAsync(ownerId, default, viewerId);
        Assert.NotNull(asViewer);
        Assert.Contains(asViewer!.Playlists, playlist => playlist.Id == publicPlaylist.Id);
        Assert.DoesNotContain(asViewer.Playlists, playlist => playlist.Id == privatePlaylist.Id);

        var asOwner = await profiles.GetAsync(ownerId, default, ownerId);
        Assert.NotNull(asOwner);
        Assert.Contains(asOwner!.Playlists, playlist => playlist.Id == privatePlaylist.Id);

        // The read-only owner playlist route used by another profile also respects
        // visibility.
        Assert.NotNull(await library.GetPlaylistForOwnerAsync(ownerId, publicPlaylist.Id));
        Assert.Null(await library.GetPlaylistForOwnerAsync(ownerId, privatePlaylist.Id));
    }

    [Fact]
    public async Task Members_can_leave_but_the_owner_cannot()
    {
        await using var database = CreateDatabase();
        var ownerId = Guid.NewGuid();
        var memberId = Guid.NewGuid();
        await SeedUsersAsync(database, ("david", ownerId), ("ana", memberId));

        var library = new UserLibraryService(database);
        var playlist = await library.CreatePlaylistAsync(
            ownerId,
            new CreatePlaylistRequest("Shared"));
        Assert.Equal(
            PlaylistMemberResult.Added,
            await library.AddMemberAsync(ownerId, playlist.Id, "ana"));
        Assert.Single(await library.GetPlaylistsAsync(memberId));

        Assert.False(await library.LeavePlaylistAsync(ownerId, playlist.Id));
        Assert.True(await library.LeavePlaylistAsync(memberId, playlist.Id));
        Assert.Empty(await library.GetPlaylistsAsync(memberId));
        Assert.False(await library.LeavePlaylistAsync(memberId, playlist.Id));
    }

    [Fact]
    public async Task Only_the_owner_can_change_visibility()
    {
        await using var database = CreateDatabase();
        var ownerId = Guid.NewGuid();
        var memberId = Guid.NewGuid();
        await SeedUsersAsync(database, ("david", ownerId), ("ana", memberId));

        var library = new UserLibraryService(database);
        var playlist = await library.CreatePlaylistAsync(
            ownerId,
            new CreatePlaylistRequest("Shared"));
        await library.AddMemberAsync(ownerId, playlist.Id, "ana");

        Assert.False(await library.SetVisibilityAsync(memberId, playlist.Id, false));
        Assert.True(await library.SetVisibilityAsync(ownerId, playlist.Id, false));

        var details = await library.GetPlaylistAsync(ownerId, playlist.Id);
        Assert.NotNull(details);
        Assert.False(details!.IsPublic);
    }

    [Fact]
    public async Task Private_playlists_cannot_be_copied_or_leak_their_cover()
    {
        await using var database = CreateDatabase();
        var ownerId = Guid.NewGuid();
        var viewerId = Guid.NewGuid();
        await SeedUsersAsync(database, ("david", ownerId), ("ana", viewerId));

        var library = new UserLibraryService(database);
        var publicPlaylist = await library.CreatePlaylistAsync(
            ownerId,
            new CreatePlaylistRequest("Public"));
        var privatePlaylist = await library.CreatePlaylistAsync(
            ownerId,
            new CreatePlaylistRequest("Private", IsPublic: false));

        var cover = new byte[] { 1, 2, 3, 4 };
        Assert.True(await library.SetPlaylistCoverAsync(ownerId, publicPlaylist.Id, "image/png", cover));
        Assert.True(await library.SetPlaylistCoverAsync(ownerId, privatePlaylist.Id, "image/png", cover));

        // Another signed-in user must not be able to clone a private playlist,
        // even when they know both the owner and playlist ids.
        Assert.Null(await library.CopyPlaylistAsync(viewerId, ownerId, privatePlaylist.Id, null));
        Assert.Null(await library.GetPlaylistCoverForOwnerAsync(ownerId, privatePlaylist.Id));

        // Public playlists keep working as before.
        Assert.NotNull(await library.CopyPlaylistAsync(viewerId, ownerId, publicPlaylist.Id, null));
        Assert.NotNull(await library.GetPlaylistCoverForOwnerAsync(ownerId, publicPlaylist.Id));

        // The message endpoints check the caller is in the conversation first, then
        // read the cover without the public-only check, so a shared private playlist
        // can show its own cover. An owner/id mismatch still returns nothing.
        Assert.NotNull(await library.GetSharedPlaylistCoverAsync(ownerId, privatePlaylist.Id));
        Assert.Null(await library.GetSharedPlaylistCoverAsync(viewerId, privatePlaylist.Id));
    }

    [Fact]
    public async Task Members_can_copy_a_private_playlist_they_belong_to()
    {
        await using var database = CreateDatabase();
        var ownerId = Guid.NewGuid();
        var memberId = Guid.NewGuid();
        await SeedUsersAsync(database, ("david", ownerId), ("ana", memberId));

        var library = new UserLibraryService(database);
        var playlist = await library.CreatePlaylistAsync(
            ownerId,
            new CreatePlaylistRequest("Shared", IsPublic: false));
        Assert.Equal(
            PlaylistMemberResult.Added,
            await library.AddMemberAsync(ownerId, playlist.Id, "ana"));

        Assert.NotNull(await library.CopyPlaylistAsync(memberId, ownerId, playlist.Id, null));
    }

    private static async Task SeedUsersAsync(
        MusicDbContext database,
        params (string Username, Guid Id)[] users)
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var (username, id) in users)
        {
            database.Users.Add(new UserAccount
            {
                Id = id,
                Username = username,
                Email = $"{username}@example.com",
                PasswordHash = "hash",
                CreatedAt = now
            });
        }
        await database.SaveChangesAsync();
    }

    private static MusicDbContext CreateDatabase() =>
        new(new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);
}
