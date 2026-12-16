package com.jesty.android

import kotlinx.serialization.Serializable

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
