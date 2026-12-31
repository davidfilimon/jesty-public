package com.jesty.android

import kotlinx.serialization.Serializable
import kotlinx.serialization.Transient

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
    val externalPopularity: Int? = null,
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
data class SmartPlaylistRules(
    val genres: List<String> = emptyList(),
    val origins: List<String> = emptyList(),
    val artists: List<String> = emptyList(),
    val yearFrom: Int? = null,
    val yearTo: Int? = null,
    val minRating: Int? = null,
    val likedOnly: Boolean = false,
    val unplayedOnly: Boolean = false,
    val sort: String = "newest",
)

@Serializable
data class SmartPlaylistSummary(
    val id: String,
    val name: String = "",
    val description: String = "",
    val songCount: Int = 0,
    val custom: Boolean = false,
    val rules: SmartPlaylistRules? = null,
)

@Serializable
data class SmartPlaylistDetails(
    val id: String,
    val name: String = "",
    val description: String = "",
    val songs: List<Song> = emptyList(),
    val custom: Boolean = false,
    val rules: SmartPlaylistRules? = null,
)

@Serializable
data class TasteFacet(
    val id: String = "",
    val label: String = "",
    val songCount: Int = 0,
)

@Serializable
data class TasteArtistFacet(
    val name: String = "",
    val songCount: Int = 0,
)

@Serializable
data class TasteProfile(
    val configured: Boolean = false,
    val genres: List<String> = emptyList(),
    val origins: List<String> = emptyList(),
    val artists: List<String> = emptyList(),
    val availableGenres: List<TasteFacet> = emptyList(),
    val availableOrigins: List<TasteFacet> = emptyList(),
    val availableArtists: List<TasteArtistFacet> = emptyList(),
)

@Serializable
data class DailyMix(
    val id: String = "",
    val title: String = "",
    val subtitle: String = "",
    val songs: List<Song> = emptyList(),
)

@Serializable
data class TasteProfileUpdate(
    val genres: List<String> = emptyList(),
    val origins: List<String> = emptyList(),
    val artists: List<String> = emptyList(),
)

@Serializable
data class SmartPlaylistWrite(
    val name: String,
    val rules: SmartPlaylistRules,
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
    @Transient val fromMix: Boolean = false,
)

@Serializable
data class LibraryMeta(
    val songCount: Int = 0,
    val libraryVersion: String = "",
    val searchMode: String = "full",
    val threshold: Int = 0,
    // Per-shelf stamps from newer servers; null on older ones.
    val likedVersion: String? = null,
    val ratingsVersion: String? = null,
    val playlistsVersion: String? = null,
    val messagesVersion: String? = null,
    val profileVersion: String? = null,
    val homeVersion: String? = null,
    val sharedPlaylistsVersion: String? = null,
)

@Serializable
data class LibraryJobStatus(
    val analysis: AudioAnalysisStatus? = null,
    val genres: GenreLookupStatus? = null,
)

@Serializable
data class PagedSongs(
    val songs: List<Song> = emptyList(),
    val total: Int = 0,
    val page: Int = 1,
    val pageSize: Int = 60,
    val hasMore: Boolean = false,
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
    val dailyMixes: List<DailyMix> = emptyList(),
    val originLabels: Map<String, String> = emptyMap(),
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
