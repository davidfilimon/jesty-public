package com.jesty.android

import android.content.Context
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import kotlinx.serialization.Serializable
import kotlinx.serialization.encodeToString
import java.io.File
import java.util.UUID

@Serializable
data class PendingPlayEntry(
    val id: String,
    val kind: String,
    val songId: String,
    val sessionId: String,
    val listenedSeconds: Int? = null,
    val completed: Boolean? = null,
    val skipped: Boolean? = null,
)

/// Listening-log writes the server has not accepted yet. A downloaded track plays
/// without the server, so plays and listened results produced offline wait here
/// per account and server and are replayed in order once the server answers.
class PendingPlays(private val context: Context) {
    private var file: File? = null
    private var accountKey: String? = null
    private var generation = 0

    var entries by mutableStateOf<List<PendingPlayEntry>>(emptyList())
        private set

    val currentGeneration: Int
        get() = generation

    fun activate(userId: String, serverUrl: String) {
        val host = serverUrl.substringAfter("://", serverUrl).substringBefore("/").substringBefore(":")
            .ifBlank { "server" }
        val key = ("$host-$userId").map { ch ->
            if (ch.isLetterOrDigit() || ch == '-' || ch == '.') ch else '_'
        }.joinToString("")
        if (accountKey == key) return
        accountKey = key
        val root = File(File(context.filesDir, "pending-plays"), key)
        root.mkdirs()
        file = File(root, "pending.json")
        entries = emptyList()
        generation += 1
        load()
    }

    fun deactivate() {
        generation += 1
        accountKey = null
        file = null
        entries = emptyList()
    }

    fun queuePlay(songId: String, sessionId: String, entryGeneration: Int = generation) {
        append(
            PendingPlayEntry(
                id = UUID.randomUUID().toString(),
                kind = "play",
                songId = songId,
                sessionId = sessionId,
            ),
            entryGeneration,
        )
    }

    fun queueResult(
        songId: String,
        sessionId: String,
        listenedSeconds: Int,
        completed: Boolean,
        entryGeneration: Int = generation,
    ) {
        append(
            PendingPlayEntry(
                id = UUID.randomUUID().toString(),
                kind = "listened",
                songId = songId,
                sessionId = sessionId,
                listenedSeconds = listenedSeconds,
                completed = completed,
                skipped = !completed,
            ),
            entryGeneration,
        )
    }

    fun remove(id: String, entryGeneration: Int = generation) {
        if (entryGeneration != generation) return
        entries = entries.filterNot { it.id == id }
        save()
    }

    private fun append(entry: PendingPlayEntry, entryGeneration: Int) {
        if (accountKey == null) return
        // A timeout from the previous account must not land in the new account's
        // queue after a sign-out or account switch.
        if (entryGeneration != generation) return
        val next = (entries + entry).takeLast(500)
        entries = next
        save()
    }

    private fun load() {
        val target = file ?: return
        if (!target.exists()) return
        try {
            entries = JestyJson.decodeFromString<List<PendingPlayEntry>>(target.readText())
        } catch (_: Exception) {
            entries = emptyList()
        }
    }

    private fun save() {
        val target = file ?: return
        try {
            target.parentFile?.mkdirs()
            target.writeText(JestyJson.encodeToString(entries))
        } catch (_: Exception) {
            // Best effort: the in-memory queue still replays while the app lives.
        }
    }
}
