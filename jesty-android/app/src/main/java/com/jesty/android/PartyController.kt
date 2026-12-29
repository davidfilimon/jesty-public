package com.jesty.android

import android.app.Application
import android.content.Context
import android.content.SharedPreferences
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.buildJsonArray
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put
import java.util.UUID

/// Listening parties: one shared queue. The host publishes its player every two
/// seconds and applies the transport commands members ask for; guests poll and
/// follow the host's queue and position.
class PartyController(private val vm: JestyViewModel, context: Context) {
    // Use the same (encrypted where available) preferences as the rest of the
    // app; the legacy plain store is cleared on every launch after migration.
    private val prefs: SharedPreferences =
        openAppPreferences(context.applicationContext as Application).prefs
    private val scope = CoroutineScope(Dispatchers.Main + SupervisorJob())

    var state by mutableStateOf<PartyState?>(null)
        private set
    var busy by mutableStateOf(false)
        private set
    var errorMessage by mutableStateOf<String?>(null)
    var notice by mutableStateOf<String?>(null)

    private var loopJob: Job? = null
    private var leaveJob: Job? = null
    private val songCache = mutableMapOf<String, Song>()
    private val handledRequests = mutableSetOf<String>()
    private val handledCommands = mutableSetOf<String>()
    private var lastPublishAt = 0L
    private var publishLeadMs = 0.0

    private var cachedClientId: String? = null
    private val leftPartyKey = "leftPartyId"

    private fun readLeftPartyId(): String? = prefs.getString(leftPartyKey, null)

    private fun writeLeftPartyId(partyId: String?) {
        prefs.edit().apply {
            if (partyId == null) remove(leftPartyKey) else putString(leftPartyKey, partyId)
        }.apply()
    }

    val clientId: String
        get() {
            cachedClientId?.let { return it }
            val existing = prefs.getString("partyClientId", null)
            if (!existing.isNullOrBlank()) {
                cachedClientId = existing
                return existing
            }
            val created = UUID.randomUUID().toString()
            prefs.edit().putString("partyClientId", created).apply()
            cachedClientId = created
            return created
        }

    val isActive: Boolean get() = state != null

    val isHost: Boolean
        get() {
            val current = state ?: return false
            return current.hostUserId == vm.tokens?.userId && current.hostClientId == clientId
        }

    val isFollowing: Boolean get() = state != null && !isHost

    fun songTitle(songId: String): String? = songCache[songId]?.title

    fun reset() {
        loopJob?.cancel()
        loopJob = null
        state = null
        vm.player.partyMembershipDidChange(isFollowing = false)
        songCache.clear()
        handledRequests.clear()
        handledCommands.clear()
        errorMessage = null
        notice = null
    }

    fun release() {
        reset()
        scope.cancel()
    }

    fun restore() {
        if (vm.tokens == null) return
        scope.launch {
            leaveJob?.join()
            try {
                val result = vm.withApi { api, token ->
                    api.raw("GET", "/api/parties/current", token)
                }
                val current = if (result.isBlank() || result == "null") null else
                    JestyJson.decodeFromString<PartyState>(result)
                if (current != null) {
                    if (readLeftPartyId() == current.id) return@launch
                    writeLeftPartyId(null)
                    applyState(current)
                    if (!isHost) follow(current)
                } else {
                    writeLeftPartyId(null)
                }
            } catch (_: Exception) {
                // Either there is no party or this server predates the endpoint.
            }
        }
    }

    fun host() {
        scope.launch {
            busy = true
            errorMessage = null
            notice = null
            try {
                leaveJob?.join()
                val created = vm.withApi { api, token ->
                    val text = api.raw(
                        "POST",
                        "/api/parties",
                        token,
                        "{}",
                        mapOf("X-Jesty-Party-Client" to clientId),
                    )
                    JestyJson.decodeFromString<PartyState>(text)
                }
                writeLeftPartyId(null)
                applyState(created)
                if (isHost) publish(created.id) else follow(created)
            } catch (error: Exception) {
                errorMessage = error.message ?: "Could not start the party."
            } finally {
                busy = false
            }
        }
    }

    fun join(rawCode: String) {
        val code = rawCode.trim().uppercase().filter { it.isLetterOrDigit() }
        if (code.length < 4) {
            errorMessage = "Enter the party code."
            return
        }
        scope.launch {
            busy = true
            errorMessage = null
            notice = null
            try {
                leaveJob?.join()
                val body = buildJsonObject { put("code", code) }.toString()
                val joined = vm.withApi { api, token ->
                    api.raw("POST", "/api/parties/join", token, body).let {
                        JestyJson.decodeFromString<PartyState>(it)
                    }
                }
                writeLeftPartyId(null)
                applyState(joined)
                if (!isHost) follow(joined)
            } catch (error: Exception) {
                errorMessage = error.message ?: "Could not join that party."
            } finally {
                busy = false
            }
        }
    }

    /// Lets the host keep the sound on this device while guests keep control.
    fun setHostOnlyAudio(enabled: Boolean) {
        val current = state ?: return
        if (!isHost) return
        scope.launch {
            errorMessage = null
            try {
                val body = buildJsonObject { put("enabled", enabled) }.toString()
                val updated = vm.withApi { api, token ->
                    api.raw(
                        "PUT",
                        "/api/parties/${current.id}/host-only-audio",
                        token,
                        body,
                        mapOf("X-Jesty-Party-Client" to clientId),
                    )
                }.let { JestyJson.decodeFromString<PartyState>(it) }
                if (state?.id == updated.id) applyState(updated)
            } catch (error: Exception) {
                errorMessage = error.message ?: "Could not change where the audio plays."
            }
        }
    }

    fun leave() {
        val current = state ?: return
        writeLeftPartyId(current.id)
        errorMessage = null
        val anotherClientHosts =
            current.hostUserId == vm.tokens?.userId && current.hostClientId != clientId
        applyState(null)
        busy = false
        notice = when {
            anotherClientHosts -> "Stopped following the party."
            current.hostUserId == vm.tokens?.userId -> "Party ended."
            else -> "You left the party."
        }
        if (anotherClientHosts) return
        leaveJob = scope.launch {
            try {
                vm.withApi { api, token ->
                    api.send("DELETE", "/api/parties/${current.id}", token)
                }
            } catch (_: Exception) {
                // Leaving is best effort; the local suppression stops restore.
            }
        }
    }

    fun sendCommand(
        action: String,
        songId: String? = null,
        queue: List<String>? = null,
        queueIndex: Int? = null,
        positionSeconds: Double? = null,
    ) {
        val current = state ?: return
        if (!isFollowing) return
        scope.launch {
            errorMessage = null
            try {
                val body = buildJsonObject {
                    put("action", action)
                    if (songId != null) put("songId", songId)
                    if (queue != null) {
                        put("queue", buildJsonArray { queue.forEach { add(JsonPrimitive(it)) } })
                    }
                    if (queueIndex != null) put("queueIndex", queueIndex)
                    if (positionSeconds != null) put("positionSeconds", positionSeconds)
                }.toString()
                val updated = vm.withApi { api, token ->
                    api.raw("POST", "/api/parties/${current.id}/commands", token, body).let {
                        JestyJson.decodeFromString<PartyState>(it)
                    }
                }
                if (state?.id == updated.id) applyState(updated)
            } catch (error: Exception) {
                errorMessage = error.message ?: "Could not change the party playback."
            }
        }
    }

    private fun applyState(next: PartyState?) {
        val changed = state?.id != next?.id
        state = next
        if (!changed) return
        vm.player.partyMembershipDidChange(isFollowing)
        handledRequests.clear()
        handledCommands.clear()
        loopJob?.cancel()
        loopJob = null
        if (next != null) {
            loopJob = scope.launch {
                val id = next.id
                while (isActive && state?.id == id) {
                    if (isHost) publish(id) else poll(id)
                    delay(if (isHost) 1000 else 500)
                }
            }
        }
    }

    private suspend fun publish(id: String) {
        if (!isHost) return
        val startedAt = System.currentTimeMillis()
        lastPublishAt = startedAt
        val player = vm.player
        val playing = player.isPlaying && !player.isRadio
        val leadSeconds = if (playing) minOf(1500.0, publishLeadMs) / 1000.0 else 0.0
        val radioDj = player.partyRadioDjSnapshot()
        val body = buildJsonObject {
            val songId = if (player.isRadio) null else player.currentSong?.id
            if (songId != null) put("songId", songId)
            put(
                "queue",
                buildJsonArray {
                    if (!player.isRadio) player.queue.forEach { add(JsonPrimitive(it.id)) }
                },
            )
            put("queueIndex", if (player.isRadio) 0 else player.queueIndex)
            put("queueName", if (player.isRadio) "Radio" else "")
            put("positionSeconds", player.position + leadSeconds)
            put("isPlaying", playing)
            put("radioDjActive", radioDj != null)
            if (radioDj != null) {
                put(
                    "radioDj",
                    buildJsonObject {
                        put("clipId", radioDj.clipId)
                        put("script", radioDj.script)
                        put("voiceLabel", radioDj.voiceLabel)
                        put("positionSeconds", radioDj.positionSeconds)
                    },
                )
            }
        }.toString()
        try {
            val updated = vm.withApi { api, token ->
                api.raw(
                    "PUT",
                    "/api/parties/$id/state",
                    token,
                    body,
                    mapOf("X-Jesty-Party-Client" to clientId),
                )
            }
            val rtt = (System.currentTimeMillis() - startedAt).toDouble()
            if (rtt >= 0 && rtt < 2000) {
                val oneWay = minOf(1500.0, rtt / 2)
                publishLeadMs = if (publishLeadMs == 0.0) oneWay else publishLeadMs * 0.7 + oneWay * 0.3
            }
            val state = JestyJson.decodeFromString<PartyState>(updated)
            if (this.state?.id != state.id) return
            applyState(state)
            applyRequests(state)
            applyCommands(state)
        } catch (error: ApiException) {
            if ((error.status == 404 || error.status == 400) && state?.id == id) {
                finish("The party ended.")
            }
        } catch (_: Exception) {
            // A dropped heartbeat fixes itself on the next tick.
        }
    }

    private suspend fun applyRequests(state: PartyState) {
        val pending = state.requests.filter { it.id !in handledRequests }
        if (pending.isEmpty()) return
        for (request in pending) handledRequests.add(request.id)
        for (request in pending) {
            val song = resolveSong(request.songId)
            if (this.state?.id != state.id || !isHost) return
            if (song != null) {
                vm.player.runPartyCommand {
                    if (request.mode == "next") vm.player.playNext(song) else vm.player.addToQueue(song)
                }
            }
            val acknowledged = try {
                vm.withApi { api, token ->
                    api.raw(
                        "POST",
                        "/api/parties/${state.id}/requests/${request.id}/ack",
                        token,
                        "{}",
                        mapOf("X-Jesty-Party-Client" to clientId),
                    )
                }.let { JestyJson.decodeFromString<PartyState>(it) }
            } catch (_: Exception) {
                null
            }
            if (acknowledged != null && this.state?.id == acknowledged.id) applyState(acknowledged)
        }
    }

    private suspend fun applyCommands(state: PartyState) {
        val pending = (state.commands ?: emptyList()).filter { it.id !in handledCommands }
        if (pending.isEmpty()) return
        for (command in pending) handledCommands.add(command.id)
        for (command in pending) {
            lastPublishAt = 0L
            val player = vm.player
            when (command.action) {
                "next" -> player.runPartyCommand { player.next() }
                "previous" -> player.runPartyCommand { player.previous() }
                "play" -> if (!player.isPlaying) player.runPartyCommand { player.togglePlayPause() }
                "pause" -> if (player.isPlaying) player.runPartyCommand { player.togglePlayPause() }
                "seek" -> command.positionSeconds?.let { position ->
                    player.runPartyCommand { player.seekTo(position) }
                }
                "playSong" -> {
                    val songId = command.songId
                    val song = songId?.let { resolveSong(it) }
                    if (this.state?.id != state.id || !isHost) return
                    if (song != null) {
                        val requested = mutableListOf<Song>()
                        for (id in command.queue ?: emptyList()) {
                            val item = if (id == song.id) song else resolveSong(id)
                            if (item != null) requested.add(item)
                        }
                        if (this.state?.id != state.id || !isHost) return
                        val queue = requested.ifEmpty { mutableListOf(song) }
                        var index = command.queueIndex ?: 0
                        if (index !in queue.indices || queue[index].id != song.id) {
                            val found = queue.indexOfFirst { it.id == song.id }
                            if (found >= 0) index = found else {
                                index = (command.queueIndex ?: 0).coerceIn(0, queue.size)
                                queue.add(index, song)
                            }
                        }
                        player.runPartyCommand { player.play(song, queue, index) }
                    }
                }
                "queueNext" -> {
                    val songId = command.songId
                    if (songId != null) {
                        val song = resolveSong(songId)
                        if (this.state?.id != state.id || !isHost) return
                        if (song != null) player.runPartyCommand { player.playNext(song) }
                    }
                }
                "queueEnd" -> {
                    val songId = command.songId
                    if (songId != null) {
                        val song = resolveSong(songId)
                        if (this.state?.id != state.id || !isHost) return
                        if (song != null) player.runPartyCommand { player.addToQueue(song) }
                    }
                }
                "queueMove" -> command.songId?.let { id ->
                    val target = command.queueIndex ?: return@let
                    player.runPartyCommand { player.moveQueueItem(id, target) }
                }
            }
            val acknowledged = try {
                vm.withApi { api, token ->
                    api.raw(
                        "POST",
                        "/api/parties/${state.id}/commands/${command.id}/ack",
                        token,
                        "{}",
                        mapOf("X-Jesty-Party-Client" to clientId),
                    )
                }.let { JestyJson.decodeFromString<PartyState>(it) }
            } catch (_: Exception) {
                null
            }
            if (acknowledged != null && this.state?.id == acknowledged.id) applyState(acknowledged)
        }
    }

    private suspend fun poll(id: String) {
        try {
            val startedAt = System.currentTimeMillis()
            val updated = vm.withApi { api, token ->
                api.raw("GET", "/api/parties/$id", token)
            }
            val rtt = (System.currentTimeMillis() - startedAt).toDouble()
            val state = JestyJson.decodeFromString<PartyState>(updated)
            if (this.state?.id != state.id) return
            applyState(state)
            follow(state, rtt / 2)
        } catch (error: ApiException) {
            if (error.status == 404 && state?.id == id) {
                finish("The host ended the party.", pausePlayback = true)
            }
        } catch (_: Exception) {
            // Retry on the next tick.
        }
    }

    private fun cachedSong(songId: String, libraryById: Map<String, Song>? = null): Song? {
        songCache[songId]?.let { return it }
        val known = libraryById?.get(songId) ?: vm.songs.firstOrNull { it.id == songId }
        if (known != null) {
            songCache[songId] = known
        }
        return known
    }

    /// A paged library does not hold every song in memory, so party snapshots
    /// (which only carry ids) resolve the missing rows from the server.
    private suspend fun resolveSong(songId: String, libraryById: Map<String, Song>? = null): Song? {
        cachedSong(songId, libraryById)?.let { return it }
        return try {
            val song = vm.withApi { api, token ->
                api.get<Song>("/api/songs/$songId", token)
            }
            songCache[song.id] = song
            song
        } catch (_: Exception) {
            null
        }
    }

    private suspend fun follow(state: PartyState, networkLagMs: Double = 0.0) {
        if (isHost) return
        val receivedAt = System.currentTimeMillis() -
            minOf(1500.0, networkLagMs.coerceAtLeast(0.0)).toLong()
        val songId = state.songId ?: return
        val libraryById = if (vm.songs.isEmpty()) emptyMap() else vm.songs.associateBy { it.id }
        val song = resolveSong(songId, libraryById) ?: return
        if (!isFollowing) return
        val queue = mutableListOf<Song>()
        val requested = state.queue.ifEmpty { listOf(songId) }
        for (id in requested) {
            val item = if (id == song.id) song else resolveSong(id, libraryById)
            if (item != null) queue.add(item)
        }
        if (queue.isEmpty()) queue.add(song)
        var index = state.queueIndex
        if (index !in queue.indices || queue[index].id != song.id) {
            val found = queue.indexOfFirst { it.id == song.id }
            if (found >= 0) {
                index = found
            } else {
                index = state.queueIndex.coerceIn(0, queue.size)
                queue.add(index, song)
            }
        }
        if (!isFollowing) return
        vm.player.followParty(
            song = song,
            queue = queue,
            index = index,
            position = state.positionSeconds,
            isPlaying = state.isPlaying,
            radioDj = state.radioDj,
            hostOnlyAudio = state.hostOnlyAudio,
            receivedAtMillis = receivedAt,
        )
    }

    fun playbackChanged() {
        if (!isHost) return
        val now = System.currentTimeMillis()
        if (now - lastPublishAt < 500) return
        val id = state?.id ?: return
        scope.launch { publish(id) }
    }

    private fun finish(message: String, pausePlayback: Boolean = false) {
        writeLeftPartyId(null)
        applyState(null)
        if (pausePlayback) vm.player.pauseForOtherDevice()
        notice = message
    }
}
