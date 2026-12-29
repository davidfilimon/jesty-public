using Jesty.Music.Api.Contracts;
using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Jesty.Music.Api.Services;

public sealed class SongEditor(MusicDbContext database, SongFileOrganizer organizer)
{
    public async Task<Song?> UpdateAsync(
        Guid songId,
        UpdateSongRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request is null)
        {
            throw new ArgumentException("Song details are required.");
        }

        var title = Clean(request.Title, "Title", required: true)!;
        var artist = Clean(request.Artist, "Artist", required: false);
        var album = Clean(request.Album, "Album", required: false);
        var genre = Clean(request.Genre, "Genre", required: false, maxLength: 100);
        var country = request.Country is null || string.IsNullOrWhiteSpace(request.Country)
            ? null
            : OriginFamilies.NormalizeCountry(request.Country);
        if (request.Country is not null
            && !string.IsNullOrWhiteSpace(request.Country)
            && country is null)
        {
            throw new ArgumentException("Country must be a two-letter code such as RO.");
        }

        if (request.Year is { } year && year is < 1 or > 3000)
        {
            throw new ArgumentException("Year must be between 1 and 3000.");
        }

        // A hand edit may move the file, and the scanner walks the same folders.
        // Hold the library gate so a rescan cannot index the old path while the
        // move is still uncommitted.
        await LibrarySync.Gate.WaitAsync(cancellationToken);
        try
        {
            var song = await database.Songs.SingleOrDefaultAsync(
                item => item.Id == songId,
                cancellationToken);
            if (song is null)
            {
                return null;
            }

            var albumChanged = !string.Equals(
                song.Album?.Trim(),
                album?.Trim(),
                StringComparison.OrdinalIgnoreCase);
            var originalPath = song.FilePath;

            song.Title = title;
            song.Artist = artist;
            song.Album = album;
            song.AlbumFromTags = true;
            song.Genre = genre;
            song.GenreFromTags = true;
            song.Country = country;
            song.Year = request.Year;
            // Keeps later library scans from overwriting what the user typed.
            song.MetadataEdited = true;
            song.MetadataUpdatedAt = DateTimeOffset.UtcNow;
            // A hand edit may change what Deezer should search for, so let the next
            // lookup try this song again.
            song.MetadataLookupAt = null;

            // Picking an album is an explicit choice, so the file follows the album
            // into <Music:Root>/<album> even when it sat in a folder of its own.
            // The move is best-effort: a missing file or a name collision must not
            // block the metadata edit, the organizer just leaves it in place.
            if (albumChanged && album is not null)
            {
                organizer.MoveIntoAlbumFolder(song, album, [], anyFolder: true);
            }

            try
            {
                await database.SaveChangesAsync(cancellationToken);
            }
            catch
            {
                // Keep the row and the file on disk pointing at the same path.
                organizer.MoveBack(song, originalPath);
                throw;
            }

            return song;
        }
        finally
        {
            LibrarySync.Gate.Release();
        }
    }

    private static string? Clean(
        string? value,
        string field,
        bool required,
        int maxLength = 300)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            if (required)
            {
                throw new ArgumentException($"{field} is required.");
            }

            return null;
        }

        if (trimmed.Length > maxLength || trimmed.Any(char.IsControl))
        {
            throw new ArgumentException($"{field} must be at most {maxLength} characters without control characters.");
        }

        return trimmed;
    }
}
