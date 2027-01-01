import Foundation
import CryptoKit

struct AuthTokens: Codable, Equatable {
    let userId: UUID
    let username: String
    let accessToken: String
    let accessTokenExpiresAt: Date
    let refreshToken: String
    let refreshTokenExpiresAt: Date
    let role: String
}

struct RegistrationStatus: Codable, Equatable {
    let registrationOpen: Bool
    let requiresInvite: Bool
}

struct ServerUpdateStatus: Codable, Equatable {
    let supported: Bool
    let available: Bool
    let currentRevision: String?
    let latestRevision: String?
    let branch: String?
    let reason: String?
    let updateRunning: Bool
    let partyRunning: Bool
}

/// Cheap local-only check used while the server is updating.
struct ServerUpdateState: Codable {
    let supported: Bool
    let available: Bool
    let currentRevision: String?
    let latestRevision: String?
    let updateRunning: Bool
}

struct Song: Codable, Identifiable, Hashable {
    let id: UUID
    let title: String
    let artist: String?
    let album: String?
    let genre: String?
    let year: Int?
    /// Deezer track rank (0–1,000,000); nil when the lookup had no match.
    let externalPopularity: Int?
    let filePath: String
    let format: String
    let durationSeconds: Int?
    let sizeBytes: Int64
    let modifiedAt: Date
    let indexedAt: Date
}

// MARK: - Internet radio

struct RadioStation: Codable, Identifiable, Hashable {
    let id: String
    let name: String
    let streamUrl: String
    let favicon: String?
    let tags: String?
    let country: String?
    let countryCode: String?
    let language: String?
    let bitrate: Int
    let codec: String?
    let hls: Bool

    /// "Romania · jazz, chillout · 128 kbps", the same summary the web page shows.
    var meta: String {
        var parts: [String] = []
        if let country, !country.isEmpty {
            parts.append(country)
        }
        if let tags {
            let top = tags
                .split(separator: ",")
                .map { $0.trimmingCharacters(in: .whitespaces) }
                .filter { !$0.isEmpty }
                .prefix(3)
                .joined(separator: ", ")
            if !top.isEmpty {
                parts.append(top)
            }
        }
        if bitrate > 0 {
            parts.append("\(bitrate) kbps")
        }
        return parts.joined(separator: " · ")
    }

    /// A synthetic library song so the shared player bar and now-playing sheet
    /// can display a live stream that has no row in the library.
    var playerSong: Song {
        Song(
            id: stableId,
            title: name,
            artist: meta.isEmpty ? "Internet radio" : meta,
            album: "Internet radio",
            genre: nil,
            year: nil,
            externalPopularity: nil,
            filePath: streamUrl,
            format: (codec?.isEmpty == false ? codec : nil) ?? "stream",
            durationSeconds: nil,
            sizeBytes: 0,
            modifiedAt: .now,
            indexedAt: .now
        )
    }

    private var stableId: UUID {
        if let parsed = UUID(uuidString: id) {
            return parsed
        }
        let digest = SHA256.hash(data: Data(id.utf8))
        let bytes = Array(digest.prefix(16))
        let tuple = (
            bytes[0], bytes[1], bytes[2], bytes[3],
            bytes[4], bytes[5], bytes[6], bytes[7],
            bytes[8], bytes[9], bytes[10], bytes[11],
            bytes[12], bytes[13], bytes[14], bytes[15]
        )
        return UUID(uuid: tuple)
    }
}

struct RadioCountry: Codable, Identifiable, Hashable {
    let code: String
    let name: String
    let stationCount: Int

    var id: String { code }
}

struct PlaylistSummary: Codable, Identifiable, Hashable {
    let id: UUID
    let name: String
    let createdAt: Date
    let updatedAt: Date
    let songCount: Int
    let hasCover: Bool
    let ownerUsername: String?
    let isOwner: Bool?
    let isShared: Bool?
    /// Optional so a client can still talk to a server from before visibility
    /// existed; a missing value means public.
    let isPublic: Bool?
}

// MARK: - Playlists shared by a synced server

struct SharedPlaylistInfo: Codable, Identifiable, Hashable {
    let id: UUID
    let name: String
    let peerName: String
    let songCount: Int
    let availableSongCount: Int
    let imported: Bool
    let localPlaylistId: UUID?
    let dismissed: Bool
}

struct SharedPlaylistTrack: Codable, Hashable, Identifiable {
    let songId: UUID?
    let title: String
    let artist: String?
    let album: String?
    let durationSeconds: Int?
    let available: Bool

    var id: String { "\(songId?.uuidString ?? "-")-\(title)-\(album ?? "")" }
}

struct SharedPlaylistDetails: Codable, Identifiable {
    let id: UUID
    let name: String
    let peerName: String
    let songCount: Int
    let availableSongCount: Int
    let imported: Bool
    let localPlaylistId: UUID?
    let dismissed: Bool
    let songs: [SharedPlaylistTrack]
}

struct SharedPlaylistImportResult: Codable {
    let playlistId: UUID
    let name: String
    let songCount: Int
}

struct PlaylistMemberInfo: Codable, Identifiable, Hashable {
    let userId: UUID
    let username: String
    let hasAvatar: Bool
    let isOwner: Bool

    var id: UUID { userId }
}

struct PlaylistDetails: Codable, Identifiable {
    let id: UUID
    let name: String
    let createdAt: Date
    let updatedAt: Date
    let hasCover: Bool
    let songs: [Song]
    let ownerUserId: UUID?
    let ownerUsername: String?
    let isOwner: Bool?
    let canEdit: Bool?
    let members: [PlaylistMemberInfo]?
    let isPublic: Bool?
}

struct PlaybackTicket: Codable {
    let streamUrl: String
    let expiresAt: Date
    let ticket: String?
    /// ReplayGain-style volume adjustment in dB from the analysed loudness.
    let gainDb: Double?
}

// MARK: - Ratings, smart playlists and the year recap

struct SongRatingInfo: Codable {
    let songId: UUID
    let rating: Int
}

struct SmartPlaylistRules: Codable, Hashable {
    let genres: [String]
    let origins: [String]
    let artists: [String]
    let yearFrom: Int?
    let yearTo: Int?
    let minRating: Int?
    let likedOnly: Bool
    let unplayedOnly: Bool
    let sort: String

    init(
        genres: [String] = [],
        origins: [String] = [],
        artists: [String] = [],
        yearFrom: Int? = nil,
        yearTo: Int? = nil,
        minRating: Int? = nil,
        likedOnly: Bool = false,
        unplayedOnly: Bool = false,
        sort: String = "newest"
    ) {
        self.genres = genres
        self.origins = origins
        self.artists = artists
        self.yearFrom = yearFrom
        self.yearTo = yearTo
        self.minRating = minRating
        self.likedOnly = likedOnly
        self.unplayedOnly = unplayedOnly
        self.sort = sort
    }
}

struct SmartPlaylistSummary: Codable, Identifiable, Hashable {
    let id: String
    let name: String
    let description: String
    let songCount: Int
    let custom: Bool?
    let rules: SmartPlaylistRules?

    init(
        id: String,
        name: String,
        description: String,
        songCount: Int,
        custom: Bool? = nil,
        rules: SmartPlaylistRules? = nil
    ) {
        self.id = id
        self.name = name
        self.description = description
        self.songCount = songCount
        self.custom = custom
        self.rules = rules
    }

    init?(details: SmartPlaylistDetails) {
        self.init(
            id: details.id,
            name: details.name,
            description: details.description,
            songCount: details.songs.count,
            custom: details.custom,
            rules: details.rules
        )
    }
}

struct TasteFacet: Codable, Identifiable, Hashable {
    let id: String
    let label: String
    let songCount: Int
}

struct TasteArtistFacet: Codable, Identifiable, Hashable {
    let name: String
    let songCount: Int

    var id: String { name }
}

struct TasteProfile: Codable, Hashable {
    let configured: Bool
    let genres: [String]
    let origins: [String]
    let artists: [String]
    let availableGenres: [TasteFacet]
    let availableOrigins: [TasteFacet]
    let availableArtists: [TasteArtistFacet]
}

struct TasteProfileUpdate: Encodable {
    let genres: [String]
    let origins: [String]
    let artists: [String]
}

struct SmartPlaylistWrite: Encodable {
    let name: String
    let rules: SmartPlaylistRules
}

struct DailyMix: Codable, Identifiable, Hashable {
    let id: String
    let title: String
    let subtitle: String
    let songs: [Song]
}

struct LibraryMeta: Codable {
    let songCount: Int
    let libraryVersion: String
    let searchMode: String
    let threshold: Int
    // Per-shelf stamps from newer servers; nil on older ones.
    var likedVersion: String? = nil
    var ratingsVersion: String? = nil
    var playlistsVersion: String? = nil
    var messagesVersion: String? = nil
    var profileVersion: String? = nil
    var homeVersion: String? = nil
    var sharedPlaylistsVersion: String? = nil
}

struct PagedSongs: Codable {
    let songs: [Song]
    let total: Int
    let page: Int
    let pageSize: Int
    let hasMore: Bool
}

/// Distinct SF Symbol per computed smart playlist so Home and Playlists stay
/// readable at a glance. Kept in an existing target file so the checked-in
/// Xcode project picks it up without regenerating.
func smartPlaylistSymbol(_ id: String) -> String {
    switch id {
    case "recently-added":
        return "sparkles"
    case "recently-played":
        return "clock"
    case "on-repeat":
        return "repeat"
    case "forgotten-favourites":
        return "heart"
    case "top-rated":
        return "star.fill"
    case "never-played":
        return "eye.slash"
    case "custom":
        return "wand.and.stars"
    default:
        return "music.note.list"
    }
}

struct SmartPlaylistDetails: Codable, Identifiable {
    let id: String
    let name: String
    let description: String
    let songs: [Song]
    let custom: Bool?
    let rules: SmartPlaylistRules?
}

struct RecapSong: Codable, Identifiable {
    let song: Song
    let playCount: Int
    let listeningSeconds: Int

    var id: UUID { song.id }
}

struct RecapArtist: Codable, Identifiable {
    let name: String
    let playCount: Int
    let listeningSeconds: Int

    var id: String { name }
}

struct RecapGenre: Codable, Identifiable {
    let name: String
    let playCount: Int

    var id: String { name }
}

struct YearRecap: Codable {
    let year: Int
    let totalPlays: Int
    let completedPlays: Int
    let listeningSeconds: Int
    let uniqueSongs: Int
    let uniqueArtists: Int
    let monthlyPlays: [Int]
    let topSongs: [RecapSong]
    let topArtists: [RecapArtist]
    let topGenres: [RecapGenre]
}

// MARK: - Radio DJ

struct RadioDJStatus: Codable, Equatable {
    let enabled: Bool
    let ttsConfigured: Bool
    let llmConfigured: Bool
    let ready: Bool?
    let ttsReachable: Bool?
    let llmReachable: Bool?
    let stationName: String?

    /// Older servers only report the configuration flags; prefer the live probe.
    var isAvailable: Bool {
        enabled && (ready ?? ttsConfigured)
    }

    var displayName: String {
        let trimmed = stationName?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        return trimmed.isEmpty ? "Radio DJ" : trimmed
    }
}

struct RadioDJIntro: Codable, Equatable {
    let script: String
    let voice: String
    let voiceLabel: String?
    let usedLlm: Bool
    let hasAudio: Bool
    let clipId: String?
    let audioUrl: String?
}

/// Device-local playback preferences, stored in UserDefaults like the web settings.
enum PlaybackPreferences {
    private static let crossfadeKey = "jesty-crossfade-seconds"
    private static let normalizeKey = "jesty-normalize-loudness"
    private static let radioDJEnabledKey = "jesty-radio-dj-enabled"
    private static let radioDJEveryKey = "jesty-radio-dj-every-songs"

    static var crossfadeSeconds: Double {
        get { UserDefaults.standard.object(forKey: crossfadeKey) as? Double ?? 0 }
        set { UserDefaults.standard.set(max(0, min(12, newValue)), forKey: crossfadeKey) }
    }

    static var normalizeLoudness: Bool {
        get {
            if UserDefaults.standard.object(forKey: normalizeKey) == nil { return true }
            return UserDefaults.standard.bool(forKey: normalizeKey)
        }
        set { UserDefaults.standard.set(newValue, forKey: normalizeKey) }
    }

    static var radioDjEnabled: Bool {
        get { UserDefaults.standard.bool(forKey: radioDJEnabledKey) }
        set { UserDefaults.standard.set(newValue, forKey: radioDJEnabledKey) }
    }

    /// How many tracks play between spoken intros. 1 means after every song.
    static var radioDjEverySongs: Int {
        get {
            guard UserDefaults.standard.object(forKey: radioDJEveryKey) != nil else { return 10 }
            return max(1, min(15, UserDefaults.standard.integer(forKey: radioDJEveryKey)))
        }
        set { UserDefaults.standard.set(max(1, min(15, newValue)), forKey: radioDJEveryKey) }
    }

    /// Linear volume for a ReplayGain-style gain in dB.
    static func volume(for gainDb: Double?) -> Float {
        guard normalizeLoudness, let gainDb, gainDb.isFinite else { return 1 }
        return Float(min(1, max(0, pow(10, gainDb / 20))))
    }
}

struct ServerSettings: Codable {
    let requireInvite: Bool
}

/// Where a phone should point to reach this server, plus the invite code it needs
/// when invitations are required. Mirrors the server's `ServerConnectInfo`.
struct ServerConnectInfo: Codable {
    let url: String
    let inviteCode: String?
    let requireInvite: Bool
}

// MARK: - Listening parties

struct PartyMemberInfo: Codable, Identifiable, Hashable {
    let userId: UUID
    let username: String
    let isHost: Bool
    let hasAvatar: Bool
    let joinedAt: Date

    var id: UUID { userId }
}

struct PartyRequestInfo: Codable, Identifiable, Hashable {
    let id: UUID
    let songId: UUID
    let mode: String
    let requestedByUserId: UUID
    let requestedByUsername: String
    let createdAt: Date
}

struct PartyCommandInfo: Codable, Identifiable, Hashable {
    let id: UUID
    let action: String
    let songId: UUID?
    let queue: [UUID]?
    let queueIndex: Int?
    let positionSeconds: Double?
    let requestedByUserId: UUID
    let requestedByUsername: String
    let createdAt: Date
}

struct PartyCommandInput: Codable {
    let action: String
    let songId: UUID?
    let queue: [UUID]?
    let queueIndex: Int?
    let positionSeconds: Double?
}

enum PartyCommandAction: String {
    case next
    case previous
    case play
    case pause
    case seek
    case playSong
    /// Put a song right after the one playing; the host applies it.
    case queueNext
    /// Append a song to the shared queue; the host applies it.
    case queueEnd
    /// Move a queued song to another position; the host applies it.
    case queueMove
}

struct PartyRadioDjInfo: Codable, Equatable {
    let clipId: UUID
    let script: String
    let voiceLabel: String
    let positionSeconds: Double
}

struct PartyRadioDjUpdate: Codable, Equatable {
    let clipId: UUID
    let script: String
    let voiceLabel: String
    let positionSeconds: Double
}

struct PartyState: Codable, Identifiable {
    let id: UUID
    let code: String
    let hostUserId: UUID
    let hostUsername: String
    let hostClientId: String
    let members: [PartyMemberInfo]
    let songId: UUID?
    let queue: [UUID]
    let queueIndex: Int
    let queueName: String?
    let positionSeconds: Double
    let isPlaying: Bool
    let requests: [PartyRequestInfo]
    let updatedAt: Date
    /// Optional so a client can still talk to a server from before playback
    /// commands existed; a missing value means no pending transport changes.
    let commands: [PartyCommandInfo]?
    /// The host's Radio DJ clip while it is speaking, shared with the party.
    let radioDj: PartyRadioDjInfo?
    /// True when only the host's device should output audio.
    let hostOnlyAudio: Bool?
}

struct PartyPlaybackUpdate: Codable {
    let songId: UUID?
    let queue: [UUID]
    let queueIndex: Int
    let queueName: String?
    let positionSeconds: Double
    let isPlaying: Bool
    let radioDjActive: Bool?
    let radioDj: PartyRadioDjUpdate?
}

enum PartySongMode: String {
    case next
    case end
}

struct LibraryLocation: Codable {
    let path: String
    let defaultPath: String
    let configurable: Bool
}

struct PresenceRequest: Codable {
    let songId: UUID?
    let isPlaying: Bool
    let clientId: String
    let radioName: String?
    let radioDetail: String?
    let deviceName: String?
}

struct PresenceAck: Codable {
    let shouldPause: Bool
}

struct SongLyrics: Codable {
    let syncedLyrics: String?
    let plainLyrics: String?
    let instrumental: Bool
    let source: String
}

struct ActivityUser: Codable, Identifiable, Hashable {
    let userId: UUID
    let username: String
    let role: String
    let songId: UUID?
    let songTitle: String?
    let songArtist: String?
    let hasAvatar: Bool

    var id: UUID { userId }
}

/// A lightweight account row from the search bar; it does not include the
/// playing state detail that the online Friends list has.
struct UserSearchResult: Codable, Identifiable, Hashable {
    let userId: UUID
    let username: String
    let role: String
    let hasAvatar: Bool
    let isOnline: Bool

    var id: UUID { userId }
}

struct ArtistSearchResult: Codable, Identifiable, Hashable {
    let name: String
    let songCount: Int
    let coverSongId: UUID?
    let pictureUrl: String?
    let popularity: Int?

    var id: String { name }
}

struct AlbumSearchResult: Codable, Identifiable, Hashable {
    let name: String
    let artist: String?
    let songCount: Int
    let coverSongId: UUID?
    let popularity: Int?

    var id: String { "\(name)|\(artist ?? "")" }
}

/// Where a search points best, the way Spotify puts one card on top.
struct SearchTopResult: Codable, Hashable {
    let kind: String
    let title: String
    let subtitle: String
    let songId: UUID?
    let artistName: String?
    let userId: UUID?
}

/// Response of `GET /api/search`: relevance-ranked songs plus the top artists,
/// albums and accounts from the server's in-memory index.
struct UnifiedSearchResponse: Codable, Hashable {
    let query: String
    let topResult: SearchTopResult?
    let songs: [Song]
    let hasMoreSongs: Bool
    let artists: [ArtistSearchResult]
    let albums: [AlbumSearchResult]
    let accounts: [UserSearchResult]
}

extension Int {
    /// Deezer popularity and fan counts: 912K instead of an exact rank.
    var compactCount: String {
        let value = Swift.max(0, self)
        if value < 1_000 { return "\(value)" }
        let units: [(Int, String)] = [
            (1_000_000_000, "B"),
            (1_000_000, "M"),
            (1_000, "K"),
        ]
        let locale = Locale(identifier: "en_US_POSIX")
        for (index, unit) in units.enumerated() where value >= unit.0 {
            let scaled = Double(value) / Double(unit.0)
            let digits = scaled >= 10 ? 0 : 1
            let format = digits == 0 ? "%.0f" : "%.1f"
            let rounded = Double(String(format: format, locale: locale, scaled)) ?? scaled
            // 999_700 should read as 1M, not 1000K.
            if rounded >= 1_000, index > 0 {
                let promoted = rounded / 1_000
                let promotedFormat = promoted >= 10 ? "%.0f" : "%.1f"
                let promotedText = String(format: promotedFormat, locale: locale, promoted)
                let trimmedPromoted = promotedText.hasSuffix(".0")
                    ? String(promotedText.dropLast(2))
                    : promotedText
                return "\(trimmedPromoted)\(units[index - 1].1)"
            }
            let formatted = String(format: format, locale: locale, scaled)
            let trimmed = formatted.hasSuffix(".0") ? String(formatted.dropLast(2)) : formatted
            return "\(trimmed)\(unit.1)"
        }
        return "\(value)"
    }
}

struct FavoriteArtist: Codable, Hashable {
    let name: String
    let playCount: Int
}

struct RecentPlay: Codable, Identifiable, Hashable {
    let song: Song
    let playedAt: Date

    var id: String { "\(song.id)-\(playedAt.timeIntervalSince1970)" }
}

struct PublicUserProfile: Codable, Identifiable {
    let userId: UUID
    let username: String
    let role: String
    let createdAt: Date
    let lastSeenAt: Date?
    let isOnline: Bool
    let hasAvatar: Bool
    let currentSong: Song?
    let playlistCount: Int
    let likedSongCount: Int
    let playCount: Int
    let playlists: [PlaylistSummary]
    let recentPlays: [RecentPlay]
    let favoriteArtists: [FavoriteArtist]

    var id: UUID { userId }
}

struct HomeData: Codable {
    let recommended: [Recommendation]
    let recentlyPlayed: [Song]
    let recommendedAlbums: [AlbumRecommendation]?
    /// Tracks other listeners play that this listener has not heard yet.
    let community: [Recommendation]?
    /// Per-day mixes built from the listener's taste and library.
    let dailyMixes: [DailyMix]?
    /// Human labels for origin ids, e.g. "za" -> "South Africa".
    let originLabels: [String: String]?
    let genres: [String]?
    /// Origin groups present in the library, e.g. "romanian", "latin".
    let origins: [String]?
    let yearMin: Int?
    let yearMax: Int?
    let analyzedSongs: Int?
}

enum HomePreset: String, CaseIterable, Identifiable {
    case forYou = "for-you"
    case rightNow = "right-now"
    case rediscover
    case deepCuts = "deep-cuts"
    case fresh

    var id: String { rawValue }
}

struct HomeFilters: Equatable {
    var preset: HomePreset = .forYou
    var familiarity: Double = 0.5
    var hideRecent = false
    var likedArtistsOnly = false
    var genre: String?
    var origin: String?
    var yearFrom: Int?
    var yearTo: Int?
    var energy: Double?
    var valence: Double?
}

/// A new album or EP by an artist this listener plays, from the server's daily
/// release check. `releaseDate` stays a `yyyy-MM-dd` string so the day does not
/// shift with the time zone.
struct ReleaseNotification: Codable, Identifiable {
    let artist: String
    let album: String
    let releaseDate: String?
    let recordType: String
    let coverUrl: String?
    let url: String?

    var id: String { "\(artist)|\(album)" }
}

/// The newest release date this account has opened the bell on, shared by every
/// device so clearing the badge on the phone clears it on the web too.
struct ReleaseSeenState: Codable {
    let seenDate: String?
}

struct AudioAnalysisStatus: Codable {
    let running: Bool
    let processed: Int
    let total: Int
    let analyzed: Int
    let message: String?
    let startedAt: Date
    let finishedAt: Date?
}

struct GenreMatch: Codable, Identifiable {
    let songId: UUID
    let title: String
    let artist: String?
    let album: String?
    let genre: String?
    let cover: Bool
    let moved: Bool?
    let previousTitle: String?

    var id: String { "\(songId)-\(title)" }
}

struct GenreLookupStatus: Codable {
    let running: Bool
    let processed: Int
    let total: Int
    let tagged: Int
    let message: String?
    let startedAt: Date
    let finishedAt: Date?
    let matches: [GenreMatch]?
}

enum RecommendationFeedbackKind: String, Codable {
    case more
    case less
}

struct RecommendationFeedbackRequest: Encodable {
    let songId: UUID
    let kind: String
}

/// Asks the recommendation radio for tracks that continue a queue. `exclude`
/// holds the songs already queued, so the answer does not repeat them;
/// `seedSongId` is the track the queue started from, and `filters` are the Home
/// controls, applied to the radio too.
struct RadioRecommendationRequest: Encodable {
    let exclude: [UUID]
    let count: Int
    let seedSongId: UUID?
    let filters: RadioRecommendationFilters?
    /// When this station started, so the server's live window begins there.
    let stationStartedAt: Date?
}

/// The recommendation controls sent with a radio request. Optional fields are
/// only encoded when the listener picked them.
struct RadioRecommendationFilters: Encodable {
    let preset: String
    let familiarity: Double
    let hideRecent: Bool
    let likedArtistsOnly: Bool
    let genre: String?
    let origin: String?
    let yearFrom: Int?
    let yearTo: Int?
    let energy: Double?
    let valence: Double?
    let sameType: Bool

    init(home: HomeFilters, sameType: Bool = false) {
        let trimmedGenre = home.genre?.trimmingCharacters(in: .whitespacesAndNewlines)
        let trimmedOrigin = home.origin?.trimmingCharacters(in: .whitespacesAndNewlines)
        preset = home.preset.rawValue
        familiarity = home.familiarity
        hideRecent = home.hideRecent
        likedArtistsOnly = home.likedArtistsOnly
        genre = trimmedGenre?.isEmpty == false ? trimmedGenre : nil
        origin = trimmedOrigin?.isEmpty == false ? trimmedOrigin : nil
        yearFrom = home.yearFrom
        yearTo = home.yearTo
        energy = home.energy
        valence = home.valence
        self.sameType = sameType
    }
}

// MARK: - Artists

struct ArtistAlbumInfo: Codable, Identifiable, Hashable {
    let title: String
    let coverUrl: String?
    let releaseDate: String?
    let recordType: String
    let link: String?

    var id: String { "\(title)|\(recordType)|\(releaseDate ?? "")" }

    /// "2024" when Deezer knows the release date.
    var year: String? {
        guard let releaseDate, releaseDate.count >= 4 else { return nil }
        return String(releaseDate.prefix(4))
    }

    var typeLabel: String {
        switch recordType {
        case "single": return "Single"
        case "ep": return "EP"
        default: return "Album"
        }
    }
}

struct ArtistProfile: Codable {
    let name: String
    let pictureUrl: String?
    let deezerUrl: String?
    let fans: Int?
    let albums: [ArtistAlbumInfo]
}

struct AlbumRecommendation: Codable, Identifiable {
    let album: String
    let artist: String?
    let coverSongId: UUID
    let reason: String
    let songs: [Song]

    var id: String { "\(album)|\(artist ?? "")" }

    /// Builds the album sheet from the songs already in the library, grouping
    /// them by album name the same way the server does.
    static func fromLibrary(song: Song, songs: [Song]) -> AlbumRecommendation? {
        guard let album = song.album?.trimmingCharacters(in: .whitespacesAndNewlines),
              !album.isEmpty else {
            return nil
        }
        let tracks = songs.filter { candidate in
            (candidate.album ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
                .localizedCaseInsensitiveCompare(album) == .orderedSame
        }
        .sorted { $0.filePath.localizedCaseInsensitiveCompare($1.filePath) == .orderedAscending }
        guard let cover = tracks.first else {
            return nil
        }
        return AlbumRecommendation(
            album: album,
            artist: resolveArtist(tracks),
            coverSongId: cover.id,
            reason: "",
            songs: tracks
        )
    }

    /// The artist(s) credited on every track of the release. A guest that only
    /// appears on a few tracks is dropped, so an album by one artist with
    /// features is not labelled "Various artists"; a compilation where no artist
    /// spans the album keeps that label, and a two-artist split names both.
    static func resolveArtist(_ songs: [Song]) -> String? {
        let firstRaw = songs
            .compactMap { $0.artist?.trimmingCharacters(in: .whitespacesAndNewlines) }
            .first { !$0.isEmpty }
        guard let firstRaw else { return nil }

        let firstNames = splitArtistNames(firstRaw)
        if firstNames.isEmpty { return firstRaw }

        var common: Set<String>?
        var credited: [String] = []
        var creditedKeys = Set<String>()
        for song in songs {
            let names = splitArtistNames(song.artist)
            if names.isEmpty { continue }

            for name in names {
                if creditedKeys.insert(name.lowercased()).inserted {
                    credited.append(name)
                }
            }

            let keys = Set(names.map { $0.lowercased() })
            if let current = common {
                common = current.intersection(keys)
            } else {
                common = keys
            }
        }

        if let common, !common.isEmpty {
            // The first track already lists exactly the shared names: keep its
            // original spelling and separators ("Earth, Wind & Fire").
            if common == Set(firstNames.map { $0.lowercased() }) {
                return firstRaw
            }

            // Keep the lead artist's own punctuation when only a featured guest
            // was dropped ("Tyler, The Creator feat. X").
            if let lead = featuredLead(firstRaw) {
                let leadNames = splitArtistNames(lead)
                if leadNames.count == common.count,
                   leadNames.allSatisfy({ common.contains($0.lowercased()) }) {
                    return lead
                }
            }

            return firstNames
                .filter { common.contains($0.lowercased()) }
                .joined(separator: " & ")
        }

        switch credited.count {
        case 0: return nil
        case 1: return credited[0]
        case 2: return "\(credited[0]) & \(credited[1])"
        default: return "Various artists"
        }
    }

    /// The part before "feat."/"ft."/"with", so a guest does not force the lead
    /// credit to lose its punctuation.
    private static func featuredLead(_ artist: String) -> String? {
        guard let regex = try? NSRegularExpression(
            pattern: "\\s+(?:feat\\.?|ft\\.?|featuring|with)\\s+",
            options: [.caseInsensitive]
        ) else {
            return nil
        }
        let range = NSRange(artist.startIndex..<artist.endIndex, in: artist)
        guard let match = regex.firstMatch(in: artist, range: range),
              let matchRange = Range(match.range, in: artist) else {
            return nil
        }
        let lead = String(artist[..<matchRange.lowerBound])
            .trimmingCharacters(in: .whitespacesAndNewlines)
            .trimmingCharacters(in: CharacterSet(charactersIn: " ,&;"))
        return lead.isEmpty ? nil : lead
    }

    private static func splitArtistNames(_ artist: String?) -> [String] {
        guard let value = artist?.trimmingCharacters(in: .whitespacesAndNewlines),
              !value.isEmpty else {
            return []
        }
        guard let regex = try? NSRegularExpression(
            pattern: "\\s*(?:&|,|;|\\bfeat\\.?\\b|\\bft\\.?\\b|\\bfeaturing\\b|\\bwith\\b)\\s*",
            options: [.caseInsensitive]
        ) else {
            return [value]
        }

        var names: [String] = []
        var cursor = value.startIndex
        let fullRange = NSRange(value.startIndex..<value.endIndex, in: value)
        for match in regex.matches(in: value, range: fullRange) {
            guard let range = Range(match.range, in: value) else { continue }
            let piece = value[cursor..<range.lowerBound]
                .trimmingCharacters(in: .whitespacesAndNewlines)
            if !piece.isEmpty { names.append(piece) }
            cursor = range.upperBound
        }
        let tail = value[cursor...].trimmingCharacters(in: .whitespacesAndNewlines)
        if !tail.isEmpty { names.append(tail) }

        var seen = Set<String>()
        return names.filter { seen.insert($0.lowercased()).inserted }
    }
}

struct Recommendation: Codable, Identifiable, Hashable {
    let song: Song
    let reason: String

    var id: UUID { song.id }
}

struct ScanResult: Codable {
    let discoveredCount: Int
    let addedCount: Int
    let updatedCount: Int
    let removedCount: Int
}

struct ImportedAudioFile: Sendable {
    let name: String
    let contentType: String
    let data: Data
}

struct AccountProfile: Codable {
    let userId: UUID
    let username: String
    let email: String?
    let role: String
    let hasAvatar: Bool
}

struct AccountSession: Codable, Identifiable, Hashable {
    let id: UUID
    let deviceName: String?
    let clientId: String?
    let createdAt: Date
    let lastSeenAt: Date
    let expiresAt: Date
    let current: Bool
}

struct ScrobblingSettings: Codable {
    let listenBrainzConnected: Bool
}

struct UpdateScrobblingBody: Encodable {
    let listenBrainzToken: String?
}

/// One account as the admin list shows it.
struct AdminUserSummary: Codable, Identifiable, Hashable {
    let id: UUID
    let username: String
    let email: String?
    let role: String
    let createdAt: Date
    let locked: Bool
}

/// The one-time password an admin reset produced for another account.
struct AdminPasswordReset: Codable {
    let userId: UUID
    let username: String
    let password: String
}

struct Invite: Codable, Identifiable, Hashable {
    let id: UUID
    let code: String
    let note: String?
    let createdAt: Date
    let expiresAt: Date?
    let maxUses: Int?
    let useCount: Int
    let lastUsedAt: Date?
    let lastUsedByUsername: String?
}

struct CreateInviteRequest: Codable {
    let note: String?
    let expiresInDays: Int?
    let maxUses: Int?
}

struct UpdateSongRequest: Codable {
    let title: String
    let artist: String?
    let album: String?
}

enum JestyJSON {
    /// A fresh decoder per call: unlike the old shared instance, this cannot race
    /// when the library loads several endpoints concurrently.
    static var decoder: JSONDecoder { makeDecoder() }

    /// Tokens are persisted by the app, so the encoder has to match the decoder's
    /// date format. The default encoder wrote numbers that the decoder rejected,
    /// which logged the user out on every cold launch.
    static let encoder: JSONEncoder = {
        let encoder = JSONEncoder()
        encoder.dateEncodingStrategy = .iso8601
        return encoder
    }()

    private static func makeDecoder() -> JSONDecoder {
        let decoder = JSONDecoder()
        decoder.dateDecodingStrategy = .custom { decoder in
            let container = try decoder.singleValueContainer()
            let value = try container.decode(String.self)
            if let date = parseDate(value) {
                return date
            }
            throw DecodingError.dataCorruptedError(
                in: container,
                debugDescription: "Invalid date: \(value)"
            )
        }
        return decoder
    }

    private static let formatterKey = "jesty.iso8601.parser"

    /// The server writes .NET <c>DateTimeOffset</c> values such as
    /// <c>2026-12-07T12:34:56.1234567+00:00</c>: fractional seconds with up to
    /// seven digits and a colon in the offset. A direct UTF-8 parser avoids
    /// rebuilding ICU's `ISO8601DateFormatter` multiple times per song during
    /// cold-start library decoding; the formatter remains as a fallback.
    private static func parseDate(_ value: String) -> Date? {
        if let fast = parseISO8601Fast(value) {
            return fast
        }

        let threadDictionary = Thread.current.threadDictionary
        let formatter: ISO8601DateFormatter
        if let existing = threadDictionary[formatterKey] as? ISO8601DateFormatter {
            formatter = existing
        } else {
            formatter = ISO8601DateFormatter()
            threadDictionary[formatterKey] = formatter
        }
        formatter.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        if let date = formatter.date(from: value) {
            return date
        }

        formatter.formatOptions = [.withInternetDateTime]
        if let date = formatter.date(from: value) {
            return date
        }

        if let trimmed = truncateFraction(value) {
            formatter.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
            if let date = formatter.date(from: trimmed) {
                return date
            }
        }

        if let date = try? Date.ISO8601FormatStyle(timeZoneSeparator: .colon).parse(value) {
            return date
        }
        if let date = try? Date.ISO8601FormatStyle().parse(value) {
            return date
        }

        return nil
    }

    /// Zero-allocation parser for standard ISO-8601 timestamps with arbitrary
    /// fractional-second precision (`.NET` emits up to 7 digits) and `Z` or
    /// `±HH:MM` / `±HHMM` offsets.
    private static func parseISO8601Fast(_ value: String) -> Date? {
        let bytes = Array(value.utf8)
        let count = bytes.count
        guard count >= 20 else { return nil }

        @inline(__always)
        func digit(_ index: Int) -> Int? {
            let b = bytes[index]
            guard b >= 48 && b <= 57 else { return nil }
            return Int(b - 48)
        }

        @inline(__always)
        func parse2(_ index: Int) -> Int? {
            guard let a = digit(index), let b = digit(index + 1) else { return nil }
            return a * 10 + b
        }

        @inline(__always)
        func parse4(_ index: Int) -> Int? {
            guard let a = parse2(index), let b = parse2(index + 2) else { return nil }
            return a * 100 + b
        }

        guard bytes[4] == 45, bytes[7] == 45,                               // '-'
              bytes[10] == 84 || bytes[10] == 116 || bytes[10] == 32,       // 'T' / 't' / ' '
              bytes[13] == 58, bytes[16] == 58,                             // ':'
              let year = parse4(0),
              let month = parse2(5), (1...12).contains(month),
              let day = parse2(8), (1...31).contains(day),
              let hour = parse2(11), (0...23).contains(hour),
              let minute = parse2(14), (0...59).contains(minute),
              let second = parse2(17), (0...60).contains(second) else {
            return nil
        }

        var index = 19
        var nanos = 0
        if index < count && bytes[index] == 46 { // '.'
            index += 1
            var scale = 100_000_000
            var parsedDigits = 0
            while index < count, let d = digit(index) {
                if scale > 0 {
                    nanos += d * scale
                    scale /= 10
                }
                parsedDigits += 1
                index += 1
            }
            guard parsedDigits > 0 else { return nil }
        }

        guard index < count else { return nil }
        let tzOffsetSeconds: Int
        let tzByte = bytes[index]
        if tzByte == 90 || tzByte == 122 { // 'Z' / 'z'
            guard index + 1 == count else { return nil }
            tzOffsetSeconds = 0
        } else if tzByte == 43 || tzByte == 45 { // '+' / '-'
            let sign = tzByte == 43 ? 1 : -1
            index += 1
            guard index + 2 <= count, let tzHour = parse2(index), (0...23).contains(tzHour) else {
                return nil
            }
            index += 2
            if index < count && bytes[index] == 58 { // ':'
                index += 1
            }
            guard index + 2 == count, let tzMin = parse2(index), (0...59).contains(tzMin) else {
                return nil
            }
            tzOffsetSeconds = sign * (tzHour * 3600 + tzMin * 60)
        } else {
            return nil
        }

        // Howard Hinnant's civil-to-days algorithm (days since 1970-01-01).
        let adjustedYear = month <= 2 ? year - 1 : year
        let era = (adjustedYear >= 0 ? adjustedYear : adjustedYear - 399) / 400
        let yoe = adjustedYear - era * 400
        let mAdj = month + (month > 2 ? -3 : 9)
        let doy = (153 * mAdj + 2) / 5 + day - 1
        let doe = yoe * 365 + yoe / 4 - yoe / 100 + doy
        let days = era * 146_097 + doe - 719_468

        let wholeSeconds = Int64(days) * 86_400
            + Int64(hour * 3600 + minute * 60 + second - tzOffsetSeconds)
        return Date(timeIntervalSince1970: Double(wholeSeconds) + Double(nanos) / 1_000_000_000.0)
    }

    /// Keeps the first three fractional digits, which the ISO parser accepts even
    /// though .NET emits up to seven.
    private static func truncateFraction(_ value: String) -> String? {
        guard let dot = value.firstIndex(of: ".") else {
            return nil
        }

        var end = value.index(after: dot)
        var digits = 0
        while end < value.endIndex, value[end].isNumber {
            digits += 1
            end = value.index(after: end)
        }

        guard digits > 3 else {
            return nil
        }

        let keepEnd = value.index(dot, offsetBy: 4)
        return String(value[value.startIndex..<keepEnd]) + String(value[end...])
    }
}
