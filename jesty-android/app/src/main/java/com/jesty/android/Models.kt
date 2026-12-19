package com.jesty.android

import kotlinx.serialization.Serializable

@Serializable
data class AuthTokens(
    val userId: String = "",
    val username: String = "",
    val accessToken: String = "",
    val accessTokenExpiresAt: String = "",
    val refreshToken: String = "",
    val refreshTokenExpiresAt: String = "",
    val role: String = "user",
)

@Serializable
data class Song(
    val id: String,
    val title: String = "",
    val artist: String? = null,
    val album: String? = null,
    val genre: String? = null,
    val country: String? = null,
    val year: Int? = null,
    val filePath: String = "",
    val format: String = "",
    val durationSeconds: Int? = null,
    val sizeBytes: Long = 0,
    val modifiedAt: String = "",
    val indexedAt: String = "",
)

@Serializable
data class PlaylistSummary(
    val id: String,
    val name: String = "",
    val createdAt: String = "",
    val updatedAt: String = "",
    val songCount: Int = 0,
    val hasCover: Boolean = false,
    val ownerUserId: String? = null,
    val ownerUsername: String? = null,
    val isOwner: Boolean? = null,
    val isShared: Boolean? = null,
    val isPublic: Boolean? = null,
)

@Serializable
data class PlaylistDetails(
    val id: String,
    val name: String = "",
    val createdAt: String = "",
    val updatedAt: String = "",
    val hasCover: Boolean = false,
    val songs: List<Song> = emptyList(),
    val ownerUserId: String? = null,
    val ownerUsername: String? = null,
    val isOwner: Boolean? = null,
    val canEdit: Boolean? = null,
    val members: List<PlaylistMemberInfo>? = null,
    val isPublic: Boolean? = null,
)

@Serializable
data class SongRatingInfo(
    val songId: String,
    val rating: Int = 0,
)

@Serializable
data class SmartPlaylistSummary(
    val id: String,
    val name: String = "",
    val description: String = "",
    val songCount: Int = 0,
)

@Serializable
data class SmartPlaylistDetails(
    val id: String,
    val name: String = "",
    val description: String = "",
    val songs: List<Song> = emptyList(),
)

@Serializable
data class Recommendation(
    val song: Song,
    val reason: String = "",
)

@Serializable
data class AlbumRecommendation(
    val album: String = "",
    val artist: String? = null,
    val coverSongId: String = "",
    val reason: String = "",
    val songs: List<Song> = emptyList(),
)

@Serializable
data class HomeData(
    val recommended: List<Recommendation> = emptyList(),
    val recentlyPlayed: List<Song> = emptyList(),
    val recommendedAlbums: List<AlbumRecommendation> = emptyList(),
    val genres: List<String> = emptyList(),
    val origins: List<String> = emptyList(),
    val yearMin: Int? = null,
    val yearMax: Int? = null,
    val analyzedSongs: Int = 0,
    val community: List<Recommendation> = emptyList(),
)

@Serializable
data class PlaybackTicket(
    val streamUrl: String,
    val expiresAt: String = "",
    val ticket: String? = null,
    val gainDb: Double? = null,
)

@Serializable
data class RecapSong(
    val song: Song,
    val playCount: Int = 0,
    val listeningSeconds: Int = 0,
)

@Serializable
data class RecapArtist(
    val name: String = "",
    val playCount: Int = 0,
    val listeningSeconds: Int = 0,
)

@Serializable
data class RecapGenre(
    val name: String = "",
    val playCount: Int = 0,
)

@Serializable
data class YearRecap(
    val year: Int = 0,
    val totalPlays: Int = 0,
    val completedPlays: Int = 0,
    val listeningSeconds: Int = 0,
    val uniqueSongs: Int = 0,
    val uniqueArtists: Int = 0,
    val monthlyPlays: List<Int> = emptyList(),
    val topSongs: List<RecapSong> = emptyList(),
    val topArtists: List<RecapArtist> = emptyList(),
    val topGenres: List<RecapGenre> = emptyList(),
)

@Serializable
data class RadioStation(
    val id: String,
    val name: String = "",
    val streamUrl: String = "",
    val favicon: String? = null,
    val tags: String? = null,
    val country: String? = null,
    val countryCode: String? = null,
    val language: String? = null,
    val bitrate: Int = 0,
    val codec: String? = null,
    val hls: Boolean = false,
)
