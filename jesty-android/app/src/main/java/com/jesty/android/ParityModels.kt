package com.jesty.android

import kotlinx.serialization.Serializable

@Serializable
data class SavedServer(
    val url: String,
    val name: String = "",
)

@Serializable
data class SongLyrics(
    val syncedLyrics: String? = null,
    val plainLyrics: String? = null,
    val instrumental: Boolean = false,
    val source: String = "",
)

@Serializable
data class PlaylistMemberInfo(
    val userId: String,
    val username: String = "",
    val hasAvatar: Boolean = false,
    val isOwner: Boolean = false,
)

@Serializable
data class ActivityUser(
    val userId: String,
    val username: String = "",
    val role: String = "user",
    val songId: String? = null,
    val songTitle: String? = null,
    val songArtist: String? = null,
    val hasAvatar: Boolean = false,
    val isOnline: Boolean = false,
)

@Serializable
data class UserSearchResult(
    val userId: String,
    val username: String = "",
    val role: String = "user",
    val hasAvatar: Boolean = false,
    val isOnline: Boolean = false,
)

@Serializable
data class ArtistSearchResult(
    val name: String,
    val songCount: Int = 0,
    val coverSongId: String? = null,
    val pictureUrl: String? = null,
    val popularity: Long = 0,
)

@Serializable
data class SearchTopResult(
    val kind: String = "",
    val title: String = "",
    val subtitle: String? = null,
    val songId: String? = null,
    val artistName: String? = null,
    val userId: String? = null,
)

@Serializable
data class AlbumSearchResult(
    val name: String = "",
    val artist: String? = null,
    val songCount: Int = 0,
    val coverSongId: String? = null,
    val popularity: Long = 0,
)

@Serializable
data class UnifiedSearchResponse(
    val query: String = "",
    val topResult: SearchTopResult? = null,
    val songs: List<Song> = emptyList(),
    val hasMoreSongs: Boolean = false,
    val artists: List<ArtistSearchResult> = emptyList(),
    val albums: List<AlbumSearchResult> = emptyList(),
    val accounts: List<UserSearchResult> = emptyList(),
) {
    val isEmpty: Boolean
        get() = topResult == null &&
            songs.isEmpty() &&
            artists.isEmpty() &&
            albums.isEmpty() &&
            accounts.isEmpty()
}

@Serializable
data class MessagePerson(
    val userId: String,
    val username: String = "",
    val hasAvatar: Boolean = false,
    val isOnline: Boolean = false,
)

@Serializable
data class ChatMessage(
    val id: String,
    val sender: MessagePerson,
    val recipient: MessagePerson,
    val kind: String = "text",
    val song: Song? = null,
    val artist: String? = null,
    val album: String? = null,
    val albumArtist: String? = null,
    val albumCoverUrl: String? = null,
    val albumUrl: String? = null,
    val playlistId: String? = null,
    val playlistName: String? = null,
    val playlistSongCount: Int? = null,
    val text: String? = null,
    val createdAt: String = "",
    val isRead: Boolean = false,
)

@Serializable
data class MessageThread(
    val person: MessagePerson,
    val lastMessage: ChatMessage? = null,
    val unreadCount: Int = 0,
    val updatedAt: String = "",
)

@Serializable
data class MessageUnreadCount(val count: Int = 0)

@Serializable
data class SharedPlaylistInfo(
    val id: String,
    val name: String = "",
    val peerName: String = "",
    val songCount: Int = 0,
    val availableSongCount: Int = 0,
    val imported: Boolean = false,
    val localPlaylistId: String? = null,
    val dismissed: Boolean = false,
)

@Serializable
data class SharedPlaylistTrack(
    val songId: String? = null,
    val title: String = "",
    val artist: String? = null,
    val album: String? = null,
    val durationSeconds: Int? = null,
    val available: Boolean = false,
)

@Serializable
data class SharedPlaylistDetails(
    val id: String,
    val name: String = "",
    val peerName: String = "",
    val songCount: Int = 0,
    val availableSongCount: Int = 0,
    val imported: Boolean = false,
    val localPlaylistId: String? = null,
    val dismissed: Boolean = false,
    val songs: List<SharedPlaylistTrack> = emptyList(),
)

@Serializable
data class SharedPlaylistImportResult(
    val playlistId: String = "",
    val name: String = "",
    val songCount: Int = 0,
)

@Serializable
data class ReleaseNotification(
    val artist: String = "",
    val album: String = "",
    val releaseDate: String? = null,
    val recordType: String = "",
    val coverUrl: String? = null,
    val url: String? = null,
)

@Serializable
data class ReleaseSeenState(val seenDate: String? = null)

@Serializable
data class PartyMemberInfo(
    val userId: String,
    val username: String = "",
    val isHost: Boolean = false,
    val hasAvatar: Boolean = false,
    val joinedAt: String = "",
)

@Serializable
data class PartyRequestInfo(
    val id: String,
    val songId: String,
    val mode: String = "end",
    val requestedByUserId: String = "",
    val requestedByUsername: String = "",
    val createdAt: String = "",
)

@Serializable
data class PartyCommandInfo(
    val id: String,
    val action: String = "",
    val songId: String? = null,
    val queue: List<String>? = null,
    val queueIndex: Int? = null,
    val positionSeconds: Double? = null,
    val requestedByUserId: String = "",
    val requestedByUsername: String = "",
    val createdAt: String = "",
)

@Serializable
data class PartyRadioDjInfo(
    val clipId: String = "",
    val script: String = "",
    val voiceLabel: String = "",
    val positionSeconds: Double = 0.0,
)

@Serializable
data class PartyRadioDjUpdate(
    val clipId: String = "",
    val script: String = "",
    val voiceLabel: String = "",
    val positionSeconds: Double = 0.0,
)

@Serializable
data class PartyState(
    val id: String,
    val code: String = "",
    val hostUserId: String = "",
    val hostUsername: String = "",
    val hostClientId: String = "",
    val members: List<PartyMemberInfo> = emptyList(),
    val songId: String? = null,
    val queue: List<String> = emptyList(),
    val queueIndex: Int = 0,
    val queueName: String? = null,
    val positionSeconds: Double = 0.0,
    val isPlaying: Boolean = false,
    val requests: List<PartyRequestInfo> = emptyList(),
    val updatedAt: String = "",
    val commands: List<PartyCommandInfo>? = null,
    val radioDj: PartyRadioDjInfo? = null,
    val hostOnlyAudio: Boolean = false,
)

@Serializable
data class DeviceInfo(
    val clientId: String = "",
    val name: String? = null,
    val songId: String? = null,
    val songTitle: String? = null,
    val songArtist: String? = null,
    val radioName: String? = null,
    val isPlaying: Boolean = false,
    val lastSeenAt: String = "",
    val canTransfer: Boolean = false,
)

@Serializable
data class DeviceCommand(
    val type: String = "",
    val songId: String? = null,
    val positionSeconds: Double? = null,
)

@Serializable
data class DevicesResponse(
    val devices: List<DeviceInfo> = emptyList(),
    val activeClientId: String? = null,
    val shouldPause: Boolean = false,
    val command: DeviceCommand? = null,
)

@Serializable
data class PresenceAck(val shouldPause: Boolean = false)

@Serializable
data class ServerUpdateStatus(
    val supported: Boolean = false,
    val available: Boolean = false,
    val currentRevision: String? = null,
    val latestRevision: String? = null,
    val branch: String? = null,
    val reason: String? = null,
    val checkedAt: String = "",
    val updateRunning: Boolean = false,
    val partyRunning: Boolean = false,
)

@Serializable
data class ServerUpdateState(
    val supported: Boolean = false,
    val available: Boolean = false,
    val currentRevision: String? = null,
    val latestRevision: String? = null,
    val updateRunning: Boolean = false,
)

@Serializable
data class ServerConnectInfo(
    val url: String = "",
    val inviteCode: String? = null,
    val requireInvite: Boolean = false,
)

@Serializable
data class AccountSessionInfo(
    val id: String,
    val deviceName: String? = null,
    val clientId: String? = null,
    val createdAt: String = "",
    val lastSeenAt: String = "",
    val expiresAt: String = "",
    val current: Boolean = false,
)

@Serializable
data class RadioDjStatus(
    val enabled: Boolean = false,
    val ttsConfigured: Boolean = false,
    val llmConfigured: Boolean = false,
    val ready: Boolean? = null,
    val ttsReachable: Boolean? = null,
    val llmReachable: Boolean? = null,
    val stationName: String = "",
) {
    val isAvailable: Boolean
        get() = enabled && (ready ?: ttsConfigured)
}

@Serializable
data class RadioDjIntroResponse(
    val script: String = "",
    val voice: String = "",
    val voiceLabel: String = "",
    val usedLlm: Boolean = false,
    val hasAudio: Boolean = false,
    val clipId: String? = null,
    val audioUrl: String? = null,
)

@Serializable
data class ScrobblingSettings(val listenBrainzConnected: Boolean = false)

@Serializable
data class ScrobblingUpdateResult(val listenBrainzConnected: Boolean = false)

@Serializable
data class OfflinePlaylistRecord(
    val id: String,
    val name: String = "",
    val updatedAt: String = "",
    val savedAt: String = "",
    val hasCover: Boolean = false,
    val ownerUsername: String? = null,
    val songs: List<Song> = emptyList(),
)

@Serializable
data class OfflineStoredIndex(
    val playlists: List<OfflinePlaylistRecord> = emptyList(),
    val files: Map<String, String> = emptyMap(),
)

@Serializable
data class ArtistAlbum(
    val title: String = "",
    val coverUrl: String? = null,
    val releaseDate: String? = null,
    val recordType: String = "",
    val link: String? = null,
)

@Serializable
data class ArtistProfile(
    val name: String = "",
    val pictureUrl: String? = null,
    val deezerUrl: String? = null,
    val fans: Int? = null,
    val albums: List<ArtistAlbum> = emptyList(),
)

@Serializable
data class FavoriteArtist(
    val name: String = "",
    val playCount: Int = 0,
)

@Serializable
data class RecentPlay(
    val song: Song,
    val playedAt: String = "",
)

@Serializable
data class PublicUserProfile(
    val userId: String = "",
    val username: String = "",
    val role: String = "user",
    val createdAt: String = "",
    val lastSeenAt: String? = null,
    val isOnline: Boolean = false,
    val hasAvatar: Boolean = false,
    val currentSong: Song? = null,
    val playlistCount: Int = 0,
    val likedSongCount: Int = 0,
    val playCount: Int = 0,
    val playlists: List<PlaylistSummary> = emptyList(),
    val recentPlays: List<RecentPlay> = emptyList(),
    val favoriteArtists: List<FavoriteArtist> = emptyList(),
    val radioName: String? = null,
    val radioDetail: String? = null,
)

@Serializable
data class RadioCountry(
    val code: String = "",
    val name: String = "",
    val stationCount: Int = 0,
)

@Serializable
data class ScanResult(
    val discoveredCount: Int = 0,
    val addedCount: Int = 0,
    val updatedCount: Int = 0,
    val removedCount: Int = 0,
)

@Serializable
data class AccountProfile(
    val userId: String = "",
    val username: String = "",
    val email: String? = null,
    val role: String = "user",
    val hasAvatar: Boolean = false,
)

@Serializable
data class LibraryLocation(
    val path: String = "",
    val defaultPath: String = "",
    val configurable: Boolean = false,
)

@Serializable
data class AudioAnalysisStatus(
    val running: Boolean = false,
    val processed: Int = 0,
    val total: Int = 0,
    val analyzed: Int = 0,
    val message: String? = null,
    val startedAt: String = "",
    val finishedAt: String? = null,
)

@Serializable
data class GenreLookupStatus(
    val running: Boolean = false,
    val processed: Int = 0,
    val total: Int = 0,
    val tagged: Int = 0,
    val message: String? = null,
    val startedAt: String = "",
    val finishedAt: String? = null,
)

@Serializable
data class ServerSettings(val requireInvite: Boolean = false)

@Serializable
data class AdminUserSummary(
    val id: String = "",
    val username: String = "",
    val email: String? = null,
    val role: String = "user",
    val createdAt: String = "",
    val locked: Boolean = false,
)

@Serializable
data class AdminPasswordReset(
    val userId: String = "",
    val username: String = "",
    val password: String = "",
)

@Serializable
data class Invite(
    val id: String = "",
    val code: String = "",
    val note: String? = null,
    val createdAt: String = "",
    val expiresAt: String? = null,
    val maxUses: Int? = null,
    val useCount: Int = 0,
    val lastUsedAt: String? = null,
    val lastUsedByUsername: String? = null,
)

enum class HomePreset(val id: String, val label: String) {
    ForYou("for-you", "For you"),
    RightNow("right-now", "Right now"),
    Rediscover("rediscover", "Rediscover"),
    DeepCuts("deep-cuts", "Deep cuts"),
    Fresh("fresh", "Fresh"),
}

data class HomeFilters(
    val preset: HomePreset = HomePreset.ForYou,
    val familiarity: Double = 0.5,
    val hideRecent: Boolean = false,
    val likedArtistsOnly: Boolean = false,
    val genre: String? = null,
    val origin: String? = null,
    val sameType: Boolean = false,
    val yearFrom: Int? = null,
    val yearTo: Int? = null,
    val energy: Double? = null,
    val valence: Double? = null,
) {
    val activeCount: Int
        get() {
            var count = 0
            if (preset != HomePreset.ForYou) count++
            if (familiarity < 0.49 || familiarity > 0.51) count++
            if (hideRecent) count++
            if (likedArtistsOnly) count++
            if (!genre.isNullOrBlank()) count++
            if (!origin.isNullOrBlank()) count++
            if (yearFrom != null || yearTo != null) count++
            if (energy != null) count++
            if (valence != null) count++
            return count
        }
}
