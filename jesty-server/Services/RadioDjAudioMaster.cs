using System.ComponentModel;
using System.Diagnostics;

namespace Jesty.Music.Api.Services;

/// <summary>
/// Broadcast-style clean-up of synthesized Radio DJ clips. FFmpeg is already a
/// dependency of the server for audio analysis; when it is missing the original
/// clip is used so Radio DJ keeps working.
/// </summary>
internal static class RadioDjAudioMaster
{
    private const int MaxMasteredBytes = 8 * 1024 * 1024;
    private static readonly TimeSpan MasteringTimeout = TimeSpan.FromSeconds(15);

    // Trim leading/trailing silence, clean rumble and low-mids, add FM warmth,
    // lift presence, tame the synthetic 6.5 kHz sibilance, level the voice,
    // normalise to -16 LUFS, then fade the last syllable into a short natural
    // post-roll. The fade prevents the sentence ending on a hard cutoff/click,
    // and the silence gives the browser time to drain its Web Audio buffer
    // before the context is closed.
    private const string FilterChain =
        "silenceremove=start_periods=1:start_duration=0.05:start_threshold=-50dB," +
        "areverse,silenceremove=start_periods=1:start_duration=0.05:start_threshold=-50dB,areverse," +
        "highpass=f=85," +
        "equalizer=f=165:t=q:w=1:g=1.5," +
        "equalizer=f=300:t=q:w=1:g=-1.5," +
        "equalizer=f=3200:t=q:w=0.9:g=2," +
        "equalizer=f=6500:t=q:w=1:g=-1.5," +
        "acompressor=threshold=-18dB:ratio=4:attack=5:release=120:makeup=2," +
        "loudnorm=I=-16:TP=-1.5:LRA=11," +
        "afade=t=in:st=0:d=0.06," +
        "areverse,afade=t=in:st=0:d=0.08,areverse," +
        "adelay=120:all=1," +
        "apad=pad_dur=0.28";

    public static async Task<byte[]?> TryMasterAsync(
        byte[] input,
        string? ffmpegPath,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        if (!LooksLikeWav(input))
        {
            return null;
        }

        var executable = string.IsNullOrWhiteSpace(ffmpegPath) ? "ffmpeg" : ffmpegPath.Trim();
        var directory = Path.Combine(
            Path.GetTempPath(),
            "jesty-radio-dj",
            Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(directory);
            var inputPath = Path.Combine(directory, "input.wav");
            var outputPath = Path.Combine(directory, "output.wav");
            await File.WriteAllBytesAsync(inputPath, input, cancellationToken);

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
                "-i", inputPath,
                "-af", FilterChain,
                "-ar", "48000",
                "-ac", "1",
                "-c:a", "pcm_s16le",
                outputPath,
            })
            {
                startInfo.ArgumentList.Add(argument);
            }

            using var process = new Process { StartInfo = startInfo };
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(MasteringTimeout);
            try
            {
                process.Start();
            }
            catch (Exception exception) when (
                exception is Win32Exception or FileNotFoundException or InvalidOperationException)
            {
                logger.LogDebug(exception, "Radio DJ audio mastering skipped: FFmpeg is unavailable.");
                return null;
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

                logger.LogWarning("Radio DJ audio mastering timed out after {Seconds}s.", MasteringTimeout.TotalSeconds);
                return null;
            }

            if (process.ExitCode != 0)
            {
                logger.LogWarning(
                    "Radio DJ audio mastering failed (exit {ExitCode}): {Error}",
                    process.ExitCode,
                    stderr.Trim());
                return null;
            }

            var output = new FileInfo(outputPath);
            if (!output.Exists || output.Length == 0 || output.Length > MaxMasteredBytes)
            {
                return null;
            }

            return await File.ReadAllBytesAsync(outputPath, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Radio DJ audio mastering failed; using the raw TTS clip.");
            return null;
        }
        finally
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch
            {
                // Temporary cleanup must never fail the clip request.
            }
        }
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

    private static bool LooksLikeWav(byte[] bytes) =>
        bytes.Length > 44
        && bytes[0] == 'R'
        && bytes[1] == 'I'
        && bytes[2] == 'F'
        && bytes[3] == 'F'
        && bytes[8] == 'W'
        && bytes[9] == 'A'
        && bytes[10] == 'V'
        && bytes[11] == 'E';
}
