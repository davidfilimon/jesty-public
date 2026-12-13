using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Infrastructure;
using Jesty.Music.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jesty.Local.Tests;

public sealed class LocalMusicDeleterTests
{
    [Fact]
    public async Task Deletes_song_and_removes_empty_parent_folders_but_keeps_music_root()
    {
        var root = Path.Combine(Path.GetTempPath(), $"jesty-delete-{Guid.NewGuid():N}");
        var albumDirectory = Path.Combine(root, "Artist", "Album");
        Directory.CreateDirectory(albumDirectory);
        var filePath = Path.Combine(albumDirectory, "track.mp3");
        await File.WriteAllBytesAsync(filePath, [1, 2, 3]);
        await using var database = CreateDatabase();
        database.Songs.Add(CreateSong(filePath));
        await database.SaveChangesAsync();
        var deleter = CreateDeleter(root, database);

        try
        {
            Assert.True(await deleter.DeleteAsync(Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa")));

            Assert.False(File.Exists(filePath));
            Assert.False(Directory.Exists(albumDirectory));
            Assert.False(Directory.Exists(Path.Combine(root, "Artist")));
            Assert.True(Directory.Exists(root));
            Assert.Empty(await database.Songs.ToArrayAsync());
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Refuses_to_delete_a_song_outside_the_configured_music_root()
    {
        var root = Path.Combine(Path.GetTempPath(), $"jesty-delete-root-{Guid.NewGuid():N}");
        var outsideDirectory = Path.Combine(Path.GetTempPath(), $"jesty-outside-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(outsideDirectory);
        var filePath = Path.Combine(outsideDirectory, "track.mp3");
        await File.WriteAllBytesAsync(filePath, [1, 2, 3]);
        await using var database = CreateDatabase();
        var song = CreateSong(filePath);
        database.Songs.Add(song);
        await database.SaveChangesAsync();
        var deleter = CreateDeleter(root, database);

        try
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => deleter.DeleteAsync(song.Id));

            Assert.True(File.Exists(filePath));
            Assert.Single(await database.Songs.ToArrayAsync());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            Directory.Delete(outsideDirectory, recursive: true);
        }
    }

    private static MusicDbContext CreateDatabase() =>
        new(new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    private static LocalMusicDeleter CreateDeleter(string root, MusicDbContext database)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Music:Root"] = root })
            .Build();
        var environment = new TestHostEnvironment(root);
        return new LocalMusicDeleter(
            database,
            configuration,
            environment,
            NullLogger<LocalMusicDeleter>.Instance);
    }

    private static Song CreateSong(string filePath) => new()
    {
        Id = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"),
        Title = "Track",
        FilePath = Path.GetFullPath(filePath),
        Format = "mp3",
        IndexedAt = DateTimeOffset.UtcNow,
        ModifiedAt = DateTimeOffset.UtcNow
    };

    private sealed class TestHostEnvironment(string root) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "Jesty.Music.Api.Tests";
        public string ContentRootPath { get; set; } = root;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
