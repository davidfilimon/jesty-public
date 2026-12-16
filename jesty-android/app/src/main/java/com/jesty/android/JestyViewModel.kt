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
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.buildJsonArray
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put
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

    init {
        if (tokens != null) {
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
        }
    }

    fun loadAll() {
        if (tokens == null) return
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
            } catch (error: Exception) {
                libraryError = friendlyError(error)
            } finally {
                loadingLibrary = false
            }
            loadHome()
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
        authorized { token -> api.get<PlaylistDetails>("/api/playlists/$id", token) }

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
        player.release()
        super.onCleared()
    }
}
