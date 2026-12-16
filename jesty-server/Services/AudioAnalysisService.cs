using System.Diagnostics;
using System.Text.Json;
using Jesty.Music.Api.Contracts;
using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Jesty.Music.Api.Services;

/// <summary>
/// Runs the offline feature extractor over the music folder and stores the
/// result in <c>song_features</c>. One run at a time; progress is mirrored from
/// the script's <c>[jesty]</c> lines so the admin page can follow it.
/// </summary>
public sealed class AudioAnalysisService(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    IHostEnvironment environment,
    ILogger<AudioAnalysisService> logger)
{
    private const string ProgressPrefix = "[jesty] ";
    // Bump when the script starts emitting new features: cached rows from an older
    // version are re-analysed on the next run.
    private const string AnalyzerVersion = "3";
    private static readonly TimeSpan FinishedDisplayWindow = TimeSpan.FromSeconds(60);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly object _gate = new();
    private AnalysisJob? _current;
    private bool _pending;

    public AudioAnalysisStatus? GetCurrent()
    {
        lock (_gate)
        {
            if (_current is null)
            {
                return null;
            }

            var snapshot = _current.Snapshot();
            if (!snapshot.Running
                && snapshot.FinishedAt is { } finishedAt
                && DateTimeOffset.UtcNow - finishedAt > FinishedDisplayWindow)
            {
                _current = null;
                return null;
            }

            return snapshot;
        }
    }

    public bool TryStart(out AudioAnalysisStatus? status, out string? error)
    {
        lock (_gate)
        {
            if (_current is { Running: true })
            {
                status = _current.Snapshot();
                error = "An audio analysis is already running.";
                return false;
            }

            _pending = false;
            var job = new AnalysisJob(DateTimeOffset.UtcNow);
            _current = job;
            status = job.Snapshot();
            error = null;
            _ = Task.Run(() => RunAsync(job));
            return true;
        }
    }

    /// <summary>
    /// Stops the running analysis. A run that never answered, or whose python
    /// process is wedged, otherwise keeps refusing new runs forever.
    /// </summary>
    public bool TryCancel(out AudioAnalysisStatus? status, out string? error)
    {
        lock (_gate)
        {
            if (_current is not { Running: true } job)
            {
                status = _current?.Snapshot();
                error = "No audio analysis is running.";
                return false;
            }

            _pending = false;
            job.Cancelled = true;
            status = job.Snapshot();
            error = null;
            try
            {
                job.Process?.Kill(entireProcessTree: true);
            }
            catch (Exception killError)
                when (killError is InvalidOperationException or NotSupportedException)
            {
                // The process exited on its own between the request and the kill.
            }

            return true;
        }
    }

    /// <summary>
    /// Runs the analyser after an import without the admin pressing the button.
    /// If a run is already in progress, one more run is queued so tracks that
    /// arrived meanwhile are still covered.
    /// </summary>
    public void RequestRun()
    {
        lock (_gate)
        {
            if (_current is { Running: true })
            {
                _pending = true;
                return;
            }

            _pending = false;
            var job = new AnalysisJob(DateTimeOffset.UtcNow);
            _current = job;
            _ = Task.Run(() => RunAsync(job));
        }
    }

    private async Task RunAsync(AnalysisJob job)
    {
        var outputPath = Path.Combine(
            Path.GetTempPath(),
            $"jesty-features-{Guid.NewGuid():N}.json");
        string? existingPath = null;
        try
        {
            var root = ResolveMusicRoot();
            var script = ResolveScript();
            var inputs = await PrepareAnalysisAsync();
            existingPath = inputs.ExistingPath;
            var upToDate = inputs.UpToDate;
            if (job.Cancelled)
            {
                SetFinished(job, message: "The audio analysis was cancelled.");
                return;
            }
            var startInfo = new ProcessStartInfo(configuration["Analysis:Python"] ?? "python3")
            {
                WorkingDirectory = environment.ContentRootPath,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            startInfo.ArgumentList.Add("-u");
            startInfo.ArgumentList.Add(script);
            startInfo.ArgumentList.Add("--library");
            startInfo.ArgumentList.Add(root);
            startInfo.ArgumentList.Add("--output");
            startInfo.ArgumentList.Add(outputPath);
            startInfo.ArgumentList.Add("--max-seconds");
            startInfo.ArgumentList.Add(
                Math.Clamp(
                    int.TryParse(configuration["Analysis:MaxSeconds"], out var seconds) ? seconds : 120,
                    15,
                    600).ToString());
            if (existingPath is not null)
            {
                startInfo.ArgumentList.Add("--existing");
                startInfo.ArgumentList.Add(existingPath);
            }

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                SetFinished(job, message: "Could not start the audio analysis process.");
                return;
            }

            bool cancelled;
            lock (_gate)
            {
                // Assigning the process and reading the cancel flag under the same
                // lock as TryCancel closes the window where a cancel between Start
                // and assignment saw no process to kill.
                job.Process = process;
                cancelled = job.Cancelled;
            }

            if (cancelled)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (Exception killError)
                    when (killError is InvalidOperationException or NotSupportedException)
                {
                    // Already gone.
                }
            }

            var errorLines = new List<string>();
            async Task ReadStderrAsync()
            {
                while (await process.StandardError.ReadLineAsync() is { } line)
                {
                    if (line.StartsWith(ProgressPrefix, StringComparison.Ordinal))
                    {
                        TryReadProgress(job, line[ProgressPrefix.Length..]);
                    }
                    else if (!string.IsNullOrWhiteSpace(line))
                    {
                        lock (errorLines)
                        {
                            errorLines.Add(line);
                            if (errorLines.Count > 30)
                            {
                                errorLines.RemoveAt(0);
                            }
                        }
                    }
                }
            }

            // Drain stdout so a chatty decoder cannot block the process.
            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = ReadStderrAsync();

            // A stuck ffmpeg would otherwise keep this job (and the analysis
            // queue) alive forever. The per-file timeout in the script is the
            // first line of defence; this is the backstop for the whole run.
            var timeoutSeconds = Math.Clamp(
                int.TryParse(configuration["Analysis:TimeoutSeconds"], out var configuredTimeout)
                    ? configuredTimeout
                    : 21_600,
                60,
                86_400);
            var timedOut = false;
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds)))
            {
                try
                {
                    await process.WaitForExitAsync(timeout.Token);
                }
                catch (OperationCanceledException)
                {
                    timedOut = true;
                    try
                    {
                        process.Kill(entireProcessTree: true);
                    }
                    catch (Exception killError) when (killError is InvalidOperationException or NotSupportedException)
                    {
                        // The process exited on its own between the timeout and the kill.
                    }
                }
            }

            try
            {
                await stdoutTask;
                await stderrTask;
            }
            catch (Exception drainError) when (drainError is ObjectDisposedException or InvalidOperationException)
            {
                // A killed process can close its pipes before the drains finish.
            }

            if (job.Cancelled)
            {
                var saved = await ImportPartialAsync(outputPath, job, inputs.SongIdsByPath);
                SetFinished(job, saved, message: saved > 0
                    ? $"Cancelled; saved {saved} analysed track{(saved == 1 ? string.Empty : "s")}."
                    : "The audio analysis was cancelled.");
                return;
            }

            if (timedOut)
            {
                var saved = await ImportPartialAsync(outputPath, job, inputs.SongIdsByPath);
                SetFinished(job, saved, message: saved > 0
                    ? $"Timed out; saved {saved} analysed track{(saved == 1 ? string.Empty : "s")}."
                    : "The audio analysis timed out and was stopped.");
                return;
            }

            if (process.ExitCode != 0)
            {
                string message;
                lock (errorLines)
                {
                    message = errorLines.LastOrDefault()
                        ?? "The audio analysis process failed.";
                }

                var saved = await ImportPartialAsync(outputPath, job, inputs.SongIdsByPath);
                if (saved > 0)
                {
                    message += $" Kept {saved} analysed track{(saved == 1 ? string.Empty : "s")}.";
                }

                SetFinished(job, saved, message: message);
                return;
            }

            var imported = await ImportAsync(outputPath, job, inputs.SongIdsByPath);
            SetFinished(
                job,
                imported,
                message: BuildFinishedMessage(imported, upToDate));
        }
        catch (Exception exception)
        {
            if (job.Cancelled)
            {
                SetFinished(job, message: "The audio analysis was cancelled.");
                return;
            }

            logger.LogWarning(exception, "Audio analysis failed.");
            SetFinished(job, message: exception.Message);
        }
        finally
        {
            foreach (var temporary in new[] { outputPath, existingPath })
            {
                try
                {
                    if (temporary is not null && File.Exists(temporary))
                    {
                        File.Delete(temporary);
                    }
                }
                catch (IOException)
                {
                    // A leftover temp file is harmless.
                }
            }

            AnalysisJob? next;
            lock (_gate)
            {
                next = _pending ? new AnalysisJob(DateTimeOffset.UtcNow) : null;
                _pending = false;
                if (next is not null)
                {
                    _current = next;
                }
            }

            if (next is not null)
            {
                _ = Task.Run(() => RunAsync(next));
            }
        }
    }

    private sealed record AnalysisInputs(
        string? ExistingPath,
        int UpToDate,
        IReadOnlyDictionary<string, Guid> SongIdsByPath);

    private static string BuildFinishedMessage(int imported, int upToDate)
    {
        if (imported > 0)
        {
            var tracks = imported == 1 ? "track" : "tracks";
            return upToDate > 0
                ? $"Analysed {imported} {tracks} ({upToDate} already up to date)."
                : $"Analysed {imported} {tracks}.";
        }

        if (upToDate > 0)
        {
            return $"Everything is already analysed ({upToDate} track{(upToDate == 1 ? string.Empty : "s")} up to date).";
        }

        return "Everything is already analysed.";
    }

    /// <summary>
    /// Writes the paths whose features are still current, so a second run only
    /// decodes new or changed files. A file counts as current when it was
    /// analysed after its last modification and with the same analyser version.
    /// Also snapshots the path → song id map: the metadata job can move files into
    /// album folders while the analyser runs, and the results still have to land
    /// on the right track instead of being dropped.
    /// </summary>
    private async Task<AnalysisInputs> PrepareAnalysisAsync()
    {
        using var scope = scopeFactory.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<MusicDbContext>();
        var songs = await database.Songs
            .AsNoTracking()
            .Select(song => new { song.Id, song.FilePath })
            .ToListAsync();
        var songIdsByPath = new Dictionary<string, Guid>(StringComparer.Ordinal);
        foreach (var song in songs)
        {
            songIdsByPath[Path.GetFullPath(song.FilePath)] = song.Id;
        }

        var paths = await database.SongFeatures
            .AsNoTracking()
            .Join(
                database.Songs,
                features => features.SongId,
                song => song.Id,
                (features, song) => new { song.FilePath, song.ModifiedAt, features.AnalyzedAt, features.AnalyzerVersion })
            .Where(item => item.AnalyzerVersion == AnalyzerVersion && item.AnalyzedAt >= item.ModifiedAt)
            .Select(item => item.FilePath)
            .ToListAsync();
        if (paths.Count == 0)
        {
            return new AnalysisInputs(null, 0, songIdsByPath);
        }

        var path = Path.Combine(
            Path.GetTempPath(),
            $"jesty-features-existing-{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(
            path,
            JsonSerializer.Serialize(new { paths }, JsonOptions));
        return new AnalysisInputs(path, paths.Count, songIdsByPath);
    }

    private async Task<int> ImportAsync(
        string outputPath,
        AnalysisJob job,
        IReadOnlyDictionary<string, Guid> startSongIds)
    {
        await using var stream = File.OpenRead(outputPath);
        var payload = await JsonSerializer.DeserializeAsync<AudioFeatureImport>(
            stream,
            JsonOptions);
        if (payload is null)
        {
            throw new InvalidOperationException("The analyser returned an empty result.");
        }

        using var scope = scopeFactory.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<MusicDbContext>();
        // Start map covers files that moved during the run (their old path is in
        // the analyser output); the current map covers files that moved before the
        // script walked the folder (their new path is in the output).
        var songsByPath = new Dictionary<string, Guid>(startSongIds, StringComparer.Ordinal);
        var songs = await database.Songs
            .AsNoTracking()
            .Select(song => new { song.Id, song.FilePath })
            .ToListAsync();
        foreach (var song in songs)
        {
            songsByPath[Path.GetFullPath(song.FilePath)] = song.Id;
        }
        var existing = await database.SongFeatures.ToDictionaryAsync(
            features => features.SongId);
        var now = DateTimeOffset.UtcNow;
        var imported = 0;
        var analyzedSongs = new HashSet<Guid>();

        foreach (var point in payload.Songs)
        {
            var path = Path.GetFullPath(point.FilePath);
            if (!songsByPath.TryGetValue(path, out var songId))
            {
                continue;
            }

            if (!existing.TryGetValue(songId, out var features))
            {
                features = new SongFeatures { SongId = songId };
                database.SongFeatures.Add(features);
                existing[songId] = features;
            }

            features.Bpm = point.Bpm is { } bpm && bpm is > 0 and < 400
                ? Math.Round(bpm, 1)
                : null;
            features.Energy = Clamp(point.Energy);
            features.Valence = Clamp(point.Valence);
            features.Danceability = Clamp(point.Danceability);
            features.Brightness = Clamp(point.Brightness);
            features.Acousticness = Clamp(point.Acousticness);
            features.MfccMean = Timbre(point.MfccMean);
            features.MfccStd = Timbre(point.MfccStd);
            features.IntegratedLoudness = Loudness(point.IntegratedLoudness);
            features.Peak = Peak(point.Peak);
            features.AnalyzedAt = now;
            features.AnalyzerVersion = AnalyzerVersion;
            imported++;
            analyzedSongs.Add(songId);
        }

        await database.SaveChangesAsync();
        lock (_gate)
        {
            job.Analyzed = analyzedSongs.Count;
        }
        return imported;
    }

    /// <summary>
    /// The script checkpoints its JSON while it runs, so a cancelled, timed-out
    /// or crashed run can still keep the tracks it already finished.
    /// </summary>
    private async Task<int> ImportPartialAsync(
        string outputPath,
        AnalysisJob job,
        IReadOnlyDictionary<string, Guid> songIdsByPath)
    {
        if (!File.Exists(outputPath))
        {
            return 0;
        }

        try
        {
            return await ImportAsync(outputPath, job, songIdsByPath);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Could not import the partial audio analysis.");
            return 0;
        }
    }

    private void TryReadProgress(AnalysisJob job, string json)
    {
        try
        {
            var progress = JsonSerializer.Deserialize<AnalysisProgress>(json, JsonOptions);
            if (progress is null)
            {
                return;
            }

            lock (_gate)
            {
                job.Processed = progress.Processed;
                job.Total = progress.Total;
            }
        }
        catch (JsonException)
        {
            // Ignore a malformed progress line; the exit code is authoritative.
        }
    }

    private void SetFinished(AnalysisJob job, int imported = 0, string? message = null)
    {
        lock (_gate)
        {
            job.Running = false;
            job.FinishedAt = DateTimeOffset.UtcNow;
            if (imported > 0)
            {
                job.Analyzed = imported;
            }
            job.Message = message ?? (job.Analyzed > 0
                ? $"Analyzed {job.Analyzed} track{(job.Analyzed == 1 ? string.Empty : "s")}."
                : "Everything is already analysed.");
        }
    }

    private string ResolveMusicRoot()
    {
        var configured = configuration["Music:Root"] ?? "music";
        return Path.GetFullPath(configured, environment.ContentRootPath);
    }

    private string ResolveScript()
    {
        var configured = configuration["Analysis:Script"] ?? "analyze-audio.py";
        return Path.IsPathRooted(configured)
            ? configured
            : Path.GetFullPath(configured, environment.ContentRootPath);
    }

    private static double Clamp(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0.5;

    /// <summary>Keeps a 13-coefficient timbre snapshot, dropping anything malformed.</summary>
    private static double[]? Timbre(double[]? values) =>
        values is { Length: 13 } && Array.TrueForAll(values, double.IsFinite) ? values : null;

    private static double? Loudness(double? value) =>
        value is { } loudness && double.IsFinite(loudness) && loudness is >= -70 and <= 0
            ? Math.Round(loudness, 2)
            : null;

    private static double? Peak(double? value) =>
        value is { } peak && double.IsFinite(peak) && peak is >= 0 and <= 4
            ? Math.Round(peak, 4)
            : null;

    private sealed record AnalysisProgress(int Processed, int Total);

    private sealed class AnalysisJob(DateTimeOffset startedAt)
    {
        public DateTimeOffset StartedAt { get; } = startedAt;
        public bool Running { get; set; } = true;
        /// <summary>The python process, once it starts, so a stuck run can be stopped.</summary>
        public Process? Process { get; set; }
        /// <summary>Set by <see cref="TryCancel"/>; the run turns this into its final message.</summary>
        public bool Cancelled { get; set; }
        public int Processed { get; set; }
        public int Total { get; set; }
        public int Analyzed { get; set; }
        public string? Message { get; set; }
        public DateTimeOffset? FinishedAt { get; set; }

        public AudioAnalysisStatus Snapshot() => new(
            Running,
            Processed,
            Total,
            Analyzed,
            Message,
            StartedAt,
            FinishedAt);
    }
}
