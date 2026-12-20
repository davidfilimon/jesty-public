using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Jesty.Music.Api.Contracts;
using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Infrastructure;
using Jesty.Music.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;

namespace Jesty.Local.Tests;

public sealed class UserLibraryServiceTests
{
    private const string SigningKey = "test-signing-key-with-at-least-32-bytes-long";

    [Fact]
    public async Task Playlists_ArePrivateAndDuplicateSongsRequireConfirmation()
    {
        await using var database = CreateDatabase();
        var ownerId = Guid.NewGuid();
        var otherUserId = Guid.NewGuid();
        var song = new Song
        {
            Id = Guid.NewGuid(),
            Title = "First Train",
            FilePath = "/music/first.wav",
            DurationSeconds = 95
        };
        database.Users.AddRange(
            new UserAccount { Id = ownerId, Username = "owner", Email = "owner@example.com", PasswordHash = "hash" },
            new UserAccount { Id = otherUserId, Username = "other", Email = "other@example.com", PasswordHash = "hash" });
        database.Songs.Add(song);
        await database.SaveChangesAsync();
        var library = new UserLibraryService(database);

        var playlist = await library.CreatePlaylistAsync(ownerId, new CreatePlaylistRequest("  Evening  "));

        Assert.Equal("Evening", playlist.Name);
        Assert.Null(await library.GetPlaylistAsync(otherUserId, playlist.Id));
        Assert.False(await library.DeletePlaylistAsync(otherUserId, playlist.Id));
        Assert.Equal(
            PlaylistSongResult.Added,
            await library.AddSongAsync(ownerId, playlist.Id, song.Id));
        Assert.Equal(
            PlaylistSongResult.AlreadyPresent,
            await library.AddSongAsync(ownerId, playlist.Id, song.Id));
        Assert.Equal(
            PlaylistSongResult.Added,
            await library.AddSongAsync(ownerId, playlist.Id, song.Id, allowDuplicate: true));
        Assert.Equal(
            PlaylistSongResult.NotFound,
            await library.AddSongAsync(otherUserId, playlist.Id, song.Id));
        var playlistDetails = await library.GetPlaylistAsync(ownerId, playlist.Id);
        Assert.Equal(2, playlistDetails!.Songs.Length);
        Assert.All(playlistDetails.Songs, track => Assert.Equal(95, track.DurationSeconds));
        Assert.True(await library.RemoveSongAsync(ownerId, playlist.Id, song.Id));
        Assert.Equal(
            song.Id,
            Assert.Single((await library.GetPlaylistAsync(ownerId, playlist.Id))!.Songs).Id);
    }

    [Fact]
    public async Task Creates_a_playlist_prefilled_with_songs_in_order()
    {
        await using var database = CreateDatabase();
        var ownerId = Guid.NewGuid();
        var first = new Song { Id = Guid.NewGuid(), Title = "First", FilePath = "/music/first.mp3" };
        var second = new Song { Id = Guid.NewGuid(), Title = "Second", FilePath = "/music/second.mp3" };
        database.Users.Add(
            new UserAccount { Id = ownerId, Username = "owner", Email = "owner@example.com", PasswordHash = "hash" });
        database.Songs.AddRange(first, second);
        await database.SaveChangesAsync();
        var library = new UserLibraryService(database);

        var playlist = await library.CreatePlaylistWithSongsAsync(
            ownerId,
            "  Evening picks  ",
            [second.Id, first.Id]);

        Assert.Equal("Evening picks", playlist.Name);
        Assert.Equal(2, playlist.SongCount);
        var details = await library.GetPlaylistAsync(ownerId, playlist.Id);
        Assert.NotNull(details);
        Assert.Equal([second.Id, first.Id], details!.Songs.Select(song => song.Id).ToArray());
    }

    [Fact]
    public async Task Likes_AreIdempotentAndScopedToEachUser()
    {
        await using var database = CreateDatabase();
        var ownerId = Guid.NewGuid();
        var otherUserId = Guid.NewGuid();
        var song = new Song { Id = Guid.NewGuid(), Title = "Quiet Orbit", FilePath = "/music/orbit.wav" };
        database.Users.AddRange(
            new UserAccount { Id = ownerId, Username = "owner", Email = "owner@example.com", PasswordHash = "hash" },
            new UserAccount { Id = otherUserId, Username = "other", Email = "other@example.com", PasswordHash = "hash" });
        database.Songs.Add(song);
        await database.SaveChangesAsync();
        var library = new UserLibraryService(database);

        Assert.True(await library.LikeSongAsync(ownerId, song.Id));
        Assert.True(await library.LikeSongAsync(ownerId, song.Id));
        Assert.Single(await library.GetLikedSongsAsync(ownerId));
        Assert.Empty(await library.GetLikedSongsAsync(otherUserId));

        await library.UnlikeSongAsync(ownerId, song.Id);
        Assert.Empty(await library.GetLikedSongsAsync(ownerId));
    }

    [Fact]
    public async Task PlaylistCovers_AreScopedToTheOwnerAndReportedInSummaries()
    {
        await using var database = CreateDatabase();
        var ownerId = Guid.NewGuid();
        var otherUserId = Guid.NewGuid();
        database.Users.AddRange(
            new UserAccount { Id = ownerId, Username = "owner", Email = "owner@example.com", PasswordHash = "hash" },
            new UserAccount { Id = otherUserId, Username = "other", Email = "other@example.com", PasswordHash = "hash" });
        await database.SaveChangesAsync();
        var library = new UserLibraryService(database);

        var playlist = await library.CreatePlaylistAsync(ownerId, new CreatePlaylistRequest("Evening"));
        Assert.False(playlist.HasCover);
        Assert.Null(await library.GetPlaylistCoverAsync(ownerId, playlist.Id));

        var cover = new byte[] { 1, 2, 3, 4 };
        Assert.True(await library.SetPlaylistCoverAsync(ownerId, playlist.Id, "image/png", cover));
        Assert.False(await library.SetPlaylistCoverAsync(otherUserId, playlist.Id, "image/png", cover));

        var stored = await library.GetPlaylistCoverAsync(ownerId, playlist.Id);
        Assert.NotNull(stored);
        Assert.Equal("image/png", stored!.Value.ContentType);
        Assert.Equal(cover, stored.Value.Data);
        Assert.Null(await library.GetPlaylistCoverAsync(otherUserId, playlist.Id));

        Assert.True(Assert.Single(await library.GetPlaylistsAsync(ownerId)).HasCover);
        Assert.True((await library.GetPlaylistAsync(ownerId, playlist.Id))!.HasCover);

        Assert.True(await library.ClearPlaylistCoverAsync(ownerId, playlist.Id));
        Assert.Null(await library.GetPlaylistCoverAsync(ownerId, playlist.Id));
        Assert.False(Assert.Single(await library.GetPlaylistsAsync(ownerId)).HasCover);
    }

    [Fact]
    public async Task Collection_covers_share_the_library_and_scope_liked_to_each_user()
    {
        await using var database = CreateDatabase();
        var ownerId = Guid.NewGuid();
        var otherUserId = Guid.NewGuid();
        database.Users.AddRange(
            new UserAccount { Id = ownerId, Username = "owner", Email = "owner@example.com", PasswordHash = "hash" },
            new UserAccount { Id = otherUserId, Username = "other", Email = "other@example.com", PasswordHash = "hash" });
        await database.SaveChangesAsync();
        var library = new UserLibraryService(database);

        var libraryCover = new byte[] { 1, 2, 3 };
        Assert.True(await library.SetCollectionCoverAsync(
            UserLibraryService.LibraryCoverScope, Guid.Empty, "image/jpeg", libraryCover));

        // The shared library cover is the same for every listener.
        Assert.Equal(
            libraryCover,
            (await library.GetCollectionCoverAsync(
                UserLibraryService.LibraryCoverScope, otherUserId))!.Value.Data);

        var likedCover = new byte[] { 4, 5, 6 };
        Assert.True(await library.SetCollectionCoverAsync(
            UserLibraryService.LikedCoverScope, ownerId, "image/png", likedCover));
        Assert.Null(await library.GetCollectionCoverAsync(
            UserLibraryService.LikedCoverScope, otherUserId));

        var ownerState = await library.GetCollectionCoverStateAsync(ownerId);
        Assert.True(ownerState.Library);
        Assert.True(ownerState.Liked);
        Assert.NotNull(ownerState.LibraryUpdatedAt);
        Assert.NotNull(ownerState.LikedUpdatedAt);

        var otherState = await library.GetCollectionCoverStateAsync(otherUserId);
        Assert.True(otherState.Library);
        Assert.False(otherState.Liked);
        Assert.Null(otherState.LikedUpdatedAt);

        Assert.True(await library.ClearCollectionCoverAsync(
            UserLibraryService.LikedCoverScope, ownerId));
        var cleared = await library.GetCollectionCoverStateAsync(ownerId);
        Assert.True(cleared.Library);
        Assert.False(cleared.Liked);
        Assert.Null(cleared.LikedUpdatedAt);
    }

    [Fact]
    public async Task SharedPlaylists_LetMembersEditButNotDelete()
    {
        await using var database = CreateDatabase();
        var ownerId = Guid.NewGuid();
        var memberId = Guid.NewGuid();
        var outsiderId = Guid.NewGuid();
        var song = new Song { Id = Guid.NewGuid(), Title = "First", FilePath = "/music/first.mp3" };
        database.Users.AddRange(
            new UserAccount { Id = ownerId, Username = "owner", Email = "owner@example.com", PasswordHash = "hash" },
            new UserAccount { Id = memberId, Username = "member", Email = "member@example.com", PasswordHash = "hash" },
            new UserAccount { Id = outsiderId, Username = "outsider", Email = "outsider@example.com", PasswordHash = "hash" });
        database.Songs.Add(song);
        await database.SaveChangesAsync();
        var library = new UserLibraryService(database);

        var playlist = await library.CreatePlaylistAsync(ownerId, new CreatePlaylistRequest("Road trip"));

        Assert.Equal(
            PlaylistMemberResult.UserNotFound,
            await library.AddMemberAsync(ownerId, playlist.Id, "nobody"));
        Assert.Equal(
            PlaylistMemberResult.OwnerCannotBeAdded,
            await library.AddMemberAsync(ownerId, playlist.Id, "owner"));
        Assert.Equal(
            PlaylistMemberResult.Added,
            await library.AddMemberAsync(ownerId, playlist.Id, " member "));
        Assert.Equal(
            PlaylistMemberResult.AlreadyMember,
            await library.AddMemberAsync(ownerId, playlist.Id, "member"));

        var shared = Assert.Single(await library.GetPlaylistsAsync(memberId));
        Assert.True(shared.IsShared);
        Assert.False(shared.IsOwner);
        Assert.Equal("owner", shared.OwnerUsername);

        var memberView = await library.GetPlaylistAsync(memberId, playlist.Id);
        Assert.NotNull(memberView);
        Assert.True(memberView!.CanEdit);
        Assert.Equal(2, memberView.Members.Length);
        Assert.True(memberView.Members[0].IsOwner);

        Assert.True(await library.SetPlaylistCoverAsync(ownerId, playlist.Id, "image/png", [1, 2]));
        Assert.NotNull(await library.GetPlaylistCoverAsync(memberId, playlist.Id));
        Assert.Null(await library.GetPlaylistCoverAsync(outsiderId, playlist.Id));

        Assert.Equal(PlaylistSongResult.Added, await library.AddSongAsync(memberId, playlist.Id, song.Id));
        Assert.True(await library.RemoveSongAsync(memberId, playlist.Id, song.Id));
        Assert.Equal(PlaylistSongResult.NotFound, await library.AddSongAsync(outsiderId, playlist.Id, song.Id));
        Assert.Null(await library.GetPlaylistAsync(outsiderId, playlist.Id));
        Assert.Null(await library.GetMembersAsync(outsiderId, playlist.Id));
        Assert.False(await library.DeletePlaylistAsync(memberId, playlist.Id));

        Assert.True(await library.RemoveMemberAsync(ownerId, playlist.Id, memberId));
        Assert.Null(await library.GetPlaylistAsync(memberId, playlist.Id));
        Assert.False(await library.RemoveMemberAsync(ownerId, playlist.Id, memberId));
    }

    [Fact]
    public async Task CopyPlaylist_CopiesSongsOrderAndCover()
    {
        await using var database = CreateDatabase();
        var ownerId = Guid.NewGuid();
        var requesterId = Guid.NewGuid();
        var first = new Song { Id = Guid.NewGuid(), Title = "First", FilePath = "/music/first.mp3" };
        var second = new Song { Id = Guid.NewGuid(), Title = "Second", FilePath = "/music/second.mp3" };
        database.Users.AddRange(
            new UserAccount { Id = ownerId, Username = "owner", Email = "owner@example.com", PasswordHash = "hash" },
            new UserAccount { Id = requesterId, Username = "requester", Email = "requester@example.com", PasswordHash = "hash" });
        database.Songs.AddRange(first, second);
        await database.SaveChangesAsync();
        var library = new UserLibraryService(database);

        var source = await library.CreatePlaylistWithSongsAsync(
            ownerId,
            "Evening",
            [second.Id, first.Id]);
        var cover = new byte[] { 9, 8, 7 };
        Assert.True(await library.SetPlaylistCoverAsync(ownerId, source.Id, "image/png", cover));

        var copy = await library.CopyPlaylistAsync(requesterId, ownerId, source.Id, null);

        Assert.NotNull(copy);
        Assert.Equal("Evening", copy!.Name);
        Assert.True(copy.IsOwner);
        Assert.True(copy.HasCover);
        Assert.Equal(2, copy.SongCount);

        var details = await library.GetPlaylistAsync(requesterId, copy.Id);
        Assert.NotNull(details);
        Assert.Equal([second.Id, first.Id], details!.Songs.Select(song => song.Id).ToArray());
        Assert.True(details.HasCover);
        Assert.Equal("requester", details.OwnerUsername);

        // The original is untouched and copying your own playlist is rejected.
        Assert.Single((await library.GetPlaylistsAsync(ownerId)));
        Assert.Single((await library.GetPlaylistsAsync(requesterId)));
        await Assert.ThrowsAsync<ArgumentException>(
            () => library.CopyPlaylistAsync(ownerId, ownerId, source.Id, null));
        Assert.Null(await library.CopyPlaylistAsync(requesterId, ownerId, Guid.NewGuid(), null));
    }

    [Fact]
    public void PlaybackTicket_IsSignedAndLimitedToOneSong()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:SigningKey"] = SigningKey,
                ["Jwt:Issuer"] = "jesty-tests",
                ["Jwt:Audience"] = "jesty-test-clients"
            })
            .Build();
        var service = new PlaybackTokenService(configuration);
        var userId = Guid.NewGuid();
        var songId = Guid.NewGuid();

        var (token, response) = service.CreateTicket(userId, songId);
        var handler = new JwtSecurityTokenHandler();
        var principal = handler.ValidateToken(
            token,
            new TokenValidationParameters
            {
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey)),
                ValidateIssuer = true,
                ValidIssuer = "jesty-tests",
                ValidateAudience = true,
                ValidAudience = "jesty-test-clients",
                ValidateLifetime = true,
                ClockSkew = TimeSpan.Zero
            },
            out _);

        Assert.Equal($"/api/songs/{songId:D}/stream", response.StreamUrl);
        Assert.Equal(userId.ToString(), principal.FindFirst(ClaimTypes.NameIdentifier)?.Value);
        Assert.Equal(PlaybackTokenService.StreamScope, principal.FindFirst("scope")?.Value);
        Assert.Equal(songId.ToString(), principal.FindFirst("song_id")?.Value);
    }

    [Fact]
    public void CoverTicket_IsCompactSignedAndLimitedToOneSong()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:SigningKey"] = SigningKey,
                ["Jwt:Issuer"] = "jesty-tests",
                ["Jwt:Audience"] = "jesty-test-clients"
            })
            .Build();
        var clock = new MutableClock(new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero));
        var service = new PlaybackTokenService(configuration, clock);
        var songId = Guid.NewGuid();

        var token = service.CreateCoverTicket(songId);

        // The token sits in a URL that Discord caps at 256 characters.
        Assert.True(token.Length < 80);
        Assert.True(service.ValidateCoverTicket(token, songId));
        Assert.False(service.ValidateCoverTicket(token, Guid.NewGuid()));
        Assert.False(service.ValidateCoverTicket(token + "x", songId));
        Assert.False(service.ValidateCoverTicket("not-a-token", songId));
        Assert.False(service.ValidateCoverTicket(null, songId));

        clock.Advance(TimeSpan.FromDays(8));
        Assert.False(service.ValidateCoverTicket(token, songId));
    }

    private sealed class MutableClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset now = start;

        public override DateTimeOffset GetUtcNow() => now;

        public void Advance(TimeSpan amount) => now += amount;
    }

    private static MusicDbContext CreateDatabase() =>
        new(new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);
}
