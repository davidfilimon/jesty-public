package com.jesty.android

import android.app.Application
import android.net.Uri
import android.os.Build
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.buildJsonArray
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put
import java.io.File
import java.text.SimpleDateFormat
import java.time.Instant
import java.util.Date
import java.util.Locale
import java.util.UUID

class JestyViewModel(application: Application) : AndroidViewModel(application) {
    private val prefs = application.getSharedPreferences("jesty", Application.MODE_PRIVATE)
    private val api = ApiClient { serverUrl }

    var serverUrl by mutableStateOf(
        prefs.getString("serverUrl", null)?.takeIf { it.isNotBlank() } ?: "http://10.0.2.2:5080"
    )
        private set
    var tokens by mutableStateOf(readTokens())
        private set
    var signingIn by mutableStateOf(false)
        private set
    var authError by mutableStateOf<String?>(null)
        private set
    var loadingLibrary by mutableStateOf(false)
        private set
    var libraryError by mutableStateOf<String?>(null)
        private set
    var actionError by mutableStateOf<String?>(null)
    var actionNotice by mutableStateOf<String?>(null)
    var songs by mutableStateOf<List<Song>>(emptyList())
        private set
    var likedIds by mutableStateOf<Set<String>>(emptySet())
        private set
    var ratings by mutableStateOf<Map<String, Int>>(emptyMap())
        private set
    var playlists by mutableStateOf<List<PlaylistSummary>>(emptyList())
        private set
    var smartPlaylists by mutableStateOf<List<SmartPlaylistSummary>>(emptyList())
        private set
    var home by mutableStateOf<HomeData?>(null)
        private set
    var homeLoading by mutableStateOf(false)
        private set
    var homeError by mutableStateOf<String?>(null)
        private set
    var normalizeLoudness by mutableStateOf(prefs.getBoolean("normalizeLoudness", true))
        private set
    var crossfadeSeconds by mutableStateOf(prefs.getInt("crossfadeSeconds", 0))
        private set
    var updateChecking by mutableStateOf(false)
        private set
    var availableUpdate by mutableStateOf<AppUpdate?>(null)
        private set
    var updateError by mutableStateOf<String?>(null)
        private set
    var updateDownloading by mutableStateOf(false)
        private set
    var updateProgress by mutableStateOf(0f)
        private set
    var updateNotice by mutableStateOf<String?>(null)
        private set
    var needsInstallPermission by mutableStateOf(false)
        private set
    private var downloadedUpdate: java.io.File? = null

    val player = PlayerController(this, application)
    val offline = OfflineStore(application)
    val party = PartyController(this, application)

    var friends by mutableStateOf<List<ActivityUser>>(emptyList())
        private set
    var friendsLoading by mutableStateOf(false)
        private set
    var friendsError by mutableStateOf<String?>(null)
        private set
    var messageThreads by mutableStateOf<List<MessageThread>>(emptyList())
        private set
    var unreadMessages by mutableStateOf(0)
        private set
    var sharedPlaylists by mutableStateOf<List<SharedPlaylistInfo>>(emptyList())
        private set
    var releases by mutableStateOf<List<ReleaseNotification>>(emptyList())
        private set
    var releasesSeenDate by mutableStateOf<String?>(null)
        private set
    var devices by mutableStateOf<DevicesResponse?>(null)
        private set
    var sessions by mutableStateOf<List<AccountSessionInfo>>(emptyList())
        private set
    var scrobblingConnected by mutableStateOf(false)
        private set
    var serverUpdateStatus by mutableStateOf<ServerUpdateStatus?>(null)
        private set
    var serverUpdateChecking by mutableStateOf(false)
        private set
    var serverUpdateBusy by mutableStateOf(false)
        private set
    var serverUpdateMessage by mutableStateOf<String?>(null)
    var serverUpdateError by mutableStateOf<String?>(null)
    var serverConnectInfo by mutableStateOf<ServerConnectInfo?>(null)
        private set
    var socialError by mutableStateOf<String?>(null)
    var socialNotice by mutableStateOf<String?>(null)
    var pendingConnectUrl by mutableStateOf<String?>(null)
        private set
    var pendingConnectInvite by mutableStateOf<String?>(null)
        private set
    var downloadingPlaylistId: String? by mutableStateOf(null)
        private set
    private val lyricsCache = mutableMapOf<String, SongLyrics?>()
    private var presenceJob: Job? = null
    private var devicesJob: Job? = null

    init {
        if (tokens != null) {
            activateOffline()
            startBackgroundLoops()
            viewModelScope.launch { loadAll() }
        }
    }

    private fun readTokens(): AuthTokens? {
        val raw = prefs.getString("tokens", null) ?: return null
        return try {
            JestyJson.decodeFromString<AuthTokens>(raw)
        } catch (_: Exception) {
            null
        }
    }

    private fun updateTokens(value: AuthTokens?) {
        tokens = value
        val editor = prefs.edit()
        if (value == null) {
            editor.remove("tokens")
        } else {
            editor.putString("tokens", JestyJson.encodeToString(value))
        }
        editor.apply()
    }

    private fun clientId(): String {
        val existing = prefs.getString("clientId", null)
        if (!existing.isNullOrBlank()) return existing
        val created = UUID.randomUUID().toString()
        prefs.edit().putString("clientId", created).apply()
        return created
    }

    private fun deviceName(): String = Build.MODEL?.takeIf { it.isNotBlank() } ?: "Android"

    fun updateServerUrl(value: String) {
        serverUrl = value.trim()
        prefs.edit().putString("serverUrl", serverUrl).apply()
    }

    fun applyConnectUrl(url: String, invite: String?) {
        pendingConnectUrl = url
        pendingConnectInvite = invite
    }

    fun consumeConnectUrl() {
        pendingConnectUrl = null
        pendingConnectInvite = null
    }

    private fun friendlyError(error: Throwable): String = when (error) {
        is ApiException -> error.message ?: "The server returned an error (${error.status})."
        else -> error.message ?: "Something went wrong."
    }

    suspend fun <T> authorized(block: suspend (String) -> T): T {
        val current = tokens ?: throw ApiException(401, "Sign in again.")
        return try {
            block(current.accessToken)
        } catch (error: ApiException) {
            if (error.status != 401 || current.refreshToken.isBlank()) throw error
            val body = buildJsonObject { put("refreshToken", current.refreshToken) }.toString()
            val refreshed = JestyJson.decodeFromString<AuthTokens>(
                api.raw("POST", "/api/auth/refresh", body = body)
            )
            updateTokens(refreshed)
            block(refreshed.accessToken)
        }
    }

    suspend fun <T> withApi(block: suspend (ApiClient, String) -> T): T =
        authorized { token -> block(api, token) }

    private fun activateOffline() {
        val current = tokens ?: return
        offline.activate(current.userId, serverUrl)
    }

    private fun startBackgroundLoops() {
        presenceJob?.cancel()
        devicesJob?.cancel()
        presenceJob = viewModelScope.launch {
            while (isActive) {
                sendPresenceNow()
                delay(20_000)
            }
        }
        devicesJob = viewModelScope.launch {
            while (isActive) {
                pollDevices()
                delay(5_000)
            }
        }
    }

    private fun stopBackgroundLoops() {
        presenceJob?.cancel()
        devicesJob?.cancel()
        presenceJob = null
        devicesJob = null
    }

    fun login(username: String, password: String) {
        viewModelScope.launch {
            signingIn = true
            authError = null
            try {
                val body = buildJsonObject {
                    put("username", username.trim())
                    put("password", password)
                    put("clientId", clientId())
                    put("deviceName", deviceName())
                }.toString()
                val result = JestyJson.decodeFromString<AuthTokens>(
                    api.raw("POST", "/api/auth/login", body = body)
                )
                updateTokens(result)
                activateOffline()
                startBackgroundLoops()
                loadAll()
            } catch (error: Exception) {
                authError = if (error is ApiException && error.status == 401) {
                    "Invalid username or password."
                } else {
                    friendlyError(error)
                }
            } finally {
                signingIn = false
            }
        }
    }

    fun register(username: String, email: String, password: String, inviteCode: String) {
        viewModelScope.launch {
            signingIn = true
            authError = null
            try {
                val body = buildJsonObject {
                    put("username", username.trim())
                    if (email.isNotBlank()) put("email", email.trim())
                    put("password", password)
                    if (inviteCode.isNotBlank()) put("inviteCode", inviteCode.trim())
                    put("clientId", clientId())
                    put("deviceName", deviceName())
                }.toString()
                val result = JestyJson.decodeFromString<AuthTokens>(
                    api.raw("POST", "/api/auth/register", body = body)
                )
                updateTokens(result)
                activateOffline()
                startBackgroundLoops()
                loadAll()
            } catch (error: Exception) {
                authError = if (error is ApiException && error.status == 409) {
                    "That username or email is already registered."
                } else {
                    friendlyError(error)
                }
            } finally {
                signingIn = false
            }
        }
    }

    fun signOut() {
        val current = tokens
        viewModelScope.launch {
            stopBackgroundLoops()
            party.reset()
            player.stop()
            if (current != null) {
                try {
                    val body = buildJsonObject { put("refreshToken", current.refreshToken) }.toString()
                    api.send("POST", "/api/auth/logout", body = body)
                } catch (_: Exception) {
                    // Signing out locally must succeed even if the server is unreachable.
                }
            }
            updateTokens(null)
            offline.deactivate()
            songs = emptyList()
            likedIds = emptySet()
            ratings = emptyMap()
            playlists = emptyList()
            smartPlaylists = emptyList()
            home = null
            homeError = null
            libraryError = null
            actionError = null
            actionNotice = null
            friends = emptyList()
            messageThreads = emptyList()
            unreadMessages = 0
            sharedPlaylists = emptyList()
            releases = emptyList()
            releasesSeenDate = null
            devices = null
            sessions = emptyList()
            serverUpdateStatus = null
            serverUpdateMessage = null
            serverUpdateError = null
            serverConnectInfo = null
            socialError = null
            socialNotice = null
            lyricsCache.clear()
        }
    }

    fun loadAll() {
        if (tokens == null) return
        activateOffline()
        viewModelScope.launch {
            loadingLibrary = true
            libraryError = null
            try {
                val loadedSongs = authorized { token -> api.get<List<Song>>("/api/songs", token) }
                val liked = authorized { token -> api.get<List<Song>>("/api/songs/liked", token) }
                val loadedPlaylists = authorized { token -> api.get<List<PlaylistSummary>>("/api/playlists", token) }
                val ratingList = try {
                    authorized { token -> api.get<List<SongRatingInfo>>("/api/ratings", token) }
                } catch (_: Exception) {
                    emptyList()
                }
                val smart = try {
                    authorized { token -> api.get<List<SmartPlaylistSummary>>("/api/smart-playlists", token) }
                } catch (_: Exception) {
                    emptyList()
                }
                songs = loadedSongs.sortedBy { it.title.lowercase() }
                likedIds = liked.map { it.id }.toSet()
                playlists = loadedPlaylists
                ratings = ratingList.associate { it.songId to it.rating }
                smartPlaylists = smart
                offline.applyOfflineMode(false)
                libraryError = null
            } catch (error: Exception) {
                if (offline.playlists.isNotEmpty()) {
                    songs = offline.allSongs()
                    playlists = offline.playlists.map { offline.summary(it) }
                    smartPlaylists = emptyList()
                    offline.applyOfflineMode(true)
                    libraryError = "Offline — showing downloaded music."
                } else {
                    libraryError = friendlyError(error)
                }
            } finally {
                loadingLibrary = false
            }
            loadHome()
            loadSharedPlaylists()
            loadReleases()
            party.restore()
        }
    }

    fun loadHome() {
        if (tokens == null) return
        viewModelScope.launch {
            homeLoading = true
            homeError = null
            try {
                home = authorized { token -> api.get<HomeData>("/api/home", token) }
            } catch (error: Exception) {
                homeError = friendlyError(error)
            } finally {
                homeLoading = false
            }
        }
    }

    fun refreshLibrary() {
        loadAll()
    }

    fun toggleLike(song: Song) {
        val wasLiked = song.id in likedIds
        likedIds = if (wasLiked) likedIds - song.id else likedIds + song.id
        viewModelScope.launch {
            try {
                authorized { token ->
                    api.send(if (wasLiked) "DELETE" else "PUT", "/api/songs/${song.id}/like", token)
                }
            } catch (error: Exception) {
                likedIds = if (wasLiked) likedIds + song.id else likedIds - song.id
                actionError = friendlyError(error)
            }
        }
    }

    fun setRating(song: Song, rating: Int) {
        val previous = ratings[song.id]
        ratings = if (rating > 0) ratings + (song.id to rating) else ratings - song.id
        viewModelScope.launch {
            try {
                authorized { token ->
                    if (rating > 0) {
                        val body = buildJsonObject { put("rating", rating) }.toString()
                        api.send("PUT", "/api/songs/${song.id}/rating", token, body)
                    } else {
                        api.send("DELETE", "/api/songs/${song.id}/rating", token)
                    }
                }
            } catch (error: Exception) {
                ratings = if (previous != null) ratings + (song.id to previous) else ratings - song.id
                actionError = friendlyError(error)
            }
        }
    }

    suspend fun playbackTicket(songId: String): PlaybackTicket =
        authorized { token -> api.post<PlaybackTicket>("/api/songs/$songId/playback", token) }

    fun streamUrl(ticket: PlaybackTicket): String {
        val base = api.baseUrl()
        val path = if (ticket.streamUrl.startsWith("http://") || ticket.streamUrl.startsWith("https://")) {
            ticket.streamUrl
        } else {
            base + ticket.streamUrl
        }
        val value = ticket.ticket
        if (value.isNullOrBlank()) return path
        val separator = if (path.contains("?")) "&" else "?"
        return path + separator + "ticket=" + Uri.encode(value)
    }

    fun coverUrl(songId: String): String = api.baseUrl() + "/api/songs/$songId/cover"

    fun artworkUrl(songId: String, ticket: String): String =
        api.baseUrl() + "/api/songs/$songId/artwork?ticket=" + Uri.encode(ticket)

    fun playlistCoverUrl(playlistId: String): String = api.baseUrl() + "/api/playlists/$playlistId/cover"

    suspend fun fetchPlaylist(id: String): PlaylistDetails =
        try {
            authorized { token -> api.get<PlaylistDetails>("/api/playlists/$id", token) }
        } catch (error: Exception) {
            val local = offline.playlists.firstOrNull { it.id == id } ?: throw error
            offline.details(local)
        }

    suspend fun fetchSmartPlaylist(id: String): SmartPlaylistDetails =
        authorized { token -> api.get<SmartPlaylistDetails>("/api/smart-playlists/$id", token) }

    suspend fun fetchRecap(year: Int): YearRecap =
        authorized { token -> api.get<YearRecap>("/api/recap?year=$year", token) }

    suspend fun fetchRadio(query: String): List<RadioStation> {
        val encoded = Uri.encode(query)
        return authorized { token -> api.get<List<RadioStation>>("/api/radio/search?q=$encoded", token) }
    }

    suspend fun fetchRecommendations(exclude: List<String>, seedSongId: String?, count: Int): List<Recommendation> {
        val body = buildJsonObject {
            put("exclude", buildJsonArray { exclude.forEach { add(kotlinx.serialization.json.JsonPrimitive(it)) } })
            if (seedSongId != null) put("seedSongId", seedSongId)
            put("count", count)
        }.toString()
        return authorized { token -> api.post<List<Recommendation>>("/api/recommendations", token, body) }
    }

    fun createPlaylist(name: String, onDone: (PlaylistSummary?) -> Unit = {}) {
        val trimmed = name.trim()
        if (trimmed.isEmpty()) return
        viewModelScope.launch {
            actionError = null
            try {
                val body = buildJsonObject { put("name", trimmed) }.toString()
                val created = authorized { token -> api.post<PlaylistSummary>("/api/playlists", token, body) }
                actionNotice = "Playlist created."
                loadPlaylists()
                onDone(created)
            } catch (error: Exception) {
                actionError = friendlyError(error)
                onDone(null)
            }
        }
    }

    private suspend fun loadPlaylists() {
        try {
            playlists = authorized { token -> api.get<List<PlaylistSummary>>("/api/playlists", token) }
        } catch (_: Exception) {
            // Keep the current list when a refresh fails.
        }
    }

    fun addSongToPlaylist(songId: String, playlistId: String) {
        viewModelScope.launch {
            actionError = null
            actionNotice = null
            try {
                authorized { token ->
                    api.send("PUT", "/api/playlists/$playlistId/songs/$songId?allowDuplicate=true", token)
                }
                actionNotice = "Added to playlist."
                loadPlaylists()
            } catch (error: Exception) {
                actionError = friendlyError(error)
            }
        }
    }

    suspend fun recordPlay(songId: String, sessionId: String, reason: String?) {
        try {
            authorized { token ->
                val body = buildJsonObject {
                    put("sessionId", sessionId)
                    put("device", "android")
                    if (reason != null) put("recommendationReason", reason)
                }.toString()
                api.send("POST", "/api/songs/$songId/played", token, body)
            }
        } catch (_: Exception) {
            // Play logging is best-effort.
        }
    }

    suspend fun recordListened(
        songId: String,
        sessionId: String,
        listenedSeconds: Int,
        completed: Boolean,
    ) {
        try {
            authorized { token ->
                val body = buildJsonObject {
                    put("sessionId", sessionId)
                    put("listenedSeconds", listenedSeconds)
                    put("completed", completed)
                    put("skipped", !completed)
                }.toString()
                api.send("POST", "/api/songs/$songId/listened", token, body)
            }
        } catch (_: Exception) {
            // Play logging is best-effort.
        }
    }

    fun onPlaybackChanged() {
        party.playbackChanged()
        if (tokens != null) viewModelScope.launch { sendPresenceNow() }
    }

    private suspend fun sendPresenceNow() {
        if (tokens == null) return
        try {
            val playing = player.isPlaying
            val body = buildJsonObject {
                val songId = if (player.isRadio) null else player.currentSong?.id
                if (songId != null) put("songId", songId)
                put("isPlaying", playing)
                put("clientId", clientId())
                if (player.isRadio) {
                    player.radioStation?.let { station ->
                        put("radioName", station.name)
                        val detail = station.metaLine()
                        if (detail.isNotBlank()) put("radioDetail", detail)
                    }
                }
                put("deviceName", deviceName())
                put("canTransfer", true)
            }.toString()
            val ack = authorized { token ->
                val text = api.raw("POST", "/api/presence", token, body)
                if (text.isBlank()) PresenceAck() else JestyJson.decodeFromString<PresenceAck>(text)
            }
            if (ack.shouldPause) player.pauseForOtherDevice()
        } catch (_: Exception) {
            // Presence is best-effort.
        }
    }

    private suspend fun pollDevices() {
        if (tokens == null) return
        try {
            val result = authorized { token ->
                api.get<DevicesResponse>("/api/devices?clientId=${Uri.encode(clientId())}", token)
            }
            devices = result
            result.command?.let { applyDeviceCommand(it) }
            if (result.shouldPause && !party.isActive) player.pauseForOtherDevice()
        } catch (_: Exception) {
            // The server may be restarting; the next tick tries again.
        }
    }

    private fun applyDeviceCommand(command: DeviceCommand) {
        when (command.type) {
            "pause" -> if (player.isPlaying) player.runPartyCommand { player.togglePlayPause() }
            "play" -> {
                val songId = command.songId
                if (songId != null) {
                    val song = songs.firstOrNull { it.id == songId }
                    if (song != null) player.playTransferred(song, command.positionSeconds)
                } else if (!player.isPlaying) {
                    player.runPartyCommand { player.togglePlayPause() }
                }
            }
        }
    }

    fun refreshDevices() {
        viewModelScope.launch { pollDevices() }
    }

    fun transferPlaybackTo(device: DeviceInfo) {
        if (device.clientId == clientId()) return
        viewModelScope.launch {
            actionError = null
            try {
                val songId = if (player.isRadio) null else player.currentSong?.id
                val position = if (player.isRadio) null else player.position
                val body = buildJsonObject {
                    put("targetClientId", device.clientId)
                    if (songId != null) put("songId", songId)
                    if (position != null) put("positionSeconds", position)
                    put("isPlaying", true)
                }.toString()
                authorized { token -> api.send("POST", "/api/devices/transfer", token, body) }
                if (player.isPlaying) player.runPartyCommand { player.togglePlayPause() }
                actionNotice = "Playing on ${device.name ?: "another device"}."
                pollDevices()
            } catch (error: Exception) {
                actionError = friendlyError(error)
            }
        }
    }

    fun loadSessions() {
        if (tokens == null) return
        viewModelScope.launch {
            try {
                sessions = authorized { token -> api.get<List<AccountSessionInfo>>("/api/auth/sessions", token) }
            } catch (error: Exception) {
                actionError = friendlyError(error)
            }
        }
    }

    fun revokeSession(id: String) {
        viewModelScope.launch {
            try {
                authorized { token -> api.send("DELETE", "/api/auth/sessions/$id", token) }
                loadSessions()
            } catch (error: Exception) {
                actionError = friendlyError(error)
            }
        }
    }

    fun loadScrobbling() {
        if (tokens == null) return
        viewModelScope.launch {
            try {
                scrobblingConnected = authorized { token ->
                    api.get<ScrobblingSettings>("/api/account/scrobbling", token).listenBrainzConnected
                }
            } catch (_: Exception) {
                // Older servers may not have the endpoint.
            }
        }
    }

    fun updateScrobbling(tokenValue: String) {
        viewModelScope.launch {
            actionError = null
            try {
                val body = buildJsonObject { put("listenBrainzToken", tokenValue.trim()) }.toString()
                scrobblingConnected = authorized { token ->
                    val text = api.raw("PUT", "/api/account/scrobbling", token, body)
                    JestyJson.decodeFromString<ScrobblingSettings>(text).listenBrainzConnected
                }
                actionNotice = if (scrobblingConnected) "ListenBrainz connected." else "ListenBrainz disconnected."
            } catch (error: Exception) {
                actionError = friendlyError(error)
            }
        }
    }

    fun loadFriends() {
        if (tokens == null) return
        viewModelScope.launch {
            friendsLoading = true
            friendsError = null
            try {
                val users = authorized { token -> api.get<List<ActivityUser>>("/api/server/activity", token) }
                friends = users.sortedWith(
                    compareByDescending<ActivityUser> { it.isOnline }.thenBy { it.username.lowercase() }
                )
                loadMessageThreads()
            } catch (error: Exception) {
                friendsError = friendlyError(error)
            } finally {
                friendsLoading = false
            }
        }
    }

    fun loadMessageThreads() {
        if (tokens == null) return
        viewModelScope.launch {
            try {
                val threads = authorized { token -> api.get<List<MessageThread>>("/api/messages/threads", token) }
                messageThreads = threads
                unreadMessages = threads.sumOf { it.unreadCount }
            } catch (_: Exception) {
                // Keep the current thread list.
            }
        }
    }

    suspend fun fetchConversation(userId: String): List<ChatMessage> {
        val messages = authorized { token ->
            api.get<List<ChatMessage>>("/api/messages?withUserId=${Uri.encode(userId)}", token)
        }
        try {
            val body = buildJsonObject { put("withUserId", userId) }.toString()
            authorized { token -> api.send("POST", "/api/messages/read", token, body) }
            loadMessageThreads()
        } catch (_: Exception) {
            // Reading the conversation still works if marking read fails.
        }
        return messages
    }

    fun sendCardToFriends(
        recipientIds: List<String>,
        kind: String,
        songId: String? = null,
        playlistId: String? = null,
        note: String? = null,
        onDone: (Boolean) -> Unit = {},
    ) {
        if (recipientIds.isEmpty()) return
        viewModelScope.launch {
            socialError = null
            socialNotice = null
            try {
                for (recipientId in recipientIds) {
                    val body = buildJsonObject {
                        put("recipientUserId", recipientId)
                        put("kind", kind)
                        if (songId != null) put("songId", songId)
                        if (playlistId != null) put("playlistId", playlistId)
                        if (!note.isNullOrBlank()) put("text", note.trim())
                    }.toString()
                    authorized { token -> api.post<ChatMessage>("/api/messages", token, body) }
                }
                socialNotice = "Sent."
                loadMessageThreads()
                onDone(true)
            } catch (error: Exception) {
                socialError = friendlyError(error)
                onDone(false)
            }
        }
    }

    suspend fun searchUsers(query: String): List<UserSearchResult> {
        val trimmed = query.trim()
        if (trimmed.length < 2) return emptyList()
        return authorized { token ->
            api.get<List<UserSearchResult>>("/api/users/search?q=${Uri.encode(trimmed)}", token)
        }
    }

    suspend fun fetchMessagePlaylist(messageId: String): PlaylistDetails =
        authorized { token -> api.get<PlaylistDetails>("/api/messages/$messageId/playlist", token) }

    suspend fun copyMessagePlaylist(messageId: String): PlaylistSummary =
        authorized { token -> api.post<PlaylistSummary>("/api/messages/$messageId/playlist/copy", token) }

    fun loadSharedPlaylists() {
        if (tokens == null) return
        viewModelScope.launch {
            try {
                sharedPlaylists = authorized { token ->
                    api.get<List<SharedPlaylistInfo>>("/api/sync/shared-playlists", token)
                }
            } catch (_: Exception) {
                // Synced playlists are optional.
            }
        }
    }

    suspend fun fetchSharedPlaylistDetails(id: String): SharedPlaylistDetails =
        authorized { token -> api.get<SharedPlaylistDetails>("/api/sync/shared-playlists/$id", token) }

    fun importSharedPlaylist(id: String, onDone: (Boolean) -> Unit = {}) {
        viewModelScope.launch {
            socialError = null
            socialNotice = null
            try {
                val result = authorized { token ->
                    api.post<SharedPlaylistImportResult>("/api/sync/shared-playlists/$id/import", token)
                }
                socialNotice = "Added ${result.name}."
                loadPlaylists()
                loadSharedPlaylists()
                onDone(true)
            } catch (error: Exception) {
                socialError = friendlyError(error)
                onDone(false)
            }
        }
    }

    fun dismissSharedPlaylist(id: String, dismissed: Boolean) {
        viewModelScope.launch {
            socialError = null
            try {
                authorized { token ->
                    api.send(
                        if (dismissed) "POST" else "DELETE",
                        "/api/sync/shared-playlists/$id/dismiss",
                        token,
                        if (dismissed) "{}" else null,
                    )
                }
                loadSharedPlaylists()
            } catch (error: Exception) {
                socialError = friendlyError(error)
            }
        }
    }

    fun loadReleases() {
        if (tokens == null) return
        viewModelScope.launch {
            try {
                releases = authorized { token ->
                    api.get<List<ReleaseNotification>>("/api/notifications/releases", token)
                }
            } catch (_: Exception) {
                // Releases are an optional informational feature.
            }
            try {
                val state = authorized { token ->
                    api.get<ReleaseSeenState>("/api/notifications/releases/seen", token)
                }
                val userId = tokens?.userId ?: "none"
                val local = prefs.getString("releasesSeen.$userId", null)
                releasesSeenDate = listOfNotNull(state.seenDate, local).maxOrNull()
            } catch (_: Exception) {
                // Ignore.
            }
        }
    }

    fun markReleasesSeen() {
        val today = SimpleDateFormat("yyyy-MM-dd", Locale.US).format(Date())
        releasesSeenDate = today
        tokens?.userId?.let { userId ->
            prefs.edit().putString("releasesSeen.$userId", today).apply()
        }
        viewModelScope.launch {
            try {
                val body = buildJsonObject { put("date", today) }.toString()
                authorized { token -> api.send("POST", "/api/notifications/releases/seen", token, body) }
            } catch (_: Exception) {
                // The local marker still cleared the badge.
            }
        }
    }

    fun unreadReleaseCount(): Int {
        val seen = releasesSeenDate ?: ""
        return releases.count { release ->
            val date = release.releaseDate ?: return@count false
            seen.isEmpty() || date > seen
        }
    }

    suspend fun fetchLyrics(songId: String): SongLyrics? {
        if (lyricsCache.containsKey(songId)) return lyricsCache[songId]
        return try {
            val result = authorized { token -> api.get<SongLyrics>("/api/songs/$songId/lyrics", token) }
            lyricsCache[songId] = result
            result
        } catch (error: ApiException) {
            if (error.status == 404) lyricsCache[songId] = null
            null
        } catch (_: Exception) {
            null
        }
    }

    fun offlineFile(songId: String): File? = offline.localFile(songId)

    fun downloadPlaylist(playlist: PlaylistDetails) {
        if (offline.downloadingPlaylistId != null) return
        val generation = offline.currentGeneration()
        val app = getApplication<Application>()
        viewModelScope.launch {
            offline.errorMessage = null
            if (playlist.songs.isEmpty()) {
                offline.errorMessage = "This playlist is empty."
                return@launch
            }
            downloadingPlaylistId = playlist.id
            offline.setDownloading(playlist.id, 0, playlist.songs.size)
            val saved = mutableListOf<String>()
            var failure: String? = null
            for ((index, song) in playlist.songs.withIndex()) {
                if (generation != offline.currentGeneration()) {
                    failure = "The download was cancelled."
                    break
                }
                if (offline.localFile(song.id) != null) {
                    offline.setDownloading(playlist.id, index + 1, playlist.songs.size)
                    continue
                }
                try {
                    val ticket = playbackTicket(song.id)
                    val url = streamUrl(ticket)
                    val temporary = File(app.cacheDir, "offline-${song.id}.part")
                    if (temporary.exists()) temporary.delete()
                    api.downloadTo(url, temporary)
                    val target = offline.targetFile(song.id)
                    if (target.exists()) target.delete()
                    if (!temporary.renameTo(target)) {
                        temporary.copyTo(target, overwrite = true)
                        temporary.delete()
                    }
                    offline.registerFile(song.id, target)
                    saved.add(song.id)
                } catch (error: Exception) {
                    failure = "Could not download \"${song.title}\": ${friendlyError(error)}"
                    break
                }
                offline.setDownloading(playlist.id, index + 1, playlist.songs.size)
            }
            if (generation == offline.currentGeneration()) {
                if (failure != null) {
                    for (songId in saved) offline.removeFile(songId)
                    offline.errorMessage = failure
                } else {
                    offline.savePlaylist(
                        OfflinePlaylistRecord(
                            id = playlist.id,
                            name = playlist.name,
                            updatedAt = playlist.updatedAt,
                            savedAt = Instant.now().toString(),
                            hasCover = playlist.hasCover,
                            ownerUsername = playlist.ownerUsername,
                            songs = playlist.songs,
                        )
                    )
                    actionNotice = "Downloaded ${playlist.name}."
                }
            }
            offline.setDownloading(null, 0, 0)
            downloadingPlaylistId = null
        }
    }

    fun removeOfflinePlaylist(id: String) {
        offline.removePlaylist(id)
        actionNotice = "Removed the download."
    }

    fun loadServerUpdate() {
        if (tokens?.role != "admin" || serverUpdateChecking) return
        viewModelScope.launch {
            serverUpdateChecking = true
            serverUpdateError = null
            try {
                serverUpdateStatus = authorized { token ->
                    api.get<ServerUpdateStatus>("/api/server/update", token)
                }
            } catch (error: Exception) {
                serverUpdateError = friendlyError(error)
            } finally {
                serverUpdateChecking = false
            }
        }
    }

    fun startServerUpdate() {
        if (serverUpdateBusy) return
        viewModelScope.launch {
            serverUpdateBusy = true
            serverUpdateError = null
            serverUpdateMessage = null
            try {
                val text = authorized { token -> api.raw("POST", "/api/server/update", token, "{}") }
                val message = try {
                    kotlinx.serialization.json.Json.parseToJsonElement(text)
                        .let { element ->
                            (element as? kotlinx.serialization.json.JsonObject)
                                ?.get("message")
                                ?.let { (it as? JsonPrimitive)?.content }
                        }
                } catch (_: Exception) {
                    null
                }
                serverUpdateMessage = message ?: "Updating the server. It restarts on its own when ready."
            } catch (error: Exception) {
                serverUpdateError = friendlyError(error)
            } finally {
                serverUpdateBusy = false
            }
        }
    }

    fun loadServerConnect() {
        if (tokens?.role != "admin") return
        viewModelScope.launch {
            try {
                serverConnectInfo = authorized { token ->
                    api.get<ServerConnectInfo>("/api/server/connect", token)
                }
            } catch (_: Exception) {
                // Older servers may not have the endpoint.
            }
        }
    }

    fun updateNormalizeLoudness(value: Boolean) {
        normalizeLoudness = value
        prefs.edit().putBoolean("normalizeLoudness", value).apply()
        player.onPreferencesChanged()
    }

    fun updateCrossfadeSeconds(value: Int) {
        crossfadeSeconds = value.coerceIn(0, 12)
        prefs.edit().putInt("crossfadeSeconds", crossfadeSeconds).apply()
        player.onPreferencesChanged()
    }

    fun currentVersionName(): String = BuildConfig.VERSION_NAME

    fun currentClientId(): String = clientId()

    fun serverQrUrl(): String = api.baseUrl() + "/api/server/connect/qr.png"

    fun checkForUpdates() {
        if (updateChecking) return
        viewModelScope.launch {
            updateChecking = true
            updateError = null
            updateNotice = null
            try {
                val release = GitHubUpdates.latestRelease()
                if (GitHubUpdates.isNewer(release.tag, currentVersionName())) {
                    if (availableUpdate?.version != release.version) {
                        // A newer release invalidates any previously downloaded APK.
                        downloadedUpdate?.delete()
                        downloadedUpdate = null
                        updateProgress = 0f
                    }
                    availableUpdate = release
                } else {
                    availableUpdate = null
                    downloadedUpdate = null
                    updateNotice = "You're up to date."
                }
            } catch (error: Exception) {
                updateError = friendlyError(error)
            } finally {
                updateChecking = false
            }
        }
    }

    fun updateAction() {
        val update = availableUpdate
        if (update == null) {
            checkForUpdates()
            return
        }
        val context = getApplication<Application>()
        if (!context.packageManager.canRequestPackageInstalls()) {
            needsInstallPermission = true
            return
        }
        val existing = downloadedUpdate?.takeIf { it.exists() }
        if (existing != null) {
            viewModelScope.launch {
                try {
                    updateError = null
                    withContext(Dispatchers.IO) { GitHubUpdates.installApk(context, existing) }
                    needsInstallPermission = false
                    updateNotice = "Installer opened. Confirm the install."
                } catch (error: Exception) {
                    updateError = friendlyError(error)
                }
            }
            return
        }
        if (updateDownloading) return
        viewModelScope.launch {
            updateDownloading = true
            updateError = null
            updateNotice = null
            updateProgress = 0f
            needsInstallPermission = false
            try {
                val file = withContext(Dispatchers.IO) {
                    GitHubUpdates.downloadApk(context, update) { progress ->
                        viewModelScope.launch(Dispatchers.Main) {
                            updateProgress = progress
                        }
                    }
                }
                downloadedUpdate = file
                withContext(Dispatchers.IO) { GitHubUpdates.installApk(context, file) }
                updateNotice = "Installer opened. Confirm the install."
            } catch (error: Exception) {
                updateError = friendlyError(error)
            } finally {
                updateDownloading = false
            }
        }
    }

    fun clearInstallPermissionPrompt() {
        needsInstallPermission = false
    }

    override fun onCleared() {
        stopBackgroundLoops()
        party.release()
        player.release()
        super.onCleared()
    }
}
