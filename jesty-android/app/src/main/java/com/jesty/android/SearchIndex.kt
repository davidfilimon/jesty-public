package com.jesty.android

import java.text.Normalizer

/// Lowercased search fields for one song, built once per library change so a
/// keystroke never allocates or lowercases thousands of strings on the UI thread.
data class SongSearchEntry(
    val song: Song,
    val titleKey: String,
    val artistKey: String,
    val albumKey: String,
    val titleSearch: String,
    val artistSearch: String,
    val albumSearch: String,
    val haystack: String,
    val broadHaystack: String,
)

data class SongSearchQuery(
    val normalized: String,
    val tokens: List<String>,
) {
    val isEmpty: Boolean get() = tokens.isEmpty()
}

private val combiningMarks = Regex("\\p{M}+")
private val punctuation = Regex("[^\\p{L}\\p{N}\\s]+")
private val whitespace = Regex("\\s+")

/// Folds accents and drops punctuation without splitting words, so "wouldn't"
/// matches "wouldnt" and "Hello, World!" matches "hello world". It also treats
/// "feat"/"ft" as the same credit marker and splits a query into words that
/// can come from different fields.
fun normalizeSearchText(value: String): String {
    val base = Normalizer.normalize(value, Normalizer.Form.NFD)
        .replace(combiningMarks, "")
        .lowercase()
        .replace(punctuation, "")
        .replace(whitespace, " ")
        .trim()
    if (base.isEmpty()) return ""
    return base.split(' ')
        .flatMap { token ->
            when (token) {
                "feat", "ft", "featuring" -> listOf("feat", "ft")
                else -> listOf(token)
            }
        }
        .joinToString(" ")
}

fun searchTokens(query: String): List<String> {
    val normalized = normalizeSearchText(query)
    return if (normalized.isEmpty()) emptyList() else normalized.split(' ')
}

fun prepareSearchQuery(query: String): SongSearchQuery =
    SongSearchQuery(normalizeSearchText(query), searchTokens(query))

fun matchesSongSearch(haystack: String, tokens: List<String>): Boolean =
    tokens.isEmpty() || tokens.all { haystack.contains(it) }

private fun wordScore(field: String, token: String): Int {
    if (field.isEmpty()) return 0
    if (field == token) return 4
    if (field.split(' ').any { it.startsWith(token) }) return 2
    return if (field.contains(token)) 1 else 0
}

private fun scoreSongSearch(
    title: String,
    artist: String,
    album: String,
    haystack: String,
    query: SongSearchQuery,
): Int {
    if (query.tokens.isEmpty()) return 1
    if (!matchesSongSearch(haystack, query.tokens)) return 0

    var score = 1
    score += when {
        title == query.normalized -> 120
        title.startsWith(query.normalized) -> 85
        title.contains(query.normalized) -> 60
        else -> 0
    }
    score += when {
        artist == query.normalized -> 70
        artist.startsWith(query.normalized) -> 40
        artist.contains(query.normalized) -> 30
        query.tokens.all { artist.contains(it) } -> 25
        else -> 0
    }
    score += when {
        album == query.normalized -> 30
        album.contains(query.normalized) -> 15
        else -> 0
    }
    for (token in query.tokens) {
        score += wordScore(title, token) * 6
        score += wordScore(artist, token) * 4
        score += wordScore(album, token) * 2
    }
    return score
}

fun scoreSongSearch(entry: SongSearchEntry, query: SongSearchQuery): Int =
    scoreSongSearch(entry.titleSearch, entry.artistSearch, entry.albumSearch, entry.haystack, query)

fun scoreSongSearch(song: Song, query: SongSearchQuery): Int =
    scoreSongSearch(
        normalizeSearchText(song.title),
        normalizeSearchText(song.artist.orEmpty()),
        normalizeSearchText(song.album.orEmpty()),
        searchTextForSong(song, broad = false),
        query,
    )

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
        titleSearch = title,
        artistSearch = artist,
        albumSearch = album,
        haystack = "$title $artist $album",
        broadHaystack = "$title $artist $album $genre $year",
    )
}
