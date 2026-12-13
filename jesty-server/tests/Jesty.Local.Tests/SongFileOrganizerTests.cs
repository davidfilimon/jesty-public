using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jesty.Local.Tests;

public sealed class SongFileOrganizerTests
{
    [Fact]
    public void MovesAPlaylistFolderIntoTheAlbumFolder()
    {
        using var scratch = new ScratchLibrary();
        var source = scratch.CreateSong("Drive", "song.mp3");
        var song = scratch.SongAt(source);

        var moved = scratch.Organizer.MoveIntoAlbumFolder(song, "Issa Album", ["Drive"]);

        Assert.True(moved);
        var target = Path.Combine(scratch.Root, "Issa Album", "song.mp3");
        Assert.True(File.Exists(target));
        Assert.False(File.Exists(source));
        Assert.Equal(target, song.FilePath);
    }

    [Fact]
    public void MovesFilesOutOfTheUnknownAlbumFolder()
    {
        using var scratch = new ScratchLibrary();
        var source = scratch.CreateSong("Unknown Album", "song.mp3");
        var song = scratch.SongAt(source);

        Assert.True(scratch.Organizer.MoveIntoAlbumFolder(song, "Cleopatra", []));
        Assert.Equal(Path.Combine(scratch.Root, "Cleopatra", "song.mp3"), song.FilePath);
    }

    [Fact]
    public void LeavesFoldersTheUserChoseAlone()
    {
        using var scratch = new ScratchLibrary();
        var source = scratch.CreateSong("The Wall", "song.mp3");
        var song = scratch.SongAt(source);

        Assert.False(scratch.Organizer.MoveIntoAlbumFolder(song, "The Wall (Remastered)", ["Drive"]));
        Assert.True(File.Exists(source));
        Assert.Equal(source, song.FilePath);
    }

    [Fact]
    public void TheReorganisationPassMovesAlbumsFilledEarlier()
    {
        using var scratch = new ScratchLibrary();
        var source = scratch.CreateSong("My Folder", "song.mp3");
        var song = scratch.SongAt(source);

        Assert.True(scratch.Organizer.MoveIntoAlbumFolder(song, "Cleopatra", [], anyFolder: true));
        Assert.Equal(Path.Combine(scratch.Root, "Cleopatra", "song.mp3"), song.FilePath);
    }

    [Fact]
    public void DoesNothingWhenTheFolderAlreadyNamesTheAlbum()
    {
        using var scratch = new ScratchLibrary();
        var source = scratch.CreateSong("Cleopatra", "song.mp3");
        var song = scratch.SongAt(source);

        Assert.False(scratch.Organizer.MoveIntoAlbumFolder(song, "Cleopatra", [], anyFolder: true));
        Assert.Equal(source, song.FilePath);
    }

    [Fact]
    public void DoesNotOverwriteAFileThatIsAlreadyInTheAlbumFolder()
    {
        using var scratch = new ScratchLibrary();
        var source = scratch.CreateSong("Drive", "song.mp3");
        scratch.CreateSong("Issa Album", "song.mp3");
        var song = scratch.SongAt(source);

        Assert.False(scratch.Organizer.MoveIntoAlbumFolder(song, "Issa Album", ["Drive"]));
        Assert.True(File.Exists(source));
        Assert.Equal(source, song.FilePath);
    }

    [Fact]
    public void KeepsCharactersThePlatformAllowsInTheFolderName()
    {
        using var scratch = new ScratchLibrary();
        var source = scratch.CreateSong("i am - i was", "song.mp3");
        var song = scratch.SongAt(source);

        var moved = scratch.Organizer.MoveIntoAlbumFolder(song, "i am > i was", [], anyFolder: true);

        if (OperatingSystem.IsWindows())
        {
            // '>' is not allowed there, so the sanitized name is already the folder.
            Assert.False(moved);
        }
        else
        {
            Assert.True(moved);
            Assert.Equal(Path.Combine(scratch.Root, "i am > i was", "song.mp3"), song.FilePath);
        }
    }

    [Fact]
    public void FilesLooseRootFilesIntoTheirAlbumFolder()
    {
        using var scratch = new ScratchLibrary();
        var source = scratch.CreateSong(string.Empty, "song.mp3");
        var song = scratch.SongAt(source);
        song.Album = "Ohms";

        Assert.Single(scratch.Organizer.FileLooseSongs([song]));
        var target = Path.Combine(scratch.Root, "Ohms", "song.mp3");
        Assert.True(File.Exists(target));
        Assert.Equal(target, song.FilePath);
    }

    [Fact]
    public void LeavesLooseFilesWithAPlaceholderAlbumInTheRoot()
    {
        using var scratch = new ScratchLibrary();
        var source = scratch.CreateSong(string.Empty, "song.mp3");
        var song = scratch.SongAt(source);
        song.Album = "Music";

        Assert.Empty(scratch.Organizer.FileLooseSongs([song]));
        Assert.True(File.Exists(source));
        Assert.Equal(source, song.FilePath);
    }

    [Fact]
    public void LeavesFilesInAFolderTheUserChoseAloneWhenFiling()
    {
        using var scratch = new ScratchLibrary();
        var source = scratch.CreateSong("The Wall", "song.mp3");
        var song = scratch.SongAt(source);
        song.Album = "The Wall (Remastered)";

        Assert.Empty(scratch.Organizer.FileLooseSongs([song]));
        Assert.Equal(source, song.FilePath);
    }

    private sealed class ScratchLibrary : IDisposable
    {
        public string Root { get; } = Path.Combine(
            Path.GetTempPath(),
            $"jesty-organizer-{Guid.NewGuid():N}");

        public SongFileOrganizer Organizer { get; }

        public ScratchLibrary()
        {
            Directory.CreateDirectory(Root);
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Music:Root"] = Root
                })
                .Build();
            Organizer = new SongFileOrganizer(
                configuration,
                new TestHostEnvironment(Root),
                NullLogger<SongFileOrganizer>.Instance);
        }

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
