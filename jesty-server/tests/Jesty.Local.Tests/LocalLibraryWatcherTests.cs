using Jesty.Music.Api.Infrastructure;
using Jesty.Music.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jesty.Local.Tests;

public sealed class LocalLibraryWatcherTests
{
    [Fact]
    public async Task ScanOnceIndexesNewFilesWithoutAnAdminRequest()
    {
        var root = Path.Combine(Path.GetTempPath(), $"jesty-music-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var filePath = Path.Combine(root, "Watcher Artist - Watcher Song.wav");
        await File.WriteAllBytesAsync(filePath, CreateWaveFile(1));
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Music:Root"] = root
            })
            .Build();
        await using var database = new MusicDbContext(
            new DbContextOptionsBuilder<MusicDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options);
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton<IHostEnvironment>(new TestHostEnvironment(root));
        services.AddSingleton(database);
        services.AddScoped(provider => new LocalMusicScanner(
            provider.GetRequiredService<MusicDbContext>(),
            provider.GetRequiredService<IConfiguration>(),
            provider.GetRequiredService<IHostEnvironment>(),
            NullLogger<LocalMusicScanner>.Instance));
        await using var provider = services.BuildServiceProvider();
        var watcher = new LocalLibraryWatcher(
            provider.GetRequiredService<IServiceScopeFactory>(),
            configuration,
            NullLogger<LocalLibraryWatcher>.Instance);

        try
        {
            await watcher.ScanOnceAsync(CancellationToken.None);

            var song = await database.Songs.SingleAsync();
            Assert.Equal("Watcher Artist", song.Artist);
            Assert.Equal("Watcher Song", song.Title);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ScanOnceLeavesTheLibraryAloneWhenTheRootIsMissing()
    {
        var missingRoot = Path.Combine(Path.GetTempPath(), $"jesty-missing-{Guid.NewGuid():N}");
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Music:Root"] = missingRoot
            })
            .Build();
        await using var database = new MusicDbContext(
            new DbContextOptionsBuilder<MusicDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options);
        var existing = new Jesty.Music.Api.Domain.Song
        {
            Id = Guid.NewGuid(),
            FilePath = Path.Combine(missingRoot, "Existing - Song.wav"),
            Title = "Song",
            IndexedAt = DateTimeOffset.UtcNow
        };
        database.Songs.Add(existing);
        await database.SaveChangesAsync();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton<IHostEnvironment>(new TestHostEnvironment(missingRoot));
        services.AddSingleton(database);
        services.AddScoped(provider => new LocalMusicScanner(
            provider.GetRequiredService<MusicDbContext>(),
            provider.GetRequiredService<IConfiguration>(),
            provider.GetRequiredService<IHostEnvironment>(),
            NullLogger<LocalMusicScanner>.Instance));
        await using var provider = services.BuildServiceProvider();
        var watcher = new LocalLibraryWatcher(
            provider.GetRequiredService<IServiceScopeFactory>(),
            configuration,
            NullLogger<LocalLibraryWatcher>.Instance);

        await watcher.ScanOnceAsync(CancellationToken.None);

        Assert.Equal(1, await database.Songs.CountAsync());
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
