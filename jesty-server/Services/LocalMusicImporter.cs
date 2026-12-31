using Jesty.Music.Api.Contracts;

namespace Jesty.Music.Api.Services;

public sealed record LocalAudioUpload(string FileName, long Length, Stream Content);

public sealed class LocalMusicImporter(
    IConfiguration configuration,
    IHostEnvironment environment,
    LocalMusicScanner scanner,
    ILogger<LocalMusicImporter> logger,
    AudioAnalysisService? analysis = null,
    GenreLookupService? genres = null,
    ISyncDiskSpace? diskSpace = null)
{
    private const long MaximumFileSizeBytes = 250_000_000;
    private const long MinimumFreeSpaceHeadroomBytes = 16L * 1024 * 1024;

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

        var validatedFiles = new List<ValidatedUpload>(uploads.Count);
        foreach (var upload in uploads)
        {
            validatedFiles.Add(await ValidateUploadAsync(upload, cancellationToken));
        }

        var configuredRoot = configuration["Music:Root"] ?? "music";
        var root = Path.GetFullPath(configuredRoot, environment.ContentRootPath);
        Directory.CreateDirectory(root);
        if (diskSpace is not null)
        {
            var totalBytes = validatedFiles.Sum(file => file.Length);
            var available = diskSpace.AvailableBytes(root);
            if (totalBytes > long.MaxValue - MinimumFreeSpaceHeadroomBytes
                || totalBytes + MinimumFreeSpaceHeadroomBytes > available)
            {
                throw new ArgumentException("There is not enough free space for these audio files.");
            }
        }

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
            // New files get their audio features and metadata without the admin
            // pressing a button; the follow-up is shared with every other scan.
            LibraryScanFollowUp.Request(result, analysis, genres);
            return result;
        }
        finally
        {
            LibrarySync.Gate.Release();
        }
    }

    private static async Task<ValidatedUpload> ValidateUploadAsync(
        LocalAudioUpload upload,
        CancellationToken cancellationToken)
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

        var header = new byte[12];
        var headerLength = 0;
        while (headerLength < header.Length)
        {
            var read = await upload.Content.ReadAsync(
                header.AsMemory(headerLength, header.Length - headerLength),
                cancellationToken);
            if (read == 0)
            {
                break;
            }

            headerLength += read;
        }

        if (!HasValidSignature(extension, header.AsSpan(0, headerLength)))
        {
            throw new ArgumentException(
                $"'{fileName}' does not look like a valid {extension.TrimStart('.').ToUpperInvariant()} audio file.");
        }

        var content = new PrefixStream(header.AsMemory(0, headerLength), upload.Content);
        return new ValidatedUpload(fileName, upload.Length, content);
    }

    private static bool HasValidSignature(string extension, ReadOnlySpan<byte> header) =>
        extension.ToLowerInvariant() switch
        {
            ".wav" => header.Length >= 12
                && header[..4].SequenceEqual("RIFF"u8)
                && header[8..12].SequenceEqual("WAVE"u8),
            ".flac" => header.Length >= 4 && header[..4].SequenceEqual("fLaC"u8),
            ".ogg" or ".opus" => header.Length >= 4 && header[..4].SequenceEqual("OggS"u8),
            ".mp3" => header.Length >= 3
                && (header[..3].SequenceEqual("ID3"u8)
                    || (header[0] == 0xFF && (header[1] & 0xE0) == 0xE0)),
            ".aac" => header.Length >= 3
                && (header[..3].SequenceEqual("ID3"u8)
                    || (header[0] == 0xFF && (header[1] & 0xF0) == 0xF0)),
            ".m4a" => header.Length >= 8 && header[4..8].SequenceEqual("ftyp"u8),
            _ => false
        };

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

    private sealed record ValidatedUpload(string FileName, long Length, Stream Content);

    /// <summary>Replays the bytes read for signature validation before the rest of the upload.</summary>
    private sealed class PrefixStream(ReadOnlyMemory<byte> prefix, Stream inner) : Stream
    {
        private int offset;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) =>
            Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            var copied = 0;
            if (offset < prefix.Length)
            {
                copied = Math.Min(buffer.Length, prefix.Length - offset);
                prefix.Span.Slice(offset, copied).CopyTo(buffer);
                offset += copied;
            }

            if (copied == buffer.Length)
            {
                return copied;
            }

            return copied + inner.Read(buffer[copied..]);
        }

        public override async ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            var copied = 0;
            if (offset < prefix.Length)
            {
                copied = Math.Min(buffer.Length, prefix.Length - offset);
                prefix.Span.Slice(offset, copied).CopyTo(buffer.Span);
                offset += copied;
            }

            if (copied == buffer.Length)
            {
                return copied;
            }

            return copied + await inner.ReadAsync(buffer[copied..], cancellationToken);
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
