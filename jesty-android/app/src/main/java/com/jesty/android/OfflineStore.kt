package com.jesty.android

import android.content.Context
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import kotlinx.serialization.encodeToString
import java.io.File

/// Stores downloaded playlists in app-private storage, one folder per account and
/// server so two accounts or servers never see each other's downloads. Files are
/// named after the song id, and an index JSON remembers which songs belong to
/// which playlist.
class OfflineStore(private val context: Context) {
    // The files map and index are touched from the main thread (UI, activation)
    // and from Dispatchers.IO (downloads). Guard the shared state.
    private val lock = Any()
    private var root: File = File(context.filesDir, "offline")
    private var indexFile: File = File(root, "index.json")
    private var accountKey: String? = null
    private var files: MutableMap<String, String> = mutableMapOf()
    private var generation = 0

    var playlists by mutableStateOf<List<OfflinePlaylistRecord>>(emptyList())
        private set
    var downloadingPlaylistId by mutableStateOf<String?>(null)
        private set
    var progressDone by mutableIntStateOf(0)
        private set
    var progressTotal by mutableIntStateOf(0)
        private set
    var errorMessage by mutableStateOf<String?>(null)
    var usageBytes by mutableStateOf(0L)
        private set
    var offlineMode by mutableStateOf(false)
        private set

    fun activate(userId: String, serverUrl: String) = synchronized(lock) {
        val host = serverUrl.substringAfter("://", serverUrl).substringBefore("/").substringBefore(":")
            .ifBlank { "server" }
        val key = ("$host-$userId").map { ch ->
            if (ch.isLetterOrDigit() || ch == '-' || ch == '.') ch else '_'
        }.joinToString("")
        if (accountKey == key) return@synchronized
        accountKey = key
        root = File(File(context.filesDir, "offline"), key)
        root.mkdirs()
        indexFile = File(root, "index.json")
        playlists = emptyList()
        files = mutableMapOf()
        generation++
        downloadingPlaylistId = null
        progressDone = 0
        progressTotal = 0
        load()
    }

    fun deactivate() = synchronized(lock) {
        generation++
        accountKey = null
        root = File(context.filesDir, "offline")
        indexFile = File(root, "index.json")
        playlists = emptyList()
        files = mutableMapOf()
        usageBytes = 0
        downloadingPlaylistId = null
        offlineMode = false
        errorMessage = null
    }

    fun currentGeneration(): Int = synchronized(lock) { generation }

    fun applyOfflineMode(value: Boolean) {
        offlineMode = value
    }

    private fun load() {
        if (!indexFile.exists()) {
            updateUsage()
            return
        }
        try {
            val stored = JestyJson.decodeFromString<OfflineStoredIndex>(indexFile.readText())
            playlists = stored.playlists
            files = stored.files.toMutableMap()
            // Drop files that disappeared from disk and rewrite the index so a
            // deleted cache does not keep promising tracks it no longer has.
            val before = files.size
            files.entries.removeAll { !File(it.value).exists() }
            if (files.size != before) persist()
        } catch (_: Exception) {
            playlists = emptyList()
            files = mutableMapOf()
        }
        updateUsage()
    }

    private fun persist() {
        try {
            root.mkdirs()
            indexFile.writeText(
                JestyJson.encodeToString(
                    OfflineStoredIndex(
                        playlists = playlists,
                        files = files.toMap(),
                    )
                )
            )
        } catch (error: Exception) {
            errorMessage = "Could not save downloads: ${error.message}"
        }
    }

    private fun updateUsage() {
        val dir = root
        usageBytes = if (dir.exists()) {
            dir.walkTopDown().filter { it.isFile }.sumOf { it.length() }
        } else {
            0L
        }
    }

    fun localFile(songId: String): File? = synchronized(lock) {
        val path = files[songId] ?: return@synchronized null
        val file = File(path)
        return if (file.exists() && file.length() > 0) file else null
    }

    fun isDownloaded(playlistId: String): Boolean = synchronized(lock) {
        playlists.any { it.id == playlistId }
    }

    fun isDownloading(playlistId: String): Boolean = synchronized(lock) {
        downloadingPlaylistId == playlistId
    }

    fun targetFile(songId: String): File = synchronized(lock) {
        root.mkdirs()
        return File(root, "$songId.audio")
    }

    fun registerFile(songId: String, file: File) = synchronized(lock) {
        files[songId] = file.absolutePath
    }

    fun setDownloading(playlistId: String?, done: Int, total: Int) = synchronized(lock) {
        downloadingPlaylistId = playlistId
        progressDone = done
        progressTotal = total
    }

    fun savePlaylist(record: OfflinePlaylistRecord) = synchronized(lock) {
        val previous = playlists.firstOrNull { it.id == record.id }
        playlists = playlists.filterNot { it.id == record.id } + record
        playlists = playlists.sortedByDescending { it.savedAt }
        if (previous != null) {
            val needed = playlists.flatMap { item -> item.songs.map { it.id } }.toSet()
            for (song in previous.songs) {
                if (song.id !in needed) removeFile(song.id)
            }
        }
        persist()
        updateUsage()
    }

    fun removePlaylist(playlistId: String) = synchronized(lock) {
        val previous = playlists.firstOrNull { it.id == playlistId } ?: return@synchronized
        playlists = playlists.filterNot { it.id == playlistId }
        val needed = playlists.flatMap { item -> item.songs.map { it.id } }.toSet()
        for (song in previous.songs) {
            if (song.id !in needed) removeFile(song.id)
        }
        persist()
        updateUsage()
    }

    fun removeFile(songId: String) = synchronized(lock) {
        val path = files.remove(songId) ?: return@synchronized
        try {
            File(path).delete()
        } catch (_: Exception) {
            // Best effort.
        }
    }

    fun removeAll() = synchronized(lock) {
        for (record in playlists) {
            for (song in record.songs) removeFile(song.id)
        }
        playlists = emptyList()
        files.clear()
        persist()
        updateUsage()
    }

    fun allSongs(): List<Song> = synchronized(lock) {
        val seen = mutableSetOf<String>()
        val result = mutableListOf<Song>()
        for (record in playlists) {
            for (song in record.songs) {
                if (files.containsKey(song.id) && seen.add(song.id)) result.add(song)
            }
        }
        return@synchronized result.sortedBy { it.title.lowercase() }
    }

    fun summary(record: OfflinePlaylistRecord): PlaylistSummary = PlaylistSummary(
        id = record.id,
        name = record.name,
        createdAt = record.savedAt,
        updatedAt = record.updatedAt,
        songCount = record.songs.size,
        hasCover = record.hasCover,
        ownerUsername = record.ownerUsername,
        isOwner = false,
        isShared = null,
        isPublic = null,
    )

    fun details(record: OfflinePlaylistRecord): PlaylistDetails = PlaylistDetails(
        id = record.id,
        name = record.name,
        createdAt = record.savedAt,
        updatedAt = record.updatedAt,
        hasCover = record.hasCover,
        songs = record.songs,
        ownerUsername = record.ownerUsername,
        isOwner = false,
        canEdit = false,
        isPublic = null,
    )
}
