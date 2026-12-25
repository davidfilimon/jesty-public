using System.Text;
using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Infrastructure;
using Jesty.Music.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jesty.Local.Tests;

public sealed class RadioDjUserVoiceServiceTests
{
    [Fact]
    public async Task SavesTrimsAndTogglesCustomVoiceWhenFfmpegIsAvailable()
    {
        var ffmpeg = FindFfmpeg();
        if (ffmpeg is null)
        {
            return;
        }

        await using var database = CreateDatabase();
        var userId = await AddUserAsync(database);
        var service = CreateService(database, ffmpeg);
        var input = BuildWav(24000, 1, 12);
        var file = new FormFile(
            new MemoryStream(input),
            0,
            input.Length,
            "audio",
            "my-voice.wav")
        {
            Headers = new HeaderDictionary(),
            ContentType = "audio/wav"
        };

        var status = await service.SaveAsync(userId, file, "  Hello   custom voice  ", CancellationToken.None);

        Assert.True(status.HasCustomVoice);
        Assert.True(status.UseCustomVoice);
        Assert.Equal("Hello custom voice", status.RefText);
        Assert.InRange(status.DurationSeconds!.Value, 9.5, 10.1);
        var row = await database.UserRadioVoices.SingleAsync(voice => voice.UserId == userId);
        Assert.Equal(24000, BitConverter.ToInt32(row.AudioData, 24));
        Assert.True(row.AudioData.Length > 100_000);

        var paused = await service.SetUseCustomAsync(userId, false, CancellationToken.None);
        Assert.True(paused.HasCustomVoice);
        Assert.False(paused.UseCustomVoice);

        var deleted = await service.DeleteAsync(userId, CancellationToken.None);
        Assert.False(deleted.HasCustomVoice);
        Assert.Equal(0, await database.UserRadioVoices.CountAsync());
    }

    [Fact]
    public async Task RejectsTooShortRecordingsAndMissingFfmpeg()
    {
        var ffmpeg = FindFfmpeg();
        await using var database = CreateDatabase();
        var userId = await AddUserAsync(database);

        var shortInput = BuildWav(24000, 1, 0.5);
        var shortFile = new FormFile(
            new MemoryStream(shortInput),
            0,
            shortInput.Length,
            "audio",
            "short.wav")
        {
            Headers = new HeaderDictionary(),
            ContentType = "audio/wav"
        };
        var goodFile = new FormFile(
            new MemoryStream(shortInput),
            0,
            shortInput.Length,
            "audio",
            "voice.wav")
        {
            Headers = new HeaderDictionary(),
            ContentType = "audio/wav"
        };

        var missing = CreateService(database, "/definitely/missing/ffmpeg");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            missing.SaveAsync(userId, goodFile, "Some words", CancellationToken.None));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            missing.SaveAsync(userId, goodFile, "  ", CancellationToken.None));

        if (ffmpeg is not null)
        {
            var service = CreateService(database, ffmpeg);
            await Assert.ThrowsAsync<ArgumentException>(() =>
                service.SaveAsync(userId, shortFile, "Some words", CancellationToken.None));
        }
    }

    private static RadioDjUserVoiceService CreateService(MusicDbContext database, string ffmpeg) =>
        new(
            database,
            new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["RadioDj:FfmpegPath"] = ffmpeg,
                })
                .Build(),
            NullLogger<RadioDjUserVoiceService>.Instance);

    private static async Task<Guid> AddUserAsync(MusicDbContext database)
    {
        var userId = Guid.NewGuid();
        database.Users.Add(new UserAccount
        {
            Id = userId,
            Username = $"voice-{userId:N}",
            PasswordHash = "x",
            CreatedAt = DateTimeOffset.UtcNow,
        });
        await database.SaveChangesAsync();
        return userId;
    }

    private static MusicDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase($"radio-dj-voice-{Guid.NewGuid()}")
            .Options;
        return new MusicDbContext(options);
    }

    private static string? FindFfmpeg()
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(directory, OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static byte[] BuildWav(int sampleRate, short channels, double seconds)
    {
        var sampleCount = (int)(sampleRate * seconds);
        var dataSize = sampleCount * channels * 2;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);
        writer.Write(Encoding.ASCII.GetBytes("RIFF"));
        writer.Write(36 + dataSize);
        writer.Write(Encoding.ASCII.GetBytes("WAVE"));
        writer.Write(Encoding.ASCII.GetBytes("fmt "));
        writer.Write(16);
        writer.Write((short)1);
        writer.Write(channels);
        writer.Write(sampleRate);
        writer.Write(sampleRate * channels * 2);
        writer.Write((short)(channels * 2));
        writer.Write((short)16);
        writer.Write(Encoding.ASCII.GetBytes("data"));
        writer.Write(dataSize);
        for (var index = 0; index < sampleCount; index++)
        {
            var sample = (short)(Math.Sin(2 * Math.PI * 220 * index / sampleRate) * 8000);
            for (var channel = 0; channel < channels; channel++)
            {
                writer.Write(sample);
            }
        }

        writer.Flush();
        return stream.ToArray();
    }
}
