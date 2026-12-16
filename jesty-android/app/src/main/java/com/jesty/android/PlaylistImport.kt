package com.jesty.android

import kotlinx.serialization.Serializable
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import java.net.URLDecoder
import java.text.Normalizer
import java.util.Locale

@Serializable
data class PlaylistExportEntry(val title: String, val artist: String? = null, val album: String? = null)

@Serializable
data class PlaylistExportFile(val name: String, val songs: List<PlaylistExportEntry>)

data class PlaylistFileEntry(val title: String, val artist: String? = null, val album: String? = null)
data class ParsedPlaylistFile(val name: String, val songs: List<PlaylistFileEntry>)
data class PlaylistFileMatch(val songs: List<Song>, val missing: List<PlaylistFileEntry>)

private val audioExtensions = setOf(
    "mp3", "flac", "m4a", "aac", "ogg", "opus", "wav", "wma", "aiff", "aif", "ape", "alac", "mp4",
)

private fun cleanEntry(value: String?): String? =
    value?.trim()?.takeIf { it.isNotEmpty() }

private fun normalizeTitle(value: String): String {
    val folded = Normalizer.normalize(value, Normalizer.Form.NFD)
        .replace(Regex("\\p{M}+"), "")
        .lowercase(Locale.ROOT)
    return folded.replace(Regex("[^a-z0-9]+"), " ").trim()
}

private fun entryFromDisplay(display: String): PlaylistFileEntry? {
    val trimmed = display.trim()
    if (trimmed.isEmpty()) return null
    val parts = trimmed.split(" - ").map { it.trim() }.filter { it.isNotEmpty() }
    if (parts.size >= 2) {
        return PlaylistFileEntry(
            title = parts.drop(1).joinToString(" - "),
            artist = parts.first(),
        )
    }
    return PlaylistFileEntry(title = trimmed)
}

private fun entryFromPath(line: String): PlaylistFileEntry? {
    var name = line.trim()
    if (name.isEmpty()) return null
    val cut = name.indexOfFirst { it == '?' || it == '#' }
    if (cut >= 0) name = name.substring(0, cut)
    name = name.substringAfterLast('/').substringAfterLast('\\')
    name = try {
        URLDecoder.decode(name, "UTF-8")
    } catch (_: Exception) {
        name
    }
    val dot = name.lastIndexOf('.')
    if (dot > 0) {
        val extension = name.substring(dot + 1).lowercase(Locale.ROOT)
        if (extension in audioExtensions) name = name.substring(0, dot)
    }
    name = name.replace(Regex("^[0-9]+\\s*[-._]\\s*"), "").trim()
    return entryFromDisplay(name)
}

private fun headerKey(value: String): String =
    value.lowercase(Locale.ROOT)
        .split(Regex("[^a-z0-9]+"))
        .filter { it.isNotEmpty() }
        .joinToString(" ")

private fun parseDelimitedRows(text: String, delimiter: Char): List<List<String>> {
    val rows = mutableListOf<List<String>>()
    var row = mutableListOf<String>()
    val field = StringBuilder()
    var quoted = false
    var index = 0
    while (index < text.length) {
        val character = text[index]
        if (quoted) {
            if (character == '"') {
                if (index + 1 < text.length && text[index + 1] == '"') {
                    field.append('"')
                    index++
                } else {
                    quoted = false
                }
            } else {
                field.append(character)
            }
        } else if (character == '"') {
            quoted = true
        } else if (character == delimiter) {
            row.add(field.toString())
            field.clear()
        } else if (character == '\n' || character == '\r') {
            if (character == '\r' && index + 1 < text.length && text[index + 1] == '\n') index++
            row.add(field.toString())
            field.clear()
            if (row.any { it.isNotBlank() }) rows.add(row)
            row = mutableListOf()
        } else {
            field.append(character)
        }
        index++
    }
    row.add(field.toString())
    if (row.any { it.isNotBlank() }) rows.add(row)
    return rows
}

private fun parseCsv(text: String, fallbackName: String): ParsedPlaylistFile? {
    val firstLine = text.lineSequence().firstOrNull { it.isNotBlank() } ?: return null
    val delimiter = when {
        firstLine.contains(',') -> ','
        firstLine.contains(';') -> ';'
        firstLine.contains('\t') -> '\t'
        else -> return null
    }
    val rows = parseDelimitedRows(text, delimiter)
    val headerRow = rows.firstOrNull() ?: return null
    val header = headerRow.map { headerKey(it) }
    val titleHeaders = setOf("track name", "title", "song", "song title", "track", "name")
    val artistHeaders = setOf("artist name s", "artist names", "artist name", "artists", "artist s", "artist")
    val albumHeaders = setOf("album name", "album", "release name", "release")
    val titleIndex = header.indexOfFirst { it in titleHeaders }
    if (titleIndex < 0) return null
    val artistIndex = header.indexOfFirst { it in artistHeaders }
    val albumIndex = header.indexOfFirst { it in albumHeaders }
    val entries = mutableListOf<PlaylistFileEntry>()
    for (row in rows.drop(1)) {
        if (titleIndex >= row.size) continue
        val title = cleanEntry(row[titleIndex]) ?: continue
        val artist = artistIndex.takeIf { it >= 0 && it < row.size }?.let { cleanEntry(row[it]) }
        val album = albumIndex.takeIf { it >= 0 && it < row.size }?.let { cleanEntry(row[it]) }
        entries.add(PlaylistFileEntry(title, artist, album))
    }
    if (entries.isEmpty()) return null
    return ParsedPlaylistFile(fallbackName, entries)
}

private fun parseM3u(text: String, fallbackName: String): ParsedPlaylistFile {
    val entries = mutableListOf<PlaylistFileEntry>()
    var name = fallbackName
    var pending: PlaylistFileEntry? = null
    fun pushPending() {
        pending?.let { entries.add(it) }
        pending = null
    }
    for (rawLine in text.lines()) {
        val line = rawLine.trim()
        if (line.isEmpty()) continue
        if (line.startsWith("#")) {
            if (line.uppercase(Locale.ROOT).startsWith("#PLAYLIST:")) {
                cleanEntry(line.removePrefix("#PLAYLIST:").let { line.substring("#PLAYLIST:".length) })?.let { name = it }
            } else if (line.uppercase(Locale.ROOT).startsWith("#EXTINF:")) {
                pushPending()
                val body = line.substring("#EXTINF:".length)
                val comma = body.indexOf(',')
                val display = if (comma >= 0) {
                    body.substring(comma + 1)
                } else {
                    body.replace(Regex("^-?[0-9]+(?:\\.[0-9]+)?\\s*"), "")
                }
                pending = entryFromDisplay(display)
            }
            continue
        }
        val current = pending
        if (current != null) {
            if (current.artist == null || current.album == null) {
                val fromPath = entryFromPath(line)
                pending = PlaylistFileEntry(
                    title = current.title.ifEmpty { fromPath?.title ?: current.title },
                    artist = current.artist ?: fromPath?.artist,
                    album = current.album,
                )
            }
            pushPending()
            continue
        }
        entryFromPath(line)?.let { entries.add(it) }
    }
    pushPending()
    return ParsedPlaylistFile(name, entries)
}

private data class PlsRecord(
    var file: String? = null,
    var title: String? = null,
    var artist: String? = null,
    var album: String? = null,
)

private fun parsePls(text: String, fallbackName: String): ParsedPlaylistFile {
    val records = sortedMapOf<Int, PlsRecord>()
    var inPlaylist = false
    for (rawLine in text.lines()) {
        val line = rawLine.trim()
        if (line.isEmpty() || line.startsWith(";") || line.startsWith("#")) continue
        if (line.startsWith("[") && line.endsWith("]")) {
            inPlaylist = line.equals("[playlist]", ignoreCase = true)
            continue
        }
        if (!inPlaylist) continue
        val equals = line.indexOf('=')
        if (equals < 0) continue
        val key = line.substring(0, equals).trim().lowercase(Locale.ROOT)
        val value = line.substring(equals + 1).trim()
        val field = key.takeWhile { !it.isDigit() }
        val digits = key.dropWhile { !it.isDigit() }
        val index = digits.toIntOrNull() ?: continue
        if (field !in setOf("file", "title", "artist", "album")) continue
        val record = records.getOrPut(index) { PlsRecord() }
        when (field) {
            "file" -> record.file = value
            "title" -> record.title = value
            "artist" -> record.artist = value
            "album" -> record.album = value
        }
    }
    val entries = mutableListOf<PlaylistFileEntry>()
    for (record in records.values) {
        val derived = if (record.title == null) record.file?.let { entryFromPath(it) } else null
        val title = cleanEntry(record.title) ?: derived?.title ?: continue
        var artist = cleanEntry(record.artist) ?: derived?.artist
        var finalTitle = title
        if (artist == null) {
            val split = entryFromDisplay(title)
            if (split?.artist != null) {
                artist = split.artist
                finalTitle = split.title
            }
        }
        entries.add(PlaylistFileEntry(finalTitle, artist, cleanEntry(record.album)))
    }
    return ParsedPlaylistFile(fallbackName, entries)
}

private fun parseJsonFile(raw: String, fallbackName: String): ParsedPlaylistFile? {
    return try {
        val element: JsonElement = JestyJson.parseToJsonElement(raw)
        val record: JsonObject = when (element) {
            is JsonObject -> element
            is JsonArray -> JsonObject(mapOf("songs" to element))
            else -> return null
        }
        val songsArray = (record["songs"] as? JsonArray) ?: return null
        val entries = mutableListOf<PlaylistFileEntry>()
        for (item in songsArray) {
            when (item) {
                is JsonPrimitive -> cleanEntry(item.contentOrNull)?.let { entries.add(PlaylistFileEntry(it)) }
                is JsonObject -> {
                    val title = cleanEntry(item["title"]?.jsonPrimitive?.contentOrNull) ?: continue
                    entries.add(
                        PlaylistFileEntry(
                            title = title,
                            artist = cleanEntry(item["artist"]?.jsonPrimitive?.contentOrNull),
                            album = cleanEntry(item["album"]?.jsonPrimitive?.contentOrNull),
                        )
                    )
                }
                else -> Unit
            }
        }
        if (entries.isEmpty()) return null
        ParsedPlaylistFile(
            name = cleanEntry(record["name"]?.jsonPrimitive?.contentOrNull) ?: fallbackName,
            songs = entries,
        )
    } catch (_: Exception) {
        null
    }
}

fun parsePlaylistFile(text: String, fallbackName: String): Result<ParsedPlaylistFile> {
    val raw = text.replace("\uFEFF", "").trim()
    if (raw.isEmpty()) return Result.failure(IllegalArgumentException("That file is empty."))
    if (raw.lines().any { it.trim().equals("[playlist]", ignoreCase = true) }) {
        val parsed = parsePls(raw, fallbackName)
        return if (parsed.songs.isEmpty()) Result.failure(IllegalArgumentException("No songs found in that file.")) else Result.success(parsed)
    }
    if (raw.startsWith("{") || raw.startsWith("[")) {
        parseJsonFile(raw, fallbackName)?.let { parsed ->
            return Result.success(parsed)
        }
    }
    if (raw.lines().any { line ->
            val trimmed = line.trim().uppercase(Locale.ROOT)
            trimmed.startsWith("#EXTM3U") || trimmed.startsWith("#EXTINF:")
        }
    ) {
        val parsed = parseM3u(raw, fallbackName)
        return if (parsed.songs.isEmpty()) Result.failure(IllegalArgumentException("No songs found in that file.")) else Result.success(parsed)
    }
    parseCsv(raw, fallbackName)?.let { return Result.success(it) }

    val entries = mutableListOf<PlaylistFileEntry>()
    for (line in raw.lines()) {
        val trimmed = line.trim()
        if (trimmed.isEmpty()) continue
        entryFromDisplay(trimmed)?.let { entries.add(it) }
    }
    if (entries.isEmpty()) return Result.failure(IllegalArgumentException("No songs found in that file."))
    return Result.success(ParsedPlaylistFile(fallbackName, entries))
}

fun matchPlaylistFile(file: ParsedPlaylistFile, library: List<Song>): PlaylistFileMatch {
    fun pairKey(title: String, artist: String?): String = "${normalizeTitle(title)}|${normalizeTitle(artist.orEmpty())}"
    val byPair = mutableMapOf<String, Song>()
    val byTitle = mutableMapOf<String, MutableList<Song>>()
    for (song in library) {
        val key = pairKey(song.title, song.artist)
        byPair.putIfAbsent(key, song)
        byTitle.getOrPut(normalizeTitle(song.title)) { mutableListOf() }.add(song)
    }
    val songs = mutableListOf<Song>()
    val missing = mutableListOf<PlaylistFileEntry>()
    for (entry in file.songs) {
        var match = byPair[pairKey(entry.title, entry.artist)]
        if (match == null && entry.artist != null && entry.album == null) {
            match = byPair[pairKey(entry.artist, entry.title)]
        }
        if (match == null && entry.artist == null) {
            val candidates = byTitle[normalizeTitle(entry.title)].orEmpty()
            if (candidates.size == 1) match = candidates.first()
        }
        if (match != null) songs.add(match) else missing.add(entry)
    }
    return PlaylistFileMatch(songs, missing)
}
