using Jesty.Music.Api.Contracts;
using Jesty.Music.Api.Infrastructure;
using Jesty.Music.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jesty.Local.Tests;

public sealed class LocalMusicImporterTests
{
    [Fact]
    public async Task ImportCopiesAudioWithoutOverwritingAndIndexesIt()
    {
        var root = Path.Combine(Path.GetTempPath(), $"jesty-import-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var originalPath = Path.Combine(root, "Artist - Existing.wav");
        var originalBytes = CreateWaveFile(1);
        await File.WriteAllBytesAsync(originalPath, originalBytes);

        await using var database = new MusicDbContext(
            new DbContextOptionsBuilder<MusicDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Music:Root"] = root
            })
            .Build();
        var environment = new TestHostEnvironment(root);
        var scanner = new LocalMusicScanner(
            database,
            configuration,
            environment,
            NullLogger<LocalMusicScanner>.Instance);
        var importer = new LocalMusicImporter(
            configuration,
            environment,
            scanner,
            NullLogger<LocalMusicImporter>.Instance);

        try
        {
            await scanner.ScanAsync();
            var incomingBytes = CreateWaveFile(2);
            await using var incomingStream = new MemoryStream(incomingBytes);
            var result = await importer.ImportAsync([
                new LocalAudioUpload("../Artist - Existing.wav", incomingBytes.Length, incomingStream)
            ]);

            var songs = await database.Songs.OrderBy(song => song.FilePath).ToArrayAsync();
            var importedPath = Path.Combine(root, "Artist - Existing (1).wav");

            Assert.Equal(new ScanResult(2, 1, 1, 0), result);
            Assert.Equal(2, songs.Length);
            Assert.Equal(originalBytes, await File.ReadAllBytesAsync(originalPath));
            Assert.Equal(incomingBytes, await File.ReadAllBytesAsync(importedPath));
            Assert.Contains(songs, song => song.FilePath == Path.GetFullPath(importedPath));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ImportRejectsUnsupportedFilesBeforeWritingAnything()
    {
        var root = Path.Combine(Path.GetTempPath(), $"jesty-import-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        await using var database = new MusicDbContext(
            new DbContextOptionsBuilder<MusicDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Music:Root"] = root
            })
            .Build();
        var environment = new TestHostEnvironment(root);
        var importer = new LocalMusicImporter(
            configuration,
            environment,
            new LocalMusicScanner(database, configuration, environment, NullLogger<LocalMusicScanner>.Instance),
            NullLogger<LocalMusicImporter>.Instance);
        await using var stream = new MemoryStream([1, 2, 3]);

        try
        {
            await Assert.ThrowsAsync<ArgumentException>(() => importer.ImportAsync([
                new LocalAudioUpload("not-a-song.exe", 3, stream)
            ]));

            Assert.Empty(Directory.GetFiles(root));
            Assert.Empty(await database.Songs.ToArrayAsync());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static byte[] CreateWaveFile(int durationSeconds)
    {
        const int sampleRate = 8_000;
        const short channels = 1;
        const short bitsPerSample = 8;
        var dataLength = sampleRate * durationSeconds * channels * bitsPerSample / 8;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, System.Text.Encoding.ASCII, leaveOpen: true);
        writer.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
        writer.Write(36 + dataLength);
        writer.Write(System.Text.Encoding.ASCII.GetBytes("WAVE"));
        writer.Write(System.Text.Encoding.ASCII.GetBytes("fmt "));
        writer.Write(16);
        writer.Write((short)1);
        writer.Write(channels);
        writer.Write(sampleRate);
        writer.Write(sampleRate * channels * bitsPerSample / 8);
        writer.Write((short)(channels * bitsPerSample / 8));
        writer.Write(bitsPerSample);
        writer.Write(System.Text.Encoding.ASCII.GetBytes("data"));
        writer.Write(dataLength);
        writer.Write(new byte[dataLength]);
        return stream.ToArray();
    }

    private sealed class TestHostEnvironment(string root) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "Jesty.Music.Api.Tests";
        public string ContentRootPath { get; set; } = root;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
