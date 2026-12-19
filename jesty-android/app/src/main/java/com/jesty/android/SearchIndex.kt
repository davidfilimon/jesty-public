package com.jesty.android

import java.text.Normalizer

/// Lowercased search fields for one song, built once per library change so a
/// keystroke never allocates or lowercases thousands of strings on the UI thread.
data class SongSearchEntry(
    val song: Song,
    val titleKey: String,
    val artistKey: String,
    val albumKey: String,
    val haystack: String,
    val broadHaystack: String,
)

private val combiningMarks = Regex("\\p{M}+")
private val nonAlphanumeric = Regex("[^\\p{L}\\p{N}]+")

/// Folds accents and punctuation so "Acasă" and "acasa" are the same word, and
/// splits a query into words that can come from different fields.
fun normalizeSearchText(value: String): String =
    Normalizer.normalize(value, Normalizer.Form.NFD)
        .replace(combiningMarks, "")
        .lowercase()
        .replace(nonAlphanumeric, " ")
        .trim()

fun searchTokens(query: String): List<String> =
    normalizeSearchText(query).split(' ').filter { it.isNotEmpty() }

fun matchesSongSearch(haystack: String, tokens: List<String>): Boolean =
    tokens.isEmpty() || tokens.all { haystack.contains(it) }

fun searchTextForSong(song: Song, broad: Boolean = true): String = normalizeSearchText(
    listOfNotNull(
        song.title,
        song.artist,
        song.album,
        if (broad) song.genre else null,
        if (broad) song.year?.toString() else null,
    ).joinToString(" "),
)

fun buildSongSearchIndex(songs: List<Song>): List<SongSearchEntry> = songs.map { song ->
    val title = normalizeSearchText(song.title)
    val artist = normalizeSearchText(song.artist.orEmpty())
    val album = normalizeSearchText(song.album.orEmpty())
    val genre = normalizeSearchText(song.genre.orEmpty())
    val year = song.year?.toString().orEmpty()
    SongSearchEntry(
        song = song,
        titleKey = song.title.lowercase(),
        artistKey = song.artist?.lowercase().orEmpty(),
        albumKey = song.album?.lowercase().orEmpty(),
        haystack = "$title $artist $album",
        broadHaystack = "$title $artist $album $genre $year",
    )
}
