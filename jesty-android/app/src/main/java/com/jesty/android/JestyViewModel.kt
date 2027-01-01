package com.jesty.android

import android.app.Application
import android.content.Intent
import android.content.SharedPreferences
import android.net.Uri
import android.provider.Settings
import android.os.Build
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import androidx.security.crypto.EncryptedSharedPreferences
import androidx.security.crypto.MasterKey
import coil.Coil
import coil.ImageLoader
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull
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
import kotlin.math.abs

internal data class AppPreferences(
    val prefs: SharedPreferences,
    val tokenPrefs: SharedPreferences?,
)

internal fun openAppPreferences(application: Application): AppPreferences {
    val legacy = application.getSharedPreferences("jesty", Application.MODE_PRIVATE)
    val secure = try {
        val masterKey = MasterKey.Builder(application)
            .setKeyScheme(MasterKey.KeyScheme.AES256_GCM)
            .build()
        EncryptedSharedPreferences.create(
            application,
            "jesty_secure",
            masterKey,
            EncryptedSharedPreferences.PrefKeyEncryptionScheme.AES256_SIV,
            EncryptedSharedPreferences.PrefValueEncryptionScheme.AES256_GCM,
        )
    } catch (_: Exception) {
        null
    }

    if (secure != null) {
        if (legacy.all.isNotEmpty()) {
            val editor = secure.edit()
            for ((key, value) in legacy.all) {
                if (secure.contains(key)) continue
                when (value) {
                    is String -> editor.putString(key, value)
                    is Boolean -> editor.putBoolean(key, value)
                    is Int -> editor.putInt(key, value)
                    is Long -> editor.putLong(key, value)
                    is Float -> editor.putFloat(key, value)
                    is Set<*> -> {
                        @Suppress("UNCHECKED_CAST")
                        editor.putStringSet(key, value.filterIsInstance<String>().toSet())
                    }
                }
            }
            editor.commit()
            legacy.edit().clear().commit()
        }
        return AppPreferences(secure, secure)
    }

    // Encryption unavailable or the keystore is corrupt: keep non-sensitive
    // preferences usable, but never persist tokens in plaintext. The session will
    // live in memory for this process only and require a fresh sign-in after restart.
    if (legacy.contains("tokens")) legacy.edit().remove("tokens").commit()
    return AppPreferences(legacy, null)
}

class JestyViewModel(application: Application) : AndroidViewModel(application) {
    private val preferences = openAppPreferences(application)
    private val prefs = preferences.prefs
    private val tokenPrefs = preferences.tokenPrefs
    private var memoryTokens: AuthTokens? = null
    private val api = ApiClient { serverUrl }
    private val searchCache = SearchCache()
    private val pendingPlaysFlushMutex = Mutex()

    var serverUrl by mutableStateOf(
        normalizeServerAddress(prefs.getString("serverUrl", null) ?: "")
            .ifEmpty { "http://10.0.2.2:5080" }
    )
        private set
    var savedServers by mutableStateOf(readSavedServers())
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
    var libraryMeta by mutableStateOf<LibraryMeta?>(null)
        private set
    val libraryPaged: Boolean
        get() = libraryMeta?.searchMode == "paged"
    var likedIds by mutableStateOf<Set<String>>(emptySet())
        private set
    var ratings by mutableStateOf<Map<String, Int>>(emptyMap())
        private set
    var playlists by mutableStateOf<List<PlaylistSummary>>(emptyList())
        private set
    var smartPlaylists by mutableStateOf<List<SmartPlaylistSummary>>(emptyList())
        private set
    var tasteProfile by mutableStateOf<TasteProfile?>(null)
        private set
    var tasteBusy by mutableStateOf(false)
        private set
    var tasteError by mutableStateOf<String?>(null)
        private set
    var home by mutableStateOf<HomeData?>(null)
        private set
    var homeLoading by mutableStateOf(false)
        private set
    var homeError by mutableStateOf<String?>(null)
        private set
    var homeFilters by mutableStateOf(HomeFilters())
        private set
    private var homeRefreshNonce: String? = null
    var normalizeLoudness by mutableStateOf(prefs.getBoolean("normalizeLoudness", true))
        private set
    var crossfadeSeconds by mutableStateOf(prefs.getInt("crossfadeSeconds", 0))
        private set
    var radioDjEnabled by mutableStateOf(prefs.getBoolean("radioDjEnabled", false))
        private set
    var radioDjEverySongs by mutableStateOf(prefs.getInt("radioDjEverySongs", 10).coerceIn(1, 15))
        private set
    var radioDjStatus by mutableStateOf<RadioDjStatus?>(null)
        private set
    var radioDjStatusLoading by mutableStateOf(false)
        private set
    var radioDjStatusError by mutableStateOf<String?>(null)
    var radioDjPreviewBusy by mutableStateOf(false)
        private set
    var radioDjPreviewPlaying by mutableStateOf(false)
        private set
    var radioDjPreviewError by mutableStateOf<String?>(null)
    var radioDjPreviewScript by mutableStateOf<String?>(null)
        private set
    var radioDjPreviewVoiceLabel by mutableStateOf<String?>(null)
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
    private var waitingForInstallPermission = false
    private var downloadedUpdate: java.io.File? = null

    init {
        EqualizerRuntime.initialize(application)
    }

    val player = PlayerController(this, application)
    val offline = OfflineStore(application)
    val pendingPlays = PendingPlays(application)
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
    /** A local play changed the listening log, so Home needs a rebuild. */
    var homeStale by mutableStateOf(false)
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
    var accountProfile by mutableStateOf<AccountProfile?>(null)
        private set
    var accountDeleteBusy by mutableStateOf(false)
        private set
    var accountDeleteError by mutableStateOf<String?>(null)
        private set
    var avatarVersion by mutableStateOf(0)
        private set
    var playlistCoverVersion by mutableStateOf(0)
        private set
    var importingSongs by mutableStateOf(false)
        private set
    var playlistImportBusy by mutableStateOf(false)
        private set
    var importNotice by mutableStateOf<String?>(null)
    var importError by mutableStateOf<String?>(null)
    var libraryLocation by mutableStateOf<LibraryLocation?>(null)
        private set
    var libraryLocationBusy by mutableStateOf(false)
        private set
    var libraryLocationNotice by mutableStateOf<String?>(null)
    var libraryLocationError by mutableStateOf<String?>(null)
    var genreStatus by mutableStateOf<GenreLookupStatus?>(null)
        private set
    var genreBusy by mutableStateOf(false)
        private set
    var genreError by mutableStateOf<String?>(null)
    var analysisStatus by mutableStateOf<AudioAnalysisStatus?>(null)
        private set
    var analysisBusy by mutableStateOf(false)
        private set
    var analysisError by mutableStateOf<String?>(null)
    var scanBusy by mutableStateOf(false)
        private set
    var scanMessage by mutableStateOf<String?>(null)
    var invites by mutableStateOf<List<Invite>>(emptyList())
        private set
    var adminUsers by mutableStateOf<List<AdminUserSummary>>(emptyList())
        private set
    var passwordReset by mutableStateOf<AdminPasswordReset?>(null)
    var resetBusyId by mutableStateOf<String?>(null)
        private set
    var adminError by mutableStateOf<String?>(null)
    var requireInvite by mutableStateOf(false)
        private set
    var settingsLoaded by mutableStateOf(false)
        private set
    var settingsBusy by mutableStateOf(false)
        private set
    var settingsError by mutableStateOf<String?>(null)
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
    private var messagesJob: Job? = null
    private var lastOfflineSyncAt = 0L
    private var syncingOffline = false
    private val tokenRefreshMutex = Mutex()
    private var radioDjStatusLoaded = false
    private var radioDjPreviewPlayer: android.media.MediaPlayer? = null
    private var radioDjPreviewFile: File? = null
    private var radioDjPreviewSeq = 0

    init {
        if (tokens != null) {
            activateOffline()
            startBackgroundLoops()
            viewModelScope.launch { loadAll() }
        }
    }

    private fun readTokens(): AuthTokens? {
        val store = tokenPrefs ?: return memoryTokens
        val raw = store.getString("tokens", null) ?: return null
        return try {
            JestyJson.decodeFromString<AuthTokens>(raw)
        } catch (_: Exception) {
            // A corrupt keystore value must not crash startup or leave a bad blob.
            store.edit().remove("tokens").commit()
            null
        }
    }

    private fun updateTokens(value: AuthTokens?) {
        tokens = value
        val store = tokenPrefs
        if (store == null) {
            memoryTokens = value
            return
        }
        val editor = store.edit()
        if (value == null) {
            editor.remove("tokens")
        } else {
            editor.putString("tokens", JestyJson.encodeToString(value))
        }
        // Tokens must reach disk before the process can be killed, so a login or
        // rotation is never lost on the next launch.
        editor.commit()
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
        serverUrl = normalizeServerAddress(value).ifEmpty { value.trim() }
        prefs.edit().putString("serverUrl", serverUrl).apply()
    }

    private fun readSavedServers(): List<SavedServer> {
        val raw = prefs.getString("savedServers", null) ?: return emptyList()
        return try {
            JestyJson.decodeFromString<List<SavedServer>>(raw)
        } catch (_: Exception) {
            emptyList()
        }
    }

    private fun persistSavedServers(servers: List<SavedServer>) {
        savedServers = servers
        prefs.edit().putString("savedServers", JestyJson.encodeToString(servers)).apply()
    }

    fun rememberServer(rawUrl: String, name: String = "") {
        val url = rawUrl.trim().trimEnd('/')
        if (url.isEmpty()) return
        val trimmedName = name.trim()
        val existing = savedServers
        val index = existing.indexOfFirst { it.url == url }
        val updated = when {
            index < 0 -> listOf(SavedServer(url, trimmedName)) + existing
            trimmedName.isNotEmpty() -> existing.toMutableList().also {
                it[index] = it[index].copy(name = trimmedName)
            }
            else -> existing
        }
        if (updated != existing) persistSavedServers(updated)
    }

    fun renameServer(url: String, name: String) {
        val trimmed = name.trim()
        val updated = savedServers.map { if (it.url == url) it.copy(name = trimmed) else it }
        if (updated != savedServers) persistSavedServers(updated)
    }

    fun removeServer(url: String) {
        val updated = savedServers.filterNot { it.url == url }
        if (updated != savedServers) persistSavedServers(updated)
    }

    fun selectServer(url: String) {
        updateServerUrl(url)
    }

    /// Checks that the typed address is a reachable Jesty server before saving it.
    /// A bare host or host:port gets http:// automatically.
    suspend fun isServerReachable(rawUrl: String): Boolean {
        val url = normalizeServerAddress(rawUrl)
        if (url.isEmpty()) return false
        val uri = Uri.parse(url)
        val scheme = uri.scheme?.lowercase()
        if ((scheme != "http" && scheme != "https") || uri.host.isNullOrBlank()) return false
        return ApiClient { url }.health()
    }

    fun applyConnectUrl(url: String, invite: String?) {
        // A pairing link belongs to the login screen; never persist it across an
        // active session where it would apply silently after sign-out.
        if (tokens != null) return
        val cleaned = normalizeServerAddress(url)
        val uri = Uri.parse(cleaned)
        val scheme = uri.scheme?.lowercase()
        if ((scheme != "http" && scheme != "https") || uri.host.isNullOrBlank()) return
        pendingConnectUrl = cleaned
        pendingConnectInvite = invite?.trim()?.takeIf { it.isNotBlank() }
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
            val accessToken = tokenRefreshMutex.withLock {
                val latest = tokens
                // Sign-out or a different sign-in happened since the 401: never
                // run this account's operation with the new account's token.
                if (latest == null || latest.userId != current.userId) {
                    throw ApiException(401, "Sign in again.")
                }
                if (latest.accessToken != current.accessToken) {
                    latest.accessToken
                } else {
                    val refreshToken = latest.refreshToken.takeIf { it.isNotBlank() }
                        ?: throw ApiException(401, "Sign in again.")
                    val refreshed = try {
                        // The server rotates the refresh token as soon as it answers;
                        // a cancelled screen/tab must not drop the new pair and leave
                        // the next request signing the user out.
                        withContext(NonCancellable) {
                            val body = buildJsonObject { put("refreshToken", refreshToken) }.toString()
                            JestyJson.decodeFromString<AuthTokens>(
                                api.raw("POST", "/api/auth/refresh", body = body)
                            )
                        }
                    } catch (refreshError: ApiException) {
                        // Only drop the session if it is still the one whose refresh
                        // token the server rejected; a sign-out or a new sign-in that
                        // happened meanwhile must win.
                        val currentTokens = tokens
                        if (refreshError.status == 401
                            && currentTokens?.userId == current.userId
                            && currentTokens.refreshToken == refreshToken
                        ) {
                            expireSession()
                        }
                        throw refreshError
                    }
                    val latestAfter = tokens
                    if (latestAfter == null || latestAfter.userId != current.userId) {
                        throw ApiException(401, "Sign in again.")
                    }
                    if (latestAfter.refreshToken != refreshToken) {
                        // A different sign-in happened while this refresh was in
                        // flight; use its fresh access token instead of reviving the
                        // old account's tokens.
                        latestAfter.accessToken
                    } else {
                        updateTokens(refreshed)
                        refreshed.accessToken
                    }
                }
            }
            block(accessToken)
        }
    }

    private fun expireSession() {
        if (tokens == null) return
        stopBackgroundLoops()
        party.reset()
        player.stop()
        // Same full reset as signing out, so an expired admin session does not
        // leave admin state behind for the next account that signs in.
        clearLocalSession(removeDownloads = false)
    }

    suspend fun <T> withApi(block: suspend (ApiClient, String) -> T): T =
        authorized { token -> block(api, token) }

    private fun activateOffline() {
        val current = tokens ?: return
        offline.activate(current.userId, serverUrl)
        pendingPlays.activate(current.userId, serverUrl)
    }

    private fun startBackgroundLoops() {
        presenceJob?.cancel()
        devicesJob?.cancel()
        messagesJob?.cancel()
        presenceJob = viewModelScope.launch {
            while (isActive) {
                sendPresenceNow()
                flushPendingPlays()
                delay(20_000)
            }
        }
        devicesJob = viewModelScope.launch {
            while (isActive) {
                pollDevices()
                delay(5_000)
            }
        }
        // The unread badge belongs to the whole app, not only the Friends tab.
        messagesJob = viewModelScope.launch {
            while (isActive) {
                loadMessageThreadsSuspend()
                delay(15_000)
            }
        }
    }

    private fun stopBackgroundLoops() {
        presenceJob?.cancel()
        devicesJob?.cancel()
        messagesJob?.cancel()
        presenceJob = null
        devicesJob = null
        messagesJob = null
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
        // Clear the local session immediately; revoking the refresh token is best
        // effort and must never hold the user on a spinner while offline.
        stopBackgroundLoops()
        party.reset()
        player.stop()
        clearLocalSession(removeDownloads = false)
        if (current != null) {
            viewModelScope.launch {
                try {
                    withTimeoutOrNull(2_000) {
                        val body = buildJsonObject { put("refreshToken", current.refreshToken) }.toString()
                        api.send("POST", "/api/auth/logout", body = body)
                    }
                } catch (_: Exception) {
                    // Signing out locally must succeed even if the server is unreachable.
                }
            }
        }
    }

    fun clearAccountDeleteError() {
        accountDeleteError = null
    }

    fun deleteAccount() {
        if (accountDeleteBusy) return
        viewModelScope.launch {
            accountDeleteBusy = true
            accountDeleteError = null
            try {
                authorized { token -> api.send("DELETE", "/api/account", token) }
                stopBackgroundLoops()
                party.reset()
                player.stop()
                clearLocalSession(removeDownloads = true)
            } catch (error: Exception) {
                accountDeleteError = friendlyError(error)
            } finally {
                accountDeleteBusy = false
            }
        }
    }

    private fun clearLocalSession(removeDownloads: Boolean) {
        updateTokens(null)
        if (removeDownloads) offline.removeAll()
        offline.deactivate()
        pendingPlays.deactivate()
        songs = emptyList()
        libraryMeta = null
        likedIds = emptySet()
        ratings = emptyMap()
        playlists = emptyList()
        smartPlaylists = emptyList()
        tasteProfile = null
        tasteBusy = false
        tasteError = null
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
        accountProfile = null
        libraryLocation = null
        stopRadioDjPreview()
        radioDjStatus = null
        radioDjStatusError = null
        radioDjStatusLoaded = false
        genreStatus = null
        analysisStatus = null
        invites = emptyList()
        adminUsers = emptyList()
        passwordReset = null
        settingsLoaded = false
        socialError = null
        socialNotice = null
        pendingConnectUrl = null
        pendingConnectInvite = null
        lyricsCache.clear()
        searchCache.clear()
        clearImageCaches()
    }

    private fun clearImageCaches() {
        try {
            val app = getApplication<Application>()
            val previous = Coil.imageLoader(app)
            // Swap the singleton first so in-flight requests from the previous
            // account are cancelled when the old loader shuts down.
            Coil.setImageLoader(ImageLoader.Builder(app).build())
            previous.memoryCache?.clear()
            viewModelScope.launch(Dispatchers.IO) {
                try {
                    previous.diskCache?.clear()
                } catch (_: Exception) {
                    // Best effort; the old cache is discarded with the loader.
                } finally {
                    previous.shutdown()
                }
            }
        } catch (_: Exception) {
            // Coil is optional to clear; signing out must still finish.
        }
    }

    fun loadAll() {
        if (tokens == null) return
        activateOffline()
        viewModelScope.launch { loadAllSuspend() }
    }

    suspend fun loadAllSuspend() {
        if (tokens == null) return
        loadingLibrary = true
        libraryError = null
        try {
            val meta = try {
                authorized { token -> api.get<LibraryMeta>("/api/library/meta", token) }
            } catch (_: Exception) {
                null
            }
            val paged = meta?.searchMode == "paged"
            val loadedSongs = if (paged) {
                emptyList()
            } else {
                authorized { token -> api.get<List<Song>>("/api/songs", token) }
            }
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
            libraryMeta = meta ?: LibraryMeta(
                songCount = loadedSongs.size,
                libraryVersion = "",
                searchMode = "full",
                threshold = 0,
            )
            likedIds = liked.map { it.id }.toSet()
            playlists = loadedPlaylists
            ratings = ratingList.associate { it.songId to it.rating }
            smartPlaylists = smart
            tasteProfile = try {
                authorized { token -> api.get<TasteProfile>("/api/account/taste", token) }
            } catch (_: Exception) {
                tasteProfile
            }
            offline.applyOfflineMode(false)
            libraryError = null
        } catch (error: Exception) {
            if (offline.playlists.isNotEmpty()) {
                songs = offline.allSongs()
                libraryMeta = null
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
        kotlinx.coroutines.coroutineScope {
            launch { loadHomeSuspend() }
            launch { loadReleasesSuspend() }
            launch { flushPendingPlays() }
            launch { syncDownloadedPlaylists() }
        }
        loadAccountProfile()
        loadSharedPlaylists()
        party.restore()
    }

    fun loadHome(fresh: Boolean = false) {
        if (tokens == null) return
        viewModelScope.launch { loadHomeSuspend(fresh) }
    }

    suspend fun loadHomeSuspend(fresh: Boolean = false) {
        if (tokens == null) return
        if (fresh) homeRefreshNonce = UUID.randomUUID().toString()
        homeLoading = true
        homeError = null
        try {
            val params = mutableListOf<String>()
            val filters = homeFilters
            if (filters.preset != HomePreset.ForYou) {
                params.add("preset=${Uri.encode(filters.preset.id)}")
            }
            if (abs(filters.familiarity - 0.5) > 0.001) {
                params.add("familiarity=${String.format(Locale.US, "%.2f", filters.familiarity)}")
            }
            if (filters.hideRecent) params.add("hideRecent=true")
            if (filters.likedArtistsOnly) params.add("likedArtistsOnly=true")
            filters.genre?.trim()?.takeIf { it.isNotEmpty() }?.let {
                params.add("genre=${Uri.encode(it)}")
            }
            filters.origin?.trim()?.takeIf { it.isNotEmpty() }?.let {
                params.add("origin=${Uri.encode(it)}")
            }
            filters.yearFrom?.let { params.add("yearFrom=$it") }
            filters.yearTo?.let { params.add("yearTo=$it") }
            filters.energy?.let {
                params.add("energy=${String.format(Locale.US, "%.2f", it)}")
            }
            filters.valence?.let {
                params.add("valence=${String.format(Locale.US, "%.2f", it)}")
            }
            homeRefreshNonce?.takeIf { it.isNotBlank() }?.let {
                params.add("refresh=${Uri.encode(it)}")
            }
            val path = "/api/home" + if (params.isEmpty()) "" else "?" + params.joinToString("&")
            home = authorized { token -> api.get<HomeData>(path, token) }
            homeStale = false
        } catch (error: Exception) {
            homeError = friendlyError(error)
        } finally {
            homeLoading = false
        }
    }

    suspend fun refreshHomeNow() = loadHomeSuspend(true)

    suspend fun refreshLibraryNow() = loadAllSuspend()

    fun refreshLibraryIfChanged() {
        if (tokens == null || loadingLibrary) return
        viewModelScope.launch {
            val meta = try {
                authorized { token -> api.get<LibraryMeta>("/api/library/meta", token) }
            } catch (_: Exception) {
                return@launch
            }
            val current = libraryMeta
            if (current == null || meta.libraryVersion != current.libraryVersion ||
                meta.searchMode != current.searchMode) {
                loadAllSuspend()
                return@launch
            }
            // Only the shelves whose server stamp moved are reloaded.
            if ((meta.likedVersion ?: "") != (current.likedVersion ?: "")) {
                try {
                    likedIds = authorized { token -> api.get<List<Song>>("/api/songs/liked", token) }
                        .map { it.id }.toSet()
                    searchCache.clear()
                    homeStale = true
                } catch (_: Exception) {
                    // Keep the current likes; the next resume retries.
                }
            }
            if ((meta.ratingsVersion ?: "") != (current.ratingsVersion ?: "")) {
                try {
                    ratings = authorized { token -> api.get<List<SongRatingInfo>>("/api/ratings", token) }
                        .associate { it.songId to it.rating }
                } catch (_: Exception) {
                    // Keep the current ratings.
                }
            }
            if ((meta.playlistsVersion ?: "") != (current.playlistsVersion ?: "")) {
                loadPlaylistsNow()
                playlistCoverVersion += 1
            }
            if ((meta.messagesVersion ?: "") != (current.messagesVersion ?: "")) {
                loadMessageThreadsSuspend()
            }
            if ((meta.profileVersion ?: "") != (current.profileVersion ?: "")) {
                avatarVersion += 1
                loadAccountProfile()
                try {
                    tasteProfile = authorized { token -> api.get<TasteProfile>("/api/account/taste", token) }
                } catch (_: Exception) {
                    // Older servers may not have a taste profile.
                }
            }
            if ((meta.homeVersion ?: "") != (current.homeVersion ?: "")) {
                homeStale = true
            }
            if ((meta.sharedPlaylistsVersion ?: "") != (current.sharedPlaylistsVersion ?: "")) {
                loadSharedPlaylists()
            }
            libraryMeta = meta
            // A downloaded playlist may have gained songs on another device.
            syncDownloadedPlaylists(force = true)
        }
    }

    fun updateHomeFilters(next: HomeFilters) {
        if (next == homeFilters) return
        homeFilters = next
        loadHome()
    }

    fun refreshLibrary() {
        loadAll()
    }

    fun toggleLike(song: Song) {
        val wasLiked = song.id in likedIds
        likedIds = if (wasLiked) likedIds - song.id else likedIds + song.id
        searchCache.clear()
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

    fun streamUrl(ticket: PlaybackTicket, songId: String? = null): String {
        val base = api.baseUrl().trimEnd('/')
        val raw = ticket.streamUrl.trim()
        val lower = raw.lowercase()
        // Only http(s) or a same-server absolute path; anything else falls back
        // to this song's own stream endpoint.
        val path = when {
            lower.startsWith("http://") || lower.startsWith("https://") -> raw
            raw.startsWith("/") && !raw.startsWith("//") -> base + raw
            songId != null -> "$base/api/songs/$songId/stream"
            else -> "$base/"
        }
        val value = ticket.ticket
        if (value.isNullOrBlank()) return path
        val separator = if (path.contains("?")) "&" else "?"
        return path + separator + "ticket=" + Uri.encode(value)
    }

    fun coverUrl(songId: String): String = api.baseUrl() + "/api/songs/$songId/cover"

    fun artworkUrl(songId: String, ticket: String): String =
        api.baseUrl() + "/api/songs/$songId/artwork?ticket=" + Uri.encode(ticket)

    fun playlistCoverUrl(playlistId: String): String =
        api.baseUrl() + "/api/playlists/$playlistId/cover?v=$playlistCoverVersion"

    suspend fun fetchPlaylist(id: String): PlaylistDetails =
        try {
            authorized { token -> api.get<PlaylistDetails>("/api/playlists/$id", token) }
        } catch (error: Exception) {
            val local = offline.playlists.firstOrNull { it.id == id } ?: throw error
            offline.details(local)
        }

    suspend fun fetchSmartPlaylist(id: String): SmartPlaylistDetails =
        authorized { token -> api.get<SmartPlaylistDetails>("/api/smart-playlists/$id", token) }

    suspend fun fetchLibraryMeta(modeOverride: String? = null): LibraryMeta {
        val path = if (modeOverride.isNullOrBlank()) "/api/library/meta" else "/api/library/meta?mode=${Uri.encode(modeOverride)}"
        val meta = authorized { token -> api.get<LibraryMeta>(path, token) }
        libraryMeta = meta
        return meta
    }

    suspend fun fetchSongsPage(
        query: String = "",
        page: Int = 1,
        pageSize: Int = 60,
        sort: String = "title",
        direction: String = "asc",
        likedOnly: Boolean = false,
        artist: String? = null,
        album: String? = null,
    ): PagedSongs {
        val usePopularity = query.isNotBlank() &&
            sort.equals("title", ignoreCase = true) &&
            direction.equals("asc", ignoreCase = true)
        val effectiveSort = if (usePopularity) "popularity" else sort
        val effectiveDirection = if (usePopularity) "desc" else direction
        val params = mutableListOf(
            "page=$page",
            "pageSize=$pageSize",
            "sort=${Uri.encode(effectiveSort)}",
            "direction=${Uri.encode(effectiveDirection)}",
        )
        if (query.isNotBlank()) params.add("q=${Uri.encode(query.trim())}")
        if (!artist.isNullOrBlank()) params.add("artist=${Uri.encode(artist.trim())}")
        if (!album.isNullOrBlank()) params.add("album=${Uri.encode(album.trim())}")
        val path = (if (likedOnly) "/api/songs/liked" else "/api/songs") +
            "?" + params.joinToString("&")
        return authorized { token -> api.get<PagedSongs>(path, token) }
    }

    suspend fun fetchAlbumSongs(album: String, artist: String? = null): List<Song> {
        val trimmed = album.trim()
        if (trimmed.isEmpty()) return emptyList()
        val target = normalizeSearchText(trimmed)
        val artistFilter = artist?.trim()?.takeIf { it.isNotEmpty() }?.let { primaryArtistName(it) }
            ?.takeIf {
                it.isNotBlank() &&
                    !it.equals("Various artists", ignoreCase = true) &&
                    !it.equals("Unknown artist", ignoreCase = true)
            }
        val collected = mutableListOf<Song>()
        var page = 1
        while (page <= 100) {
            val result = fetchSongsPage(
                page = page,
                pageSize = 200,
                sort = "title",
                direction = "asc",
                album = trimmed,
                artist = artistFilter,
            )
            collected += result.songs
            if (!result.hasMore) break
            page = result.page + 1
        }
        val matched = if (target.isEmpty()) {
            collected
        } else {
            collected.filter { normalizeSearchText(it.album.orEmpty()) == target }
        }
        return matched.ifEmpty { collected }.sortedBy { it.filePath.lowercase() }
    }

    suspend fun fetchTasteProfile(): TasteProfile =
        authorized { token -> api.get<TasteProfile>("/api/account/taste", token) }

    fun loadTasteProfile() {
        if (tokens == null) return
        viewModelScope.launch {
            try {
                tasteProfile = fetchTasteProfile()
                tasteError = null
            } catch (_: Exception) {
                // Older servers may not have a taste profile endpoint.
            }
        }
    }

    suspend fun saveTasteProfile(
        genres: List<String>,
        origins: List<String>,
        artists: List<String>,
    ): TasteProfile {
        val body = JestyJson.encodeToString(
            TasteProfileUpdate(genres = genres, origins = origins, artists = artists),
        )
        val updated = authorized { token ->
            api.put<TasteProfile>("/api/account/taste", token, body)
        }
        tasteProfile = updated
        tasteError = null
        try {
            smartPlaylists = authorized { token -> api.get<List<SmartPlaylistSummary>>("/api/smart-playlists", token) }
        } catch (_: Exception) {
            // Keep the current list if the refresh fails.
        }
        home = null
        loadHome()
        return updated
    }

    suspend fun createSmartPlaylist(name: String, rules: SmartPlaylistRules): SmartPlaylistDetails {
        val body = JestyJson.encodeToString(SmartPlaylistWrite(name = name, rules = rules))
        val created = authorized { token ->
            api.post<SmartPlaylistDetails>("/api/smart-playlists", token, body)
        }
        refreshSmartPlaylistsAfterChange()
        return created
    }

    suspend fun updateSmartPlaylist(
        id: String,
        name: String,
        rules: SmartPlaylistRules,
    ): SmartPlaylistDetails {
        val body = JestyJson.encodeToString(SmartPlaylistWrite(name = name, rules = rules))
        val updated = authorized { token ->
            api.put<SmartPlaylistDetails>("/api/smart-playlists/$id", token, body)
        }
        refreshSmartPlaylistsAfterChange()
        return updated
    }

    suspend fun deleteSmartPlaylist(id: String) {
        authorized { token -> api.send("DELETE", "/api/smart-playlists/$id", token) }
        refreshSmartPlaylistsAfterChange()
    }

    private suspend fun refreshSmartPlaylistsAfterChange() {
        try {
            smartPlaylists = authorized { token -> api.get<List<SmartPlaylistSummary>>("/api/smart-playlists", token) }
        } catch (_: Exception) {
            // Keep the current list if the refresh fails.
        }
        home = null
        loadHome()
    }

    suspend fun fetchRecap(year: Int): YearRecap =
        authorized { token -> api.get<YearRecap>("/api/recap?year=$year", token) }

    suspend fun fetchRadio(query: String, country: String = "", tag: String = ""): List<RadioStation> {
        val params = mutableListOf("limit=48")
        if (query.isNotBlank()) params.add("q=${Uri.encode(query.trim())}")
        if (country.isNotBlank()) params.add("country=${Uri.encode(country)}")
        if (tag.isNotBlank()) params.add("tag=${Uri.encode(tag)}")
        return authorized { token -> api.get<List<RadioStation>>("/api/radio/search?${params.joinToString("&")}", token) }
    }

    suspend fun fetchRadioCountries(): List<RadioCountry> =
        authorized { token -> api.get<List<RadioCountry>>("/api/radio/countries", token) }

    suspend fun fetchRecommendations(
        exclude: List<String>,
        seedSongId: String?,
        count: Int,
        filters: HomeFilters? = null,
        stationStartedAt: String? = null,
    ): List<Recommendation> {
        val body = buildJsonObject {
            put("exclude", buildJsonArray { exclude.forEach { add(kotlinx.serialization.json.JsonPrimitive(it)) } })
            if (seedSongId != null) put("seedSongId", seedSongId)
            put("count", count)
            if (filters != null) {
                put(
                    "filters",
                    buildJsonObject {
                        put("preset", filters.preset.id)
                        put("familiarity", filters.familiarity)
                        put("hideRecent", filters.hideRecent)
                        put("likedArtistsOnly", filters.likedArtistsOnly)
                        filters.genre?.takeIf { it.isNotBlank() }?.let { put("genre", it) }
                        filters.origin?.takeIf { it.isNotBlank() }?.let { put("origin", it) }
                        put("sameType", filters.sameType)
                        filters.yearFrom?.let { put("yearFrom", it) }
                        filters.yearTo?.let { put("yearTo", it) }
                        filters.energy?.let { put("energy", it) }
                        filters.valence?.let { put("valence", it) }
                    },
                )
            }
            if (stationStartedAt != null) put("stationStartedAt", stationStartedAt)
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
                // A downloaded playlist picks up the new song right away.
                syncDownloadedPlaylists(force = true)
            } catch (error: Exception) {
                actionError = friendlyError(error)
            }
        }
    }

    suspend fun recordPlay(songId: String, sessionId: String, reason: String?) {
        val generation = pendingPlays.currentGeneration
        try {
            authorized { token ->
                val body = buildJsonObject {
                    put("sessionId", sessionId)
                    put("device", "android")
                    if (reason != null) put("recommendationReason", reason)
                }.toString()
                api.send("POST", "/api/songs/$songId/played", token, body)
            }
            // The listening log steers Home; rebuild it next time Home is shown.
            homeStale = true
        } catch (error: Exception) {
            if (error is ApiException && error.status == 0) {
                pendingPlays.queuePlay(songId, sessionId, generation)
            }
        }
    }

    suspend fun recordListened(
        songId: String,
        sessionId: String,
        listenedSeconds: Int,
        completed: Boolean,
    ) {
        val generation = pendingPlays.currentGeneration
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
            homeStale = true
        } catch (error: Exception) {
            if (error is ApiException && error.status == 0) {
                pendingPlays.queueResult(songId, sessionId, listenedSeconds, completed, generation)
            }
        }
    }

    private suspend fun flushPendingPlays() {
        val current = tokens ?: return
        if (pendingPlays.entries.isEmpty()) return
        // Several triggers (presence loop, foreground, flush after a play) can
        // overlap; only one replay loop may run at a time.
        if (!pendingPlaysFlushMutex.tryLock()) return
        try {
            val generation = pendingPlays.currentGeneration
            val ownerId = current.userId
            while (pendingPlays.entries.isNotEmpty() && pendingPlays.currentGeneration == generation) {
                if (tokens?.userId != ownerId) return
                val entry = pendingPlays.entries.first()
                try {
                    authorized { token ->
                        when (entry.kind) {
                            "play" -> {
                                val body = buildJsonObject {
                                    put("sessionId", entry.sessionId)
                                    put("device", "android")
                                }.toString()
                                api.send("POST", "/api/songs/${entry.songId}/played", token, body)
                            }
                            else -> {
                                val body = buildJsonObject {
                                    put("sessionId", entry.sessionId)
                                    put("listenedSeconds", entry.listenedSeconds ?: 0)
                                    put("completed", entry.completed ?: false)
                                    put("skipped", entry.skipped ?: true)
                                }.toString()
                                api.send("POST", "/api/songs/${entry.songId}/listened", token, body)
                            }
                        }
                    }
                    pendingPlays.remove(entry.id, generation)
                } catch (error: Exception) {
                    val status = (error as? ApiException)?.status ?: 0
                    // Unreachable, signed out, throttled or a server hiccup: keep
                    // this one and the rest for a later attempt instead of losing
                    // listens (same rule as the web client).
                    if (status == 0 || status == 401 || status == 403 || status == 429 || status >= 500) {
                        return
                    }
                    // The request itself is invalid (deleted song, bad payload):
                    // drop it so it never blocks the queue behind it.
                    pendingPlays.remove(entry.id, generation)
                }
            }
        } finally {
            pendingPlaysFlushMutex.unlock()
        }
    }

    private suspend fun syncDownloadedPlaylists(force: Boolean = false) {
        val current = tokens ?: return
        if (syncingOffline || offline.downloadingPlaylistId != null) return
        val records = offline.playlists
        if (records.isEmpty()) return
        val now = System.currentTimeMillis()
        if (!force && now - lastOfflineSyncAt < 60_000) return
        syncingOffline = true
        lastOfflineSyncAt = now
        val generation = offline.currentGeneration()
        val ownerId = current.userId
        try {
            for (record in records) {
                if (offline.downloadingPlaylistId != null) break
                if (offline.currentGeneration() != generation || tokens?.userId != ownerId) break
                val details = try {
                    authorized { token -> api.get<PlaylistDetails>("/api/playlists/${record.id}", token) }
                } catch (_: Exception) {
                    // Removed on the server or unreachable: keep the offline copy.
                    continue
                }
                if (offline.currentGeneration() != generation || tokens?.userId != ownerId) break
                if (details.songs.isEmpty()) continue
                val localIds = record.songs.map { it.id }.toSet()
                val serverIds = details.songs.map { it.id }.toSet()
                // A track whose file vanished from the cache must be fetched again
                // even though the playlist contents still match the server.
                val missingLocal = record.songs.any { offline.localFile(it.id) == null }
                if (localIds != serverIds || missingLocal) {
                    downloadPlaylist(details, preserveSavedAt = record.savedAt)?.join()
                } else if (details.updatedAt != record.updatedAt) {
                    if (offline.currentGeneration() != generation || tokens?.userId != ownerId) break
                    withContext(Dispatchers.IO) {
                        offline.savePlaylist(
                            record.copy(
                                name = details.name,
                                updatedAt = details.updatedAt,
                                hasCover = details.hasCover,
                                ownerUsername = details.ownerUsername,
                            )
                        )
                    }
                }
            }
        } finally {
            syncingOffline = false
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

    private suspend fun applyDeviceCommand(command: DeviceCommand) {
        when (command.type) {
            "pause" -> if (player.isPlaying) player.runPartyCommand { player.togglePlayPause() }
            "play" -> {
                val songId = command.songId
                if (songId != null) {
                    val song = songs.firstOrNull { it.id == songId } ?: try {
                        withApi { api, token -> api.get<Song>("/api/songs/$songId", token) }
                    } catch (failure: CancellationException) {
                        throw failure
                    } catch (_: Exception) {
                        null
                    }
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
        viewModelScope.launch { loadFriendsSuspend() }
    }

    suspend fun loadFriendsSuspend() {
        if (tokens == null) return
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

    suspend fun refreshFriendsNow() = loadFriendsSuspend()

    fun loadMessageThreads() {
        if (tokens == null) return
        viewModelScope.launch { loadMessageThreadsSuspend() }
    }

    private suspend fun loadMessageThreadsSuspend() {
        if (tokens == null) return
        try {
            val threads = authorized { token -> api.get<List<MessageThread>>("/api/messages/threads", token) }
            messageThreads = threads
            unreadMessages = threads.sumOf { it.unreadCount }
        } catch (_: Exception) {
            // Keep the current thread list.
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
        artist: String? = null,
        album: String? = null,
        albumArtist: String? = null,
        albumCoverUrl: String? = null,
        albumUrl: String? = null,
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
                        if (!artist.isNullOrBlank()) put("artist", artist.trim())
                        if (!album.isNullOrBlank()) put("album", album.trim())
                        if (!albumArtist.isNullOrBlank()) put("albumArtist", albumArtist.trim())
                        if (!albumCoverUrl.isNullOrBlank()) put("albumCoverUrl", albumCoverUrl)
                        if (!albumUrl.isNullOrBlank()) put("albumUrl", albumUrl)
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

    /// Drops every cached search response so the next search hits the server
    /// (used by a manual refresh / pull-to-refresh).
    fun invalidateSearchCache() {
        searchCache.clear()
    }

    /// Reads a cached unified search response without hitting the network. Used
    /// by the screens to paint cache hits before the debounce timer fires.
    fun cachedSearch(
        query: String,
        limit: Int? = null,
        likedOnly: Boolean = false,
    ): UnifiedSearchResponse? {
        val trimmed = query.trim()
        if (trimmed.isEmpty()) return null
        searchCache.invalidateForVersion(libraryMeta?.libraryVersion)
        return searchCache.get(trimmed, likedOnly, limit)
    }

    suspend fun searchLibrary(
        query: String,
        limit: Int? = null,
        likedOnly: Boolean = false,
    ): UnifiedSearchResponse {
        val trimmed = query.trim()
        searchCache.invalidateForVersion(libraryMeta?.libraryVersion)
        if (trimmed.isEmpty()) return UnifiedSearchResponse(query = "")
        searchCache.get(trimmed, likedOnly, limit)?.let { return it }
        val params = mutableListOf("q=${Uri.encode(trimmed)}")
        if (limit != null) params.add("limit=${limit.coerceIn(1, SEARCH_MAX_LIMIT)}")
        if (likedOnly) params.add("liked=true")
        val path = "/api/search?" + params.joinToString("&")
        val response = authorized { token -> api.get<UnifiedSearchResponse>(path, token) }
        searchCache.put(trimmed, response, likedOnly, limit)
        return response
    }

    suspend fun searchUsers(query: String): List<UserSearchResult> {
        val trimmed = query.trim()
        if (trimmed.length < 2) return emptyList()
        return authorized { token ->
            api.get<List<UserSearchResult>>("/api/users/search?q=${Uri.encode(trimmed)}", token)
        }
    }

    suspend fun searchArtists(query: String, limit: Int = 8): List<ArtistSearchResult> {
        val trimmed = query.trim()
        if (trimmed.length < 2) return emptyList()
        return try {
            authorized { token ->
                api.get<List<ArtistSearchResult>>(
                    "/api/artists/search?q=${Uri.encode(trimmed)}&limit=$limit",
                    token,
                )
            }
        } catch (_: Exception) {
            searchArtistsLocally(trimmed, limit)
        }
    }

    private fun searchArtistsLocally(query: String, limit: Int): List<ArtistSearchResult> {
        val needle = normalizeSearchText(query)
        if (needle.length < 2) return emptyList()
        val grouped = linkedMapOf<String, ArtistSearchResult>()
        for (song in songs) {
            val lead = primaryArtistName(song.artist)
            if (lead.isEmpty()) continue
            val key = normalizeSearchText(lead)
            if (!key.contains(needle)) continue
            val popularity = maxOf(0, song.externalPopularity ?: 0).toLong()
            val existing = grouped[key]
            grouped[key] = if (existing != null) {
                existing.copy(
                    songCount = existing.songCount + 1,
                    coverSongId = existing.coverSongId ?: song.id,
                    popularity = existing.popularity + popularity,
                )
            } else {
                ArtistSearchResult(
                    name = lead,
                    songCount = 1,
                    coverSongId = song.id,
                    popularity = popularity,
                )
            }
        }
        return grouped.entries
            .sortedWith(
                compareBy<Map.Entry<String, ArtistSearchResult>> {
                    when {
                        it.key == needle -> 0
                        it.key.startsWith(needle) -> 1
                        else -> 2
                    }
                }.thenByDescending { it.value.songCount }
                    .thenByDescending { it.value.popularity }
                    .thenBy { it.value.name.lowercase() },
            )
            .take(limit)
            .map { it.value }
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
            val previous = sharedPlaylists
            sharedPlaylists = sharedPlaylists.map { item ->
                if (item.id == id) item.copy(dismissed = dismissed) else item
            }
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
                sharedPlaylists = previous
                socialError = friendlyError(error)
            }
        }
    }

    fun loadReleases() {
        if (tokens == null) return
        viewModelScope.launch { loadReleasesSuspend() }
    }

    suspend fun loadReleasesSuspend() {
        if (tokens == null) return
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

    fun downloadPlaylist(playlist: PlaylistDetails, preserveSavedAt: String? = null): Job? {
        if (offline.downloadingPlaylistId != null) return null
        val generation = offline.currentGeneration()
        val app = getApplication<Application>()
        return viewModelScope.launch {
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
                val temporary = File(app.cacheDir, "offline-${song.id}.part")
                try {
                    val ticket = playbackTicket(song.id)
                    val url = streamUrl(ticket, song.id)
                    if (temporary.exists()) temporary.delete()
                    api.downloadTo(url, temporary)
                    if (generation != offline.currentGeneration()) {
                        failure = "The download was cancelled."
                        break
                    }
                    val target = withContext(Dispatchers.IO) {
                        val destination = offline.targetFile(song.id)
                        if (destination.exists()) destination.delete()
                        if (!temporary.renameTo(destination)) {
                            temporary.copyTo(destination, overwrite = true)
                        }
                        destination
                    }
                    if (generation != offline.currentGeneration()) {
                        withContext(Dispatchers.IO) { target.delete() }
                        failure = "The download was cancelled."
                        break
                    }
                    offline.registerFile(song.id, target)
                    saved.add(song.id)
                } catch (error: Exception) {
                    failure = "Could not download \"${song.title}\": ${friendlyError(error)}"
                    break
                } finally {
                    // A failed or cancelled transfer leaves a .part file in cacheDir.
                    if (temporary.exists()) temporary.delete()
                }
                offline.setDownloading(playlist.id, index + 1, playlist.songs.size)
            }
            if (generation == offline.currentGeneration()) {
                if (failure != null) {
                    withContext(Dispatchers.IO) {
                        for (songId in saved) offline.removeFile(songId)
                    }
                    offline.errorMessage = failure
                } else {
                    withContext(Dispatchers.IO) {
                        offline.savePlaylist(
                            OfflinePlaylistRecord(
                                id = playlist.id,
                                name = playlist.name,
                                updatedAt = playlist.updatedAt,
                                savedAt = preserveSavedAt ?: Instant.now().toString(),
                                hasCover = playlist.hasCover,
                                ownerUsername = playlist.ownerUsername,
                                songs = playlist.songs,
                            )
                        )
                    }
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

    fun sendRecommendationFeedback(song: Song, kind: String) {
        viewModelScope.launch {
            actionError = null
            actionNotice = null
            try {
                val body = buildJsonObject {
                    put("songId", song.id)
                    put("kind", kind)
                }.toString()
                authorized { token -> api.send("POST", "/api/recommendations/feedback", token, body) }
                if (kind == "less") {
                    home = home?.let { current ->
                        current.copy(
                            recommended = current.recommended.filterNot { it.song.id == song.id },
                            community = current.community.filterNot { it.song.id == song.id },
                        )
                    }
                }
                actionNotice = if (kind == "more") {
                    "More like this will show up in your next mix."
                } else {
                    "Got it — less like this."
                }
            } catch (error: Exception) {
                actionError = friendlyError(error)
            }
        }
    }

    suspend fun fetchArtist(name: String): ArtistProfile =
        authorized { token -> api.get<ArtistProfile>("/api/artists?name=${Uri.encode(name)}", token) }

    suspend fun blockedArtists(): List<String> =
        authorized { token -> api.get<List<String>>("/api/recommendations/blocked-artists", token) }

    suspend fun setArtistBlocked(artist: String, blocked: Boolean) {
        authorized { token ->
            if (blocked) {
                val body = buildJsonObject { put("artist", artist) }.toString()
                api.send("POST", "/api/recommendations/blocked-artists", token, body)
            } else {
                api.send("DELETE", "/api/recommendations/blocked-artists?artist=${Uri.encode(artist)}", token)
            }
        }
    }

    suspend fun fetchSimilarSongs(
        songId: String,
        count: Int = 20,
        exclude: List<String> = emptyList(),
    ): List<Recommendation> {
        val excluded = exclude.takeLast(200).joinToString(",")
        val path = if (excluded.isEmpty()) {
            "/api/songs/$songId/similar?count=$count"
        } else {
            "/api/songs/$songId/similar?count=$count&exclude=$excluded"
        }
        return authorized { token -> api.get<List<Recommendation>>(path, token) }
    }

    suspend fun fetchPublicProfile(userId: String): PublicUserProfile =
        authorized { token -> api.get<PublicUserProfile>("/api/users/$userId/profile", token) }

    suspend fun copyPublicPlaylist(ownerUserId: String, playlistId: String): PlaylistSummary =
        authorized { token ->
            api.post<PlaylistSummary>("/api/users/$ownerUserId/playlists/$playlistId/copy", token)
        }

    suspend fun addSongToPlaylistOnce(playlistId: String, songId: String) {
        authorized { token ->
            api.send("PUT", "/api/playlists/$playlistId/songs/$songId", token)
        }
        actionNotice = "Added to playlist."
        loadPlaylists()
        syncDownloadedPlaylists(force = true)
    }

    suspend fun removeSongFromPlaylist(playlistId: String, songId: String) {
        authorized { token ->
            api.send("DELETE", "/api/playlists/$playlistId/songs/$songId", token)
        }
        actionNotice = "Removed from playlist."
        loadPlaylists()
        syncDownloadedPlaylists(force = true)
    }

    suspend fun deletePlaylist(playlistId: String) {
        authorized { token -> api.send("DELETE", "/api/playlists/$playlistId", token) }
        withContext(Dispatchers.IO) { offline.removePlaylist(playlistId) }
        actionNotice = "Playlist deleted."
        loadPlaylists()
    }

    suspend fun setPlaylistVisibility(playlistId: String, isPublic: Boolean) {
        val body = buildJsonObject { put("isPublic", isPublic) }.toString()
        authorized { token -> api.send("PUT", "/api/playlists/$playlistId/visibility", token, body) }
        actionNotice = if (isPublic) "Playlist is now public." else "Playlist is now private."
        loadPlaylists()
    }

    suspend fun leavePlaylist(playlistId: String) {
        authorized { token -> api.send("DELETE", "/api/playlists/$playlistId/membership", token) }
        withContext(Dispatchers.IO) { offline.removePlaylist(playlistId) }
        actionNotice = "Left the playlist."
        loadPlaylists()
    }

    suspend fun addPlaylistMember(playlistId: String, username: String) {
        val body = buildJsonObject { put("username", username.trim()) }.toString()
        authorized { token -> api.send("POST", "/api/playlists/$playlistId/members", token, body) }
        actionNotice = "Member added."
    }

    suspend fun removePlaylistMember(playlistId: String, memberId: String) {
        authorized { token -> api.send("DELETE", "/api/playlists/$playlistId/members/$memberId", token) }
        actionNotice = "Member removed."
    }

    fun refreshPlaylistsOnly() {
        viewModelScope.launch { loadPlaylists() }
    }

    suspend fun refreshPlaylistsNow() {
        loadPlaylistsNow()
        try {
            sharedPlaylists = authorized { token -> api.get<List<SharedPlaylistInfo>>("/api/sync/shared-playlists", token) }
        } catch (_: Exception) {
            // Shared playlists are optional.
        }
    }

    private suspend fun loadPlaylistsNow() {
        try {
            playlists = authorized { token -> api.get<List<PlaylistSummary>>("/api/playlists", token) }
            smartPlaylists = try {
                authorized { token -> api.get<List<SmartPlaylistSummary>>("/api/smart-playlists", token) }
            } catch (_: Exception) {
                smartPlaylists
            }
        } catch (_: Exception) {
            // Keep the current list when a refresh fails.
        }
    }

    fun avatarUrl(userId: String): String =
        api.baseUrl() + "/api/account/avatar/$userId?v=$avatarVersion"

    fun loadAccountProfile() {
        viewModelScope.launch {
            try {
                accountProfile = authorized { token -> api.get<AccountProfile>("/api/account/profile", token) }
            } catch (_: Exception) {
                // Older servers may not have the endpoint.
            }
        }
    }

    fun uploadAvatar(uri: Uri) {
        viewModelScope.launch {
            actionError = null
            actionNotice = null
            try {
                val resolver = getApplication<Application>().contentResolver
                val contentType = resolver.getType(uri) ?: "image/jpeg"
                val bytes = withContext(Dispatchers.IO) {
                    resolver.openInputStream(uri)?.use { it.readBytes() }
                        ?: throw IllegalStateException("Could not read that image.")
                }
                val fileName = "avatar-" + UUID.randomUUID() + ".jpg"
                authorized { token ->
                    api.upload("PUT", "/api/account/avatar", token, "file", fileName, bytes, contentType)
                }
                avatarVersion += 1
                loadAccountProfile()
                actionNotice = "Profile photo updated."
            } catch (error: Exception) {
                actionError = friendlyError(error)
            }
        }
    }

    fun removeAvatar() {
        viewModelScope.launch {
            actionError = null
            actionNotice = null
            try {
                authorized { token -> api.send("DELETE", "/api/account/avatar", token) }
                avatarVersion += 1
                loadAccountProfile()
                actionNotice = "Profile photo removed."
            } catch (error: Exception) {
                actionError = friendlyError(error)
            }
        }
    }

    /// Changes the account password and stores the fresh tokens the server
    /// returns for this device (all other sessions are signed out).
    fun changePassword(
        currentPassword: String,
        newPassword: String,
        onResult: (error: String?) -> Unit,
    ) {
        viewModelScope.launch {
            try {
                val body = buildJsonObject {
                    put("currentPassword", currentPassword)
                    put("newPassword", newPassword)
                    put("clientId", clientId())
                    put("deviceName", deviceName())
                }.toString()
                val updated = authorized { token ->
                    JestyJson.decodeFromString<AuthTokens>(
                        api.raw("PUT", "/api/account/profile/password", token, body)
                    )
                }
                // The password change revokes every other session but keeps this
                // device signed in with a freshly rotated token pair. Reading the
                // session after the call covers a token refresh that [authorized]
                // had to run first.
                val expectedRefreshToken = tokens?.refreshToken ?: throw ApiException(401, "Sign in again.")
                var accepted = false
                tokenRefreshMutex.withLock {
                    val latest = tokens
                    // A sign-out or account switch must not be undone by the
                    // tokens this request got for the previous account.
                    if (latest != null
                        && latest.userId == updated.userId
                        && (latest.refreshToken == expectedRefreshToken
                            || latest.refreshToken == updated.refreshToken)
                    ) {
                        if (latest.refreshToken != updated.refreshToken) updateTokens(updated)
                        accepted = true
                    }
                }
                if (accepted) {
                    onResult(null)
                } else {
                    onResult("Your session changed. Sign in again to continue.")
                }
            } catch (error: Exception) {
                onResult(friendlyError(error))
            }
        }
    }

    fun importSongs(uris: List<Uri>) {
        if (uris.isEmpty() || importingSongs) return
        viewModelScope.launch {
            importingSongs = true
            importNotice = null
            importError = null
            try {
                val resolver = getApplication<Application>().contentResolver
                val files = withContext(Dispatchers.IO) {
                    uris.mapNotNull { uri ->
                        val bytes = resolver.openInputStream(uri)?.use { it.readBytes() } ?: return@mapNotNull null
                        var name = "track-${UUID.randomUUID()}.mp3"
                        resolver.query(uri, arrayOf(android.provider.OpenableColumns.DISPLAY_NAME), null, null, null)?.use { cursor ->
                            if (cursor.moveToFirst()) {
                                val index = cursor.getColumnIndex(android.provider.OpenableColumns.DISPLAY_NAME)
                                if (index >= 0) {
                                    cursor.getString(index)?.takeIf { it.isNotBlank() }?.let { name = it }
                                }
                            }
                        }
                        val contentType = resolver.getType(uri)
                            ?: when (name.substringAfterLast('.', "").lowercase()) {
                                "flac" -> "audio/flac"
                                "m4a" -> "audio/mp4"
                                "ogg" -> "audio/ogg"
                                "wav" -> "audio/wav"
                                else -> "audio/mpeg"
                            }
                        Triple(name, bytes, contentType)
                    }
                }
                if (files.isEmpty()) throw IllegalStateException("Choose at least one audio file.")
                val text = authorized { token ->
                    api.uploadFiles("POST", "/api/songs/import", token, "files", files)
                }
                val result: ScanResult = JestyJson.decodeFromString(text)
                importNotice = "Imported ${result.addedCount} new song${if (result.addedCount == 1) "" else "s"}."
                refreshLibrary()
                loadHome()
            } catch (error: Exception) {
                importError = friendlyError(error)
            } finally {
                importingSongs = false
            }
        }
    }

    fun sharePlaylistFile(details: PlaylistDetails, onReady: (File?) -> Unit) {
        viewModelScope.launch {
            actionError = null
            try {
                val file = withContext(Dispatchers.IO) {
                    val dir = File(getApplication<Application>().cacheDir, "exports").apply { mkdirs() }
                    val safeName = details.name
                        .replace(Regex("[^A-Za-z0-9 -]+"), "")
                        .trim()
                        .ifBlank { "playlist" }
                    val target = File(dir, "$safeName.jesty-playlist.json")
                    val payload = PlaylistExportFile(
                        name = details.name,
                        songs = details.songs.map {
                            PlaylistExportEntry(title = it.title, artist = it.artist, album = it.album)
                        },
                    )
                    target.writeText(JestyJson.encodeToString(payload))
                    target
                }
                onReady(file)
            } catch (error: Exception) {
                actionError = friendlyError(error)
                onReady(null)
            }
        }
    }

    fun exportPlaylistFile(details: PlaylistDetails, uri: Uri) {
        viewModelScope.launch {
            actionError = null
            actionNotice = null
            try {
                val resolver = getApplication<Application>().contentResolver
                val payload = PlaylistExportFile(
                    name = details.name,
                    songs = details.songs.map {
                        PlaylistExportEntry(title = it.title, artist = it.artist, album = it.album)
                    },
                )
                val text = JestyJson.encodeToString(payload)
                withContext(Dispatchers.IO) {
                    resolver.openOutputStream(uri)?.bufferedWriter()?.use { it.write(text) }
                        ?: throw IllegalStateException("Could not open that file for writing.")
                }
                actionNotice = "Playlist file saved."
            } catch (error: Exception) {
                actionError = friendlyError(error)
            }
        }
    }

    fun importPlaylistFile(uri: Uri) {
        if (playlistImportBusy) return
        viewModelScope.launch {
            playlistImportBusy = true
            actionError = null
            actionNotice = null
            try {
                val resolver = getApplication<Application>().contentResolver
                var fileName = "Playlist"
                resolver.query(uri, arrayOf(android.provider.OpenableColumns.DISPLAY_NAME), null, null, null)?.use { cursor ->
                    if (cursor.moveToFirst()) {
                        val index = cursor.getColumnIndex(android.provider.OpenableColumns.DISPLAY_NAME)
                        if (index >= 0) {
                            cursor.getString(index)?.takeIf { it.isNotBlank() }?.let { fileName = it }
                        }
                    }
                }
                val fallbackName = fileName.substringBeforeLast('.').ifBlank { "Playlist" }
                val text = withContext(Dispatchers.IO) {
                    resolver.openInputStream(uri)?.bufferedReader()?.use { it.readText() }
                        ?: throw IllegalStateException("Could not open that file.")
                }
                val parsed = parsePlaylistFile(text, fallbackName).getOrThrow()
                // A paged library keeps `songs` empty; fetch the full list once
                // for matching so importing a playlist file still works.
                val sourceSongs = if (libraryPaged && songs.isEmpty()) {
                    authorized { token -> api.get<List<Song>>("/api/songs", token) }
                } else {
                    songs
                }
                val match = matchPlaylistFile(parsed, sourceSongs)
                if (match.songs.isEmpty()) {
                    throw IllegalStateException("No song from \"${parsed.name}\" is in this library.")
                }
                val createBody = buildJsonObject { put("name", parsed.name) }.toString()
                val created = authorized { token -> api.post<PlaylistSummary>("/api/playlists", token, createBody) }
                for (song in match.songs) {
                    authorized { token ->
                        api.send("PUT", "/api/playlists/${created.id}/songs/${song.id}?allowDuplicate=true", token)
                    }
                }
                loadPlaylists()
                actionNotice = if (match.missing.isEmpty()) {
                    "Imported \"${parsed.name}\" with ${match.songs.size} songs."
                } else {
                    "Imported ${match.songs.size} of ${parsed.songs.size} songs; ${match.missing.size} not in this library."
                }
            } catch (error: Exception) {
                actionError = friendlyError(error)
            } finally {
                playlistImportBusy = false
            }
        }
    }

    fun deleteSong(songId: String, onDeleted: (() -> Unit)? = null) {
        viewModelScope.launch {
            actionError = null
            actionNotice = null
            try {
                authorized { token -> api.send("DELETE", "/api/songs/$songId", token) }
                if (player.currentSong?.id == songId) player.stop()
                actionNotice = "Song deleted."
                onDeleted?.invoke()
                refreshLibrary()
                loadHome()
            } catch (error: Exception) {
                actionError = friendlyError(error)
            }
        }
    }

    fun rescanLibrary() {
        if (scanBusy) return
        viewModelScope.launch {
            scanBusy = true
            scanMessage = null
            analysisError = null
            try {
                val result = authorized { token ->
                    JestyJson.decodeFromString<ScanResult>(api.raw("POST", "/api/songs/scan", token, "{}"))
                }
                scanMessage = "Scanned: ${result.discoveredCount} found, ${result.addedCount} added, ${result.updatedCount} updated."
                refreshLibrary()
                loadHome()
            } catch (error: Exception) {
                analysisError = friendlyError(error)
            } finally {
                scanBusy = false
            }
        }
    }

    fun loadLibraryLocation() {
        if (tokens?.role != "admin") return
        viewModelScope.launch {
            try {
                libraryLocation = authorized { token -> api.get<LibraryLocation>("/api/server/library-location", token) }
            } catch (error: Exception) {
                libraryLocationError = friendlyError(error)
            }
        }
    }

    fun updateLibraryLocation(path: String) {
        val trimmed = path.trim()
        if (trimmed.isEmpty() || libraryLocationBusy) return
        viewModelScope.launch {
            libraryLocationBusy = true
            libraryLocationError = null
            libraryLocationNotice = null
            try {
                val body = buildJsonObject { put("path", trimmed) }.toString()
                libraryLocation = authorized { token ->
                    api.put<LibraryLocation>("/api/server/library-location", token, body)
                }
                libraryLocationNotice = "New imports will be saved in that folder."
            } catch (error: Exception) {
                libraryLocationError = friendlyError(error)
            } finally {
                libraryLocationBusy = false
            }
        }
    }

    fun loadGenreLookup() {
        if (tokens?.role != "admin") return
        viewModelScope.launch {
            val wasRunning = genreStatus?.running == true
            try {
                val status = authorized { token -> api.get<GenreLookupStatus?>("/api/library/genres", token) }
                genreStatus = status
                genreError = null
                // New genres, albums and covers need a fresh library and Home.
                if (wasRunning && status?.running == false) {
                    refreshLibrary()
                    loadHome()
                }
            } catch (error: Exception) {
                genreError = friendlyError(error)
            }
        }
    }

    /** Read-only job progress for regular listeners, who cannot read admin endpoints. */
    fun loadLibraryStatus() {
        if (tokens == null) return
        viewModelScope.launch {
            try {
                val status = authorized { token -> api.get<LibraryJobStatus>("/api/library/status", token) }
                if (tokens?.role == "admin") return@launch
                val wasRunning = genreStatus?.running == true
                genreStatus = status.genres
                if (wasRunning && status.genres?.running == false) {
                    refreshLibrary()
                    loadHome()
                }
            } catch (_: Exception) {
                // Older servers do not expose this endpoint; import still works.
            }
        }
    }

    fun startGenreLookup() {
        if (tokens?.role != "admin" || genreBusy) return
        viewModelScope.launch {
            genreBusy = true
            genreError = null
            try {
                genreStatus = authorized { token -> api.post<GenreLookupStatus>("/api/library/genres", token, "{}") }
            } catch (error: Exception) {
                genreError = friendlyError(error)
            } finally {
                genreBusy = false
            }
        }
    }

    fun loadAudioAnalysis() {
        if (tokens?.role != "admin") return
        viewModelScope.launch {
            val wasRunning = analysisStatus?.running == true
            try {
                val status = authorized { token -> api.get<AudioAnalysisStatus?>("/api/library/analysis", token) }
                analysisStatus = status
                analysisError = null
                if (wasRunning && status?.running == false) {
                    refreshLibrary()
                    loadHome()
                }
            } catch (error: Exception) {
                analysisError = friendlyError(error)
            }
        }
    }

    fun startAudioAnalysis() {
        if (tokens?.role != "admin" || analysisBusy) return
        viewModelScope.launch {
            analysisBusy = true
            analysisError = null
            try {
                analysisStatus = authorized { token -> api.post<AudioAnalysisStatus>("/api/library/analysis", token, "{}") }
            } catch (error: Exception) {
                analysisError = friendlyError(error)
            } finally {
                analysisBusy = false
            }
        }
    }

    fun updateLibraryAll() {
        if (tokens?.role != "admin" || scanBusy) return
        viewModelScope.launch {
            scanBusy = true
            scanMessage = null
            genreError = null
            analysisError = null
            try {
                val result = authorized { token ->
                    JestyJson.decodeFromString<ScanResult>(api.raw("POST", "/api/songs/scan", token, "{}"))
                }
                scanMessage = "Scanned: ${result.discoveredCount} found, ${result.addedCount} added, ${result.updatedCount} updated."
                refreshLibrary()
                loadHome()
            } catch (error: Exception) {
                analysisError = friendlyError(error)
            } finally {
                scanBusy = false
            }

            if (genreStatus?.running != true && !genreBusy) {
                genreBusy = true
                try {
                    genreStatus = authorized { token -> api.post<GenreLookupStatus>("/api/library/genres", token, "{}") }
                } catch (error: Exception) {
                    genreError = friendlyError(error)
                } finally {
                    genreBusy = false
                }
            }

            if (analysisStatus?.running != true && !analysisBusy) {
                analysisBusy = true
                try {
                    analysisStatus = authorized { token -> api.post<AudioAnalysisStatus>("/api/library/analysis", token, "{}") }
                } catch (error: Exception) {
                    analysisError = friendlyError(error)
                } finally {
                    analysisBusy = false
                }
            }
        }
    }

    fun loadInvites() {
        if (tokens?.role != "admin") return
        viewModelScope.launch {
            try {
                invites = authorized { token -> api.get<List<Invite>>("/api/invites", token) }
                adminError = null
            } catch (error: Exception) {
                adminError = friendlyError(error)
            }
        }
    }

    fun createInvite(note: String?, expiresInDays: Int?, maxUses: Int?) {
        if (tokens?.role != "admin") return
        viewModelScope.launch {
            adminError = null
            try {
                val body = buildJsonObject {
                    if (!note.isNullOrBlank()) put("note", note.trim())
                    if (expiresInDays != null) put("expiresInDays", expiresInDays)
                    if (maxUses != null) put("maxUses", maxUses)
                }.toString()
                val created = authorized { token -> api.post<Invite>("/api/invites", token, body) }
                invites = listOf(created) + invites
            } catch (error: Exception) {
                adminError = friendlyError(error)
            }
        }
    }

    fun revokeInvite(id: String) {
        if (tokens?.role != "admin") return
        viewModelScope.launch {
            adminError = null
            try {
                authorized { token -> api.send("DELETE", "/api/invites/$id", token) }
                invites = invites.filterNot { it.id == id }
            } catch (error: Exception) {
                adminError = friendlyError(error)
            }
        }
    }

    fun loadAdminUsers() {
        if (tokens?.role != "admin") return
        viewModelScope.launch {
            try {
                adminUsers = authorized { token -> api.get<List<AdminUserSummary>>("/api/admin/users", token) }
                adminError = null
            } catch (error: Exception) {
                adminError = friendlyError(error)
            }
        }
    }

    fun resetUserPassword(userId: String) {
        if (tokens?.role != "admin" || resetBusyId != null) return
        viewModelScope.launch {
            resetBusyId = userId
            adminError = null
            try {
                passwordReset = authorized { token ->
                    api.post<AdminPasswordReset>("/api/admin/users/$userId/reset-password", token, "{}")
                }
                loadAdminUsers()
            } catch (error: Exception) {
                adminError = friendlyError(error)
            } finally {
                resetBusyId = null
            }
        }
    }

    fun loadServerSettings() {
        if (tokens?.role != "admin") return
        viewModelScope.launch {
            settingsError = null
            try {
                val settings = authorized { token -> api.get<ServerSettings>("/api/server/settings", token) }
                requireInvite = settings.requireInvite
                settingsLoaded = true
            } catch (error: Exception) {
                settingsError = friendlyError(error)
            }
        }
    }

    fun updateRequireInvite(value: Boolean) {
        if (tokens?.role != "admin") return
        requireInvite = value
        viewModelScope.launch {
            settingsBusy = true
            settingsError = null
            try {
                val body = buildJsonObject { put("requireInvite", value) }.toString()
                val settings = authorized { token -> api.put<ServerSettings>("/api/server/settings", token, body) }
                requireInvite = settings.requireInvite
            } catch (error: Exception) {
                requireInvite = !value
                settingsError = friendlyError(error)
            } finally {
                settingsBusy = false
            }
        }
    }

    fun uploadPlaylistCover(playlistId: String, uri: Uri, onDone: () -> Unit = {}) {
        viewModelScope.launch {
            actionError = null
            actionNotice = null
            try {
                val resolver = getApplication<Application>().contentResolver
                val contentType = resolver.getType(uri) ?: "image/jpeg"
                val bytes = withContext(Dispatchers.IO) {
                    resolver.openInputStream(uri)?.use { it.readBytes() }
                        ?: throw IllegalStateException("Could not read that image.")
                }
                authorized { token ->
                    api.upload("PUT", "/api/playlists/$playlistId/cover", token, "file", "cover.jpg", bytes, contentType)
                }
                playlistCoverVersion += 1
                actionNotice = "Playlist cover updated."
                onDone()
            } catch (error: Exception) {
                actionError = friendlyError(error)
            }
        }
    }

    fun removePlaylistCover(playlistId: String, onDone: () -> Unit = {}) {
        viewModelScope.launch {
            actionError = null
            actionNotice = null
            try {
                authorized { token -> api.send("DELETE", "/api/playlists/$playlistId/cover", token) }
                playlistCoverVersion += 1
                actionNotice = "Playlist cover removed."
                onDone()
            } catch (error: Exception) {
                actionError = friendlyError(error)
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

    val radioDjServerReady: Boolean
        get() = radioDjStatus?.isAvailable ?: false

    fun updateRadioDjEnabled(value: Boolean) {
        radioDjEnabled = value
        prefs.edit().putBoolean("radioDjEnabled", value).apply()
        player.onPreferencesChanged()
    }

    fun updateRadioDjEverySongs(value: Int) {
        radioDjEverySongs = value.coerceIn(1, 15)
        prefs.edit().putInt("radioDjEverySongs", radioDjEverySongs).apply()
    }

    /// Loads once per session so the player can decide whether the server has a
    /// hosted DJ without hammering the status endpoint on every tick.
    fun ensureRadioDjStatus() {
        if (radioDjStatusLoaded || radioDjStatusLoading) return
        loadRadioDjStatus()
    }

    fun loadRadioDjStatus() {
        if (tokens == null) return
        if (radioDjStatusLoading) return
        viewModelScope.launch {
            radioDjStatusLoading = true
            radioDjStatusError = null
            try {
                val status = authorized { token -> api.get<RadioDjStatus>("/api/radio-dj/status", token) }
                radioDjStatus = status
                radioDjStatusLoaded = true
                if ((!status.enabled || !status.ttsConfigured) && radioDjEnabled) {
                    updateRadioDjEnabled(false)
                }
            } catch (error: Exception) {
                // A failed probe leaves the status unloaded so the next foreground
                // or ensureRadioDjStatus() call retries instead of silencing the DJ.
                radioDjStatusError = friendlyError(error)
            } finally {
                radioDjStatusLoading = false
            }
        }
    }

    suspend fun radioDjIntro(
        nextSongId: String,
        previousSongId: String?,
        localHour: Int?,
    ): RadioDjIntroResponse {
        val body = buildJsonObject {
            put("nextSongId", nextSongId)
            if (!previousSongId.isNullOrBlank()) put("previousSongId", previousSongId)
            if (localHour != null) put("localHour", localHour)
        }.toString()
        return authorized { token ->
            JestyJson.decodeFromString(
                api.raw("POST", "/api/radio-dj/intro", token, body, timeoutSeconds = 120)
            )
        }
    }

    suspend fun radioDjClipBytes(audioUrl: String): ByteArray =
        authorized { token -> api.bytes(audioUrl, token, timeoutSeconds = 90) }

    fun previewRadioDj() {
        if (tokens == null || radioDjPreviewBusy) return
        stopRadioDjPreview()
        val seq = ++radioDjPreviewSeq
        viewModelScope.launch {
            radioDjPreviewBusy = true
            radioDjPreviewError = null
            radioDjPreviewScript = null
            radioDjPreviewVoiceLabel = null
            try {
                val hour = java.util.Calendar.getInstance().get(java.util.Calendar.HOUR_OF_DAY)
                val body = buildJsonObject { put("localHour", hour) }.toString()
                val intro = authorized { token ->
                    JestyJson.decodeFromString<RadioDjIntroResponse>(
                        api.raw("POST", "/api/radio-dj/preview", token, body, timeoutSeconds = 120)
                    )
                }
                if (seq != radioDjPreviewSeq) return@launch
                val audioUrl = intro.audioUrl
                if (!intro.hasAudio || audioUrl.isNullOrBlank()) {
                    radioDjPreviewError = "No voice preview is available on this server."
                    return@launch
                }
                val bytes = authorized { token -> api.bytes(audioUrl, token, timeoutSeconds = 90) }
                if (seq != radioDjPreviewSeq) return@launch
                val file = withContext(Dispatchers.IO) {
                    val target = File(getApplication<Application>().cacheDir, "radio_dj_preview_$seq.wav")
                    target.outputStream().use { it.write(bytes) }
                    target
                }
                if (seq != radioDjPreviewSeq) {
                    file.delete()
                    return@launch
                }
                var player: android.media.MediaPlayer? = null
                var adopted = false
                try {
                    val created = android.media.MediaPlayer()
                    player = created
                    created.setAudioAttributes(
                        android.media.AudioAttributes.Builder()
                            .setUsage(android.media.AudioAttributes.USAGE_MEDIA)
                            .setContentType(android.media.AudioAttributes.CONTENT_TYPE_SPEECH)
                            .build()
                    )
                    created.setDataSource(file.absolutePath)
                    created.setOnCompletionListener { stopRadioDjPreview() }
                    created.setOnErrorListener { _, _, _ ->
                        radioDjPreviewError = "Could not play the voice preview."
                        stopRadioDjPreview()
                        true
                    }
                    created.prepare()
                    if (seq != radioDjPreviewSeq) {
                        try {
                            created.release()
                        } catch (_: Exception) {
                            // Ignore cleanup errors on a detached player.
                        }
                        try {
                            file.delete()
                        } catch (_: Exception) {
                            // Best effort cleanup.
                        }
                        return@launch
                    }
                    radioDjPreviewPlayer = created
                    radioDjPreviewFile = file
                    adopted = true
                    radioDjPreviewScript = intro.script.takeIf { it.isNotBlank() }
                    radioDjPreviewVoiceLabel = intro.voiceLabel.takeIf { it.isNotBlank() }
                    radioDjPreviewPlaying = true
                    radioDjPreviewBusy = false
                    created.start()
                } catch (error: Exception) {
                    if (!adopted) {
                        try {
                            player?.release()
                        } catch (_: Exception) {
                            // Ignore cleanup errors on a failed player.
                        }
                        try {
                            file.delete()
                        } catch (_: Exception) {
                            // Best effort cleanup.
                        }
                    }
                    if (seq == radioDjPreviewSeq) {
                        radioDjPreviewError = friendlyError(error)
                        radioDjPreviewBusy = false
                        stopRadioDjPreview(keepError = true)
                    }
                }
            } catch (error: Exception) {
                if (seq == radioDjPreviewSeq) {
                    radioDjPreviewError = friendlyError(error)
                    radioDjPreviewBusy = false
                    stopRadioDjPreview(keepError = true)
                }
            }
        }
    }

    fun stopRadioDjPreview(keepError: Boolean = false) {
        radioDjPreviewSeq += 1
        radioDjPreviewBusy = false
        radioDjPreviewPlaying = false
        if (!keepError) radioDjPreviewError = null
        val player = radioDjPreviewPlayer
        radioDjPreviewPlayer = null
        if (player != null) {
            try {
                player.setOnCompletionListener(null)
                player.setOnErrorListener(null)
                if (player.isPlaying) player.stop()
            } catch (_: Exception) {
                // The preview may already be released.
            }
            try {
                player.release()
            } catch (_: Exception) {
                // Ignore cleanup errors on a detached player.
            }
        }
        radioDjPreviewFile?.let { file ->
            try {
                file.delete()
            } catch (_: Exception) {
                // Best effort cleanup.
            }
        }
        radioDjPreviewFile = null
    }

    fun currentVersionName(): String = BuildConfig.VERSION_NAME

    fun currentClientId(): String = clientId()

    fun serverQrUrl(): String = api.baseUrl() + "/api/server/connect/qr.png"

    fun checkForUpdates(silent: Boolean = false) {
        if (updateChecking) return
        viewModelScope.launch {
            updateChecking = true
            if (!silent) {
                updateError = null
                updateNotice = null
            }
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
                    if (!silent) updateNotice = "You're up to date."
                }
            } catch (error: Exception) {
                if (!silent) updateError = friendlyError(error)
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
            waitingForInstallPermission = true
            updateNotice = "Allow Jesty to install updates, then come back."
            try {
                val intent = Intent(
                    Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES,
                    Uri.parse("package:${context.packageName}"),
                ).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
                context.startActivity(intent)
            } catch (_: Exception) {
                // The Profile card still offers the explicit settings button.
            }
            return
        }
        waitingForInstallPermission = false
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

    /// Called when the activity comes back to the foreground: after the user
    /// allowed installs in the system settings, keep going with the update
    /// instead of making them tap the button a second time.
    fun resumePendingUpdate() {
        if (!waitingForInstallPermission || availableUpdate == null || updateDownloading) return
        val context = getApplication<Application>()
        if (context.packageManager.canRequestPackageInstalls()) {
            waitingForInstallPermission = false
            needsInstallPermission = false
            updateNotice = null
            updateAction()
        }
    }

    override fun onCleared() {
        stopBackgroundLoops()
        party.release()
        player.release()
        stopRadioDjPreview()
        super.onCleared()
    }
}
