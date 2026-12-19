package com.jesty.android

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

fun buildSongSearchIndex(songs: List<Song>): List<SongSearchEntry> = songs.map { song ->
    val title = song.title.lowercase()
    val artist = song.artist?.lowercase().orEmpty()
    val album = song.album?.lowercase().orEmpty()
    val genre = song.genre?.lowercase().orEmpty()
    val year = song.year?.toString().orEmpty()
    SongSearchEntry(
        song = song,
        titleKey = title,
        artistKey = artist,
        albumKey = album,
        haystack = "$title\n$artist\n$album",
        broadHaystack = "$title\n$artist\n$album\n$genre\n$year",
    )
}
