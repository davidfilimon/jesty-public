using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Jesty.Music.Api.Contracts;
using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Jesty.Music.Api.Services;

/// <summary>
/// Stores one optional custom Radio DJ reference recording per listener. The
/// upload is trimmed to ten seconds and converted to mono WAV with FFmpeg, then
/// sent to the TTS server as a one-shot clone instead of a shared voice preset.
/// </summary>
public sealed class RadioDjUserVoiceService(
    MusicDbContext database,
    IConfiguration configuration,
    ILogger<RadioDjUserVoiceService> logger)
{
    public const double MaxSeconds = 10;
    public const double MinSeconds = 2;
    public const int MaxUploadBytes = 15 * 1024 * 1024;
    private const int MaxRefTextLength = 800;
    private const int TargetSampleRate = 24000;
    private static readonly TimeSpan ConversionTimeout = TimeSpan.FromSeconds(20);
    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".wav", ".wave", ".mp3", ".m4a", ".aac", ".flac", ".ogg", ".oga", ".opus", ".webm",
    };

    public async Task<RadioDjUserVoiceStatus> GetStatusAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var row = await database.UserRadioVoices
            .AsNoTracking()
            .Where(voice => voice.UserId == userId)
            .Select(voice => new
            {
                voice.UseCustom,
                voice.RefText,
                voice.DurationSeconds,
                voice.UpdatedAt,
            })
            .FirstOrDefaultAsync(cancellationToken);
        return row is null
            ? new RadioDjUserVoiceStatus(false, false, null, null, null)
            : new RadioDjUserVoiceStatus(true, row.UseCustom, row.RefText, row.DurationSeconds, row.UpdatedAt);
    }

    public async Task<RadioDjUserVoiceStatus> SaveAsync(
        Guid userId,
        IFormFile? file,
        string? refText,
        CancellationToken cancellationToken = default)
    {
        var transcript = NormalizeTranscript(refText);
        if (transcript.Length < 3)
        {
            throw new ArgumentException("Write exactly what is spoken in the recording.");
        }

        if (transcript.Length > MaxRefTextLength)
        {
            throw new ArgumentException($"The transcript can be at most {MaxRefTextLength} characters.");
        }

        if (file is null || file.Length == 0)
        {
            throw new ArgumentException("Choose an audio recording first.");
        }

        if (file.Length > MaxUploadBytes)
        {
            throw new ArgumentException("The recording is too large. Upload a file up to 15 MB.");
        }

        var extension = Path.GetExtension(file.FileName);
        if (string.IsNullOrEmpty(extension) || !AllowedExtensions.Contains(extension))
        {
            throw new ArgumentException("Upload a WAV, MP3, M4A, FLAC, OGG or WebM recording.");
        }

        if (!await database.Users.AnyAsync(user => user.Id == userId, cancellationToken))
        {
            throw new InvalidOperationException("That account no longer exists.");
        }

        var converted = await ConvertAsync(file, cancellationToken);
        var row = await database.UserRadioVoices
            .SingleOrDefaultAsync(voice => voice.UserId == userId, cancellationToken);
        if (row is null)
        {
            row = new UserRadioVoice { UserId = userId };
            database.UserRadioVoices.Add(row);
        }

        row.RefText = transcript;
        row.AudioData = converted.Bytes;
        row.DurationSeconds = converted.DurationSeconds;
        row.UseCustom = true;
        row.UpdatedAt = DateTimeOffset.UtcNow;
        await database.SaveChangesAsync(cancellationToken);
        return new RadioDjUserVoiceStatus(
            true,
            row.UseCustom,
            row.RefText,
            row.DurationSeconds,
            row.UpdatedAt);
    }

    public async Task<RadioDjUserVoiceStatus> SetUseCustomAsync(
        Guid userId,
        bool useCustom,
        CancellationToken cancellationToken = default)
    {
        var row = await database.UserRadioVoices
            .SingleOrDefaultAsync(voice => voice.UserId == userId, cancellationToken);
        if (row is null)
        {
            if (useCustom)
            {
                throw new ArgumentException("Upload a custom voice before selecting it.");
            }

            return new RadioDjUserVoiceStatus(false, false, null, null, null);
        }

        row.UseCustom = useCustom;
        row.UpdatedAt = DateTimeOffset.UtcNow;
        await database.SaveChangesAsync(cancellationToken);
        return new RadioDjUserVoiceStatus(
            true,
            row.UseCustom,
            row.RefText,
            row.DurationSeconds,
            row.UpdatedAt);
    }

    public async Task<RadioDjUserVoiceStatus> DeleteAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var row = await database.UserRadioVoices
            .SingleOrDefaultAsync(voice => voice.UserId == userId, cancellationToken);
        if (row is not null)
        {
            database.UserRadioVoices.Remove(row);
            await database.SaveChangesAsync(cancellationToken);
        }

        return new RadioDjUserVoiceStatus(false, false, null, null, null);
    }

    private async Task<(byte[] Bytes, double DurationSeconds)> ConvertAsync(
        IFormFile file,
        CancellationToken cancellationToken)
    {
        var executable = configuration["RadioDj:FfmpegPath"]?.Trim();
        if (string.IsNullOrWhiteSpace(executable))
        {
            executable = "ffmpeg";
        }

        var directory = Path.Combine(
            Path.GetTempPath(),
            "jesty-radio-voice",
            Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(directory);
            var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
            var inputPath = Path.Combine(directory, "input" + extension);
            var outputPath = Path.Combine(directory, "voice.wav");
            await using (var input = File.Create(inputPath))
            {
                await file.CopyToAsync(input, cancellationToken);
            }

            var startInfo = new ProcessStartInfo
            {
                FileName = executable,
                RedirectStandardError = true,
                RedirectStandardOutput = false,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (var argument in new[]
            {
                "-hide_banner",
                "-loglevel", "error",
                "-nostdin",
                "-y",
                "-t", "12",
                "-i", inputPath,
                "-vn",
                "-map", "0:a:0",
                "-af", "silenceremove=start_periods=1:start_duration=0.1:start_threshold=-55dB," +
                    "areverse,silenceremove=start_periods=1:start_duration=0.1:start_threshold=-55dB,areverse",
                "-t", MaxSeconds.ToString(CultureInfo.InvariantCulture),
                "-ac", "1",
                "-ar", TargetSampleRate.ToString(CultureInfo.InvariantCulture),
                "-c:a", "pcm_s16le",
                outputPath,
            })
            {
                startInfo.ArgumentList.Add(argument);
            }

            using var process = new Process { StartInfo = startInfo };
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(ConversionTimeout);
            try
            {
                process.Start();
            }
            catch (Exception exception) when (
                exception is Win32Exception or FileNotFoundException or InvalidOperationException)
            {
                logger.LogWarning(exception, "Radio DJ custom voice conversion skipped: FFmpeg is unavailable.");
                throw new InvalidOperationException(
                    "FFmpeg is not available on this server, so custom voices cannot be saved.");
            }

            string stderr;
            try
            {
                var stderrTask = process.StandardError.ReadToEndAsync(timeoutCts.Token);
                await process.WaitForExitAsync(timeoutCts.Token);
                stderr = await stderrTask;
            }
            catch (OperationCanceledException)
            {
                TryKill(process);
                if (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }

                throw new ArgumentException("Converting the recording took too long. Try a shorter file.");
            }

            if (process.ExitCode != 0)
            {
                logger.LogDebug("Radio DJ custom voice conversion failed: {Error}", stderr.Trim());
                throw new ArgumentException(
                    "Could not read that audio file. Upload a WAV, MP3, M4A, FLAC or OGG recording.");
            }

            var output = new FileInfo(outputPath);
            if (!output.Exists || output.Length == 0 || output.Length > MaxUploadBytes)
            {
                throw new ArgumentException(
                    "Could not read that audio file. Upload a WAV, MP3, M4A, FLAC or OGG recording.");
            }

            var bytes = await File.ReadAllBytesAsync(outputPath, cancellationToken);
            var duration = ReadWavDuration(bytes);
            if (duration is null || duration < MinSeconds)
            {
                throw new ArgumentException(
                    $"The recording is too short. Upload at least {MinSeconds:0} seconds of speech.");
            }

            return (bytes, Math.Min(duration.Value, MaxSeconds));
        }
        finally
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch
            {
                // Temporary cleanup must never fail the upload.
            }
        }
    }

    private static string NormalizeTranscript(string? value)
    {
        var raw = value?.Trim() ?? string.Empty;
        return raw.Length == 0
            ? string.Empty
            : string.Join(' ', raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // The process may have exited between the check and the kill.
        }
    }

    private static double? ReadWavDuration(byte[] bytes)
    {
        if (bytes.Length < 44
            || bytes[0] != 'R'
            || bytes[1] != 'I'
            || bytes[2] != 'F'
            || bytes[3] != 'F'
            || bytes[8] != 'W'
            || bytes[9] != 'A'
            || bytes[10] != 'V'
            || bytes[11] != 'E')
        {
            return null;
        }

        int? channels = null;
        int? sampleRate = null;
        int? bitsPerSample = null;
        var offset = 12;
        while (offset + 8 <= bytes.Length)
        {
            var chunkId = Encoding.ASCII.GetString(bytes, offset, 4);
            var chunkSize = BitConverter.ToInt32(bytes, offset + 4);
            if (chunkSize < 0)
            {
                return null;
            }

            var payloadStart = offset + 8;
            if (chunkId == "fmt " && chunkSize >= 16 && payloadStart + 16 <= bytes.Length)
            {
                channels = BitConverter.ToInt16(bytes, payloadStart + 2);
                sampleRate = BitConverter.ToInt32(bytes, payloadStart + 4);
                bitsPerSample = BitConverter.ToInt16(bytes, payloadStart + 14);
            }
            else if (chunkId == "data")
            {
                if (channels is not > 0 || sampleRate is not > 0 || bitsPerSample is not > 0)
                {
                    return null;
                }

                var available = Math.Min(chunkSize, bytes.Length - payloadStart);
                var bytesPerFrame = channels.Value * (bitsPerSample.Value / 8);
                return bytesPerFrame <= 0
                    ? null
                    : available / (double)(sampleRate.Value * bytesPerFrame);
            }

            offset = payloadStart + chunkSize + (chunkSize & 1);
        }

        return null;
    }
}
