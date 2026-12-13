using Jesty.Music.Api.Contracts;

namespace Jesty.Music.Api.Services;

public sealed record LocalAudioUpload(string FileName, long Length, Stream Content);

public sealed class LocalMusicImporter(
    IConfiguration configuration,
    IHostEnvironment environment,
    LocalMusicScanner scanner,
    ILogger<LocalMusicImporter> logger,
    AudioAnalysisService? analysis = null,
    GenreLookupService? genres = null)
{
    private const long MaximumFileSizeBytes = 250_000_000;

    private static readonly HashSet<string> SupportedExtensions =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ".aac",
            ".flac",
            ".m4a",
            ".mp3",
            ".ogg",
            ".opus",
            ".wav"
        };

    public async Task<ScanResult> ImportAsync(
        IReadOnlyCollection<LocalAudioUpload> uploads,
        CancellationToken cancellationToken = default)
    {
        if (uploads.Count == 0)
        {
            throw new ArgumentException("Choose at least one audio file.", nameof(uploads));
        }

        var validatedFiles = uploads.Select(ValidateUpload).ToArray();
        var configuredRoot = configuration["Music:Root"] ?? "music";
        var root = Path.GetFullPath(configuredRoot, environment.ContentRootPath);
        Directory.CreateDirectory(root);

        await LibrarySync.Gate.WaitAsync(cancellationToken);
        try
        {
            foreach (var upload in validatedFiles)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await SaveWithoutOverwritingAsync(root, upload, cancellationToken);
            }

            // Only now that every file is fully written is the library scanned.
            // A scan failure leaves the valid uploads on disk for the next scan
            // instead of deleting media another owner may already have indexed.
            var result = await scanner.ScanIfCountChangedAsync(cancellationToken);
            // New files get their audio features without the admin pressing the button.
            analysis?.RequestRun();
            genres?.RequestRun();
            return result;
        }
        finally
        {
            LibrarySync.Gate.Release();
        }
    }

    private static ValidatedUpload ValidateUpload(LocalAudioUpload upload)
    {
        var fileName = Path.GetFileName(upload.FileName.Replace('\\', '/')).Trim();
        var extension = Path.GetExtension(fileName);
        if (string.IsNullOrWhiteSpace(fileName) || !SupportedExtensions.Contains(extension))
        {
            throw new ArgumentException("Choose supported audio files: WAV, MP3, FLAC, M4A, AAC, OGG, or OPUS.");
        }

        if (upload.Length <= 0 || upload.Length > MaximumFileSizeBytes)
        {
            throw new ArgumentException("Each audio file must be smaller than 250 MB.");
        }

        return new ValidatedUpload(fileName, upload.Content);
    }

    private async Task SaveWithoutOverwritingAsync(
        string root,
        ValidatedUpload upload,
        CancellationToken cancellationToken)
    {
        var extension = Path.GetExtension(upload.FileName);
        var name = Path.GetFileNameWithoutExtension(upload.FileName);

        for (var suffix = 0; suffix < 10_000; suffix++)
        {
            var fileName = suffix == 0 ? upload.FileName : $"{name} ({suffix}){extension}";
            var destination = Path.Combine(root, fileName);
            FileStream output;
            try
            {
                output = new FileStream(
                    destination,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    bufferSize: 81920,
                    useAsync: true);
            }
            catch (IOException) when (File.Exists(destination))
            {
                continue;
            }

            try
            {
                await using (output)
                {
                    await upload.Content.CopyToAsync(output, cancellationToken);
                }
            }
            catch
            {
                // Only the partial copy of this upload is removed; files that
                // were fully written earlier in the batch are left alone.
                try
                {
                    File.Delete(destination);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    logger.LogError(exception, "Could not remove incomplete imported audio file {AudioFile}.", destination);
                }

                throw;
            }

            return;
        }

        throw new IOException("Could not choose a unique name for the imported audio file.");
    }

    private sealed record ValidatedUpload(string FileName, Stream Content);
}
