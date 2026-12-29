using Jesty.Music.Api.Contracts;
using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Infrastructure;
using Jesty.Music.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jesty.Local.Tests;

public sealed class SongEditorTests
{
    [Fact]
    public async Task ChangingTheAlbumMovesTheFileIntoTheAlbumFolder()
    {
        using var scratch = new ScratchLibrary();
        var source = scratch.CreateSong("Drive", "song.mp3");
        await using var database = CreateDatabase();
        var song = scratch.SongAt(source);
        database.Songs.Add(song);
        await database.SaveChangesAsync();
        var editor = scratch.Editor(database);

        var updated = await editor.UpdateAsync(song.Id, new UpdateSongRequest(
            song.Title,
            song.Artist,
            "Issa Album",
            song.Genre,
            song.Year));

        Assert.NotNull(updated);
        var target = Path.Combine(scratch.Root, "Issa Album", "song.mp3");
        Assert.True(File.Exists(target));
        Assert.False(File.Exists(source));
        Assert.Equal(target, updated!.FilePath);
        var stored = await database.Songs.SingleAsync();
        Assert.Equal(target, stored.FilePath);
    }

    [Fact]
    public async Task LeavesTheFileInPlaceWhenTheTargetAlreadyExists()
    {
        using var scratch = new ScratchLibrary();
        var source = scratch.CreateSong("Drive", "song.mp3");
        scratch.CreateSong("Issa Album", "song.mp3");
        await using var database = CreateDatabase();
        var song = scratch.SongAt(source);
        database.Songs.Add(song);
        await database.SaveChangesAsync();
        var editor = scratch.Editor(database);

        var updated = await editor.UpdateAsync(song.Id, new UpdateSongRequest(
            "Renamed",
            song.Artist,
            "Issa Album",
            song.Genre,
            song.Year));

        Assert.NotNull(updated);
        // The collision must not stop the metadata edit or overwrite the other file.
        Assert.Equal("Renamed", updated!.Title);
        Assert.Equal(source, updated.FilePath);
        Assert.True(File.Exists(source));
        Assert.Equal("Renamed", (await database.Songs.SingleAsync()).Title);
    }

    [Fact]
    public async Task LeavesTheFileAloneWhenTheAlbumOnlyChangesCase()
    {
        using var scratch = new ScratchLibrary();
        var source = scratch.CreateSong("Drive", "song.mp3");
        await using var database = CreateDatabase();
        var song = scratch.SongAt(source);
        song.Album = "Issa Album";
        database.Songs.Add(song);
        await database.SaveChangesAsync();
        var editor = scratch.Editor(database);

        await editor.UpdateAsync(song.Id, new UpdateSongRequest(
            song.Title,
            song.Artist,
            "issa album",
            song.Genre,
            song.Year));

        Assert.Equal(source, song.FilePath);
        Assert.True(File.Exists(source));
    }

    [Fact]
    public async Task DoesNotMoveTheFileForATitleOnlyEdit()
    {
        using var scratch = new ScratchLibrary();
        var source = scratch.CreateSong("Drive", "song.mp3");
        await using var database = CreateDatabase();
        var song = scratch.SongAt(source);
        song.Album = "Issa Album";
        database.Songs.Add(song);
        await database.SaveChangesAsync();
        var editor = scratch.Editor(database);

        await editor.UpdateAsync(song.Id, new UpdateSongRequest(
            "A new title",
            song.Artist,
            song.Album,
            song.Genre,
            song.Year));

        Assert.Equal(source, song.FilePath);
        Assert.True(File.Exists(source));
        Assert.Equal("A new title", (await database.Songs.SingleAsync()).Title);
    }

    [Fact]
    public async Task EditingMetadataAdvancesTheLibraryVersion()
    {
        using var scratch = new ScratchLibrary();
        var source = scratch.CreateSong("Drive", "song.mp3");
        await using var database = CreateDatabase();
        var song = scratch.SongAt(source);
        database.Songs.Add(song);
        await database.SaveChangesAsync();
        var editor = scratch.Editor(database);
        var query = new LibraryQueryService(database);
        var before = await query.GetMetaAsync(LibraryQueryService.DefaultPagedThreshold);

        await editor.UpdateAsync(song.Id, new UpdateSongRequest(
            "Renamed",
            song.Artist,
            song.Album,
            song.Genre,
            song.Year));

        var after = await query.GetMetaAsync(LibraryQueryService.DefaultPagedThreshold);
        Assert.NotEqual(before.LibraryVersion, after.LibraryVersion);
    }

    private static MusicDbContext CreateDatabase() =>
        new(new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    private sealed class ScratchLibrary : IDisposable
    {
        public string Root { get; } = Path.Combine(
            Path.GetTempPath(),
            $"jesty-editor-{Guid.NewGuid():N}");

        private readonly SongFileOrganizer organizer;

        public ScratchLibrary()
        {
            Directory.CreateDirectory(Root);
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Music:Root"] = Root
                })
                .Build();
            organizer = new SongFileOrganizer(
                configuration,
                new TestHostEnvironment(Root),
                NullLogger<SongFileOrganizer>.Instance);
        }

        public SongEditor Editor(MusicDbContext database) => new(database, organizer);

        public string CreateSong(string folder, string fileName)
        {
            var directory = Path.Combine(Root, folder);
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, fileName);
            File.WriteAllBytes(path, new byte[8 * 1024]);
            return path;
        }

        public Song SongAt(string path) => new()
        {
            Id = Guid.NewGuid(),
            Title = "Song",
            Artist = "Artist",
            FilePath = path,
            Format = "mp3"
        };

        public void Dispose()
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
    }

    private sealed class TestHostEnvironment(string root) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "Jesty.Local.Tests";
        public string ContentRootPath { get; set; } = root;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
