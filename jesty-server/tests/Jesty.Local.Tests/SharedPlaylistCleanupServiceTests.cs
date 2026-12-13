using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Infrastructure;
using Jesty.Music.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jesty.Local.Tests;

public sealed class SharedPlaylistCleanupServiceTests
{
    [Fact]
    public async Task RemovesOnlyOffersNobodyTouchedAndNobodyRefreshed()
    {
        var options = new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var database = new MusicDbContext(options);
        var peer = new ServerPeer
        {
            Id = Guid.NewGuid(),
            Name = "Studio",
            BaseUrl = "http://peer.local",
            SyncKey = "peer-key",
            CreatedAt = DateTimeOffset.UtcNow
        };
        var user = new UserAccount
        {
            Id = Guid.NewGuid(),
            Username = "listener",
            PasswordHash = "x",
            Role = UserRoles.User,
            CreatedAt = DateTimeOffset.UtcNow
        };
        database.ServerPeers.Add(peer);
        database.Users.Add(user);

        var old = DateTimeOffset.UtcNow.AddDays(-8);
        var fresh = Shared(peer.Id, DateTimeOffset.UtcNow.AddHours(-2));
        var stale = Shared(peer.Id, old);
        var imported = Shared(peer.Id, old);
        var dismissed = Shared(peer.Id, old);
        database.SharedPlaylists.AddRange(fresh, stale, imported, dismissed);
        database.SharedPlaylistImports.Add(new SharedPlaylistImport
        {
            Id = Guid.NewGuid(),
            SharedPlaylistId = imported.Id,
            UserId = user.Id,
            LocalPlaylistId = Guid.NewGuid(),
            ImportedAt = DateTimeOffset.UtcNow
        });
        database.SharedPlaylistDismissals.Add(new SharedPlaylistDismissal
        {
            Id = Guid.NewGuid(),
            SharedPlaylistId = dismissed.Id,
            UserId = user.Id,
            DismissedAt = DateTimeOffset.UtcNow
        });
        await database.SaveChangesAsync();

        using var provider = new ServiceCollection().BuildServiceProvider();
        var service = new SharedPlaylistCleanupService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new ConfigurationBuilder().Build(),
            NullLogger<SharedPlaylistCleanupService>.Instance);

        var removed = await service.CleanupAsync(database, retentionDays: 7);

        Assert.Equal(1, removed);
        var remaining = await database.SharedPlaylists.Select(playlist => playlist.Id).ToListAsync();
        Assert.Contains(fresh.Id, remaining);
        // A playlist someone kept or dismissed is remembered even after the offer
        // expires, so the bell never asks a second time.
        Assert.Contains(imported.Id, remaining);
        Assert.Contains(dismissed.Id, remaining);
        Assert.DoesNotContain(stale.Id, remaining);
    }

    private static SharedPlaylist Shared(Guid peerId, DateTimeOffset syncedAt) => new()
    {
        Id = Guid.NewGuid(),
        PeerId = peerId,
        RemotePlaylistId = Guid.NewGuid(),
        Name = "Mix",
        RemoteUpdatedAt = syncedAt,
        SyncedAt = syncedAt
    };
}
