import Foundation
import UIKit

/// Stable identity per install, shared with the presence client id, plus the
/// human label the signed-in devices list shows.
enum JestyClientIdentity {
    static let id: String = {
        let key = "jesty-client-id"
        if let existing = UserDefaults.standard.string(forKey: key) {
            return existing
        }
        let generated = UUID().uuidString
        UserDefaults.standard.set(generated, forKey: key)
        return generated
    }()

    static var deviceName: String {
        let name = UIDevice.current.name.trimmingCharacters(in: .whitespacesAndNewlines)
        return name.isEmpty ? "iPhone" : name
    }
}

/// Requests fail fast so a server that is down falls back to the downloaded
/// library in seconds instead of waiting half a minute.
private let defaultRequestTimeout: TimeInterval = 8
/// Uploads and library rescans can legitimately take a while.
private let longRequestTimeout: TimeInterval = 120
/// Radio DJ scripts can take 10–30 seconds on CPU text-to-speech.
private let radioDJRequestTimeout: TimeInterval = 60

enum APIError: LocalizedError {
    case http(status: Int, message: String?)
    /// A connection-level failure (DNS, TLS, timeout) with a message written for
    /// the person holding the phone rather than the raw `NSURLError` code.
    /// `offline` is true for codes that mean the device cannot reach the server
    /// (including a timeout), so the library falls back to its downloaded copy.
    case transport(String, offline: Bool)
    case encoding

    var errorDescription: String? {
        switch self {
        case .transport(let message, _):
            return message
        case .http(let status, let message):
            if let message, !message.isEmpty {
                return message
            }
            switch status {
            case 401:
                return "Your session has expired. Sign in again."
            case 403:
                return "Your account is not allowed to do that."
            case 404:
                return "The requested item could not be found on the server."
            case 409:
                return "That change conflicts with the current server state. Refresh and try again."
            case 429:
                return "Too many attempts. Wait a minute and try again."
            case 500...599:
                return "The server ran into a problem (\(status)). Try again in a moment."
            default:
                return "The server returned an error (\(status))."
            }
        case .encoding:
            return "Could not read the server response."
        }
    }
}

struct JestyAPI {
    let baseURL: URL

    /// Dedicated session tuned for Jesty's parallel startup & artwork bursts,
    /// kept separate from `URLSession.shared` so third-party calls never contend.
    private static let session: URLSession = {
        let configuration = URLSessionConfiguration.default
        configuration.waitsForConnectivity = false
        configuration.httpMaximumConnectionsPerHost = 12
        configuration.timeoutIntervalForRequest = defaultRequestTimeout
        return URLSession(configuration: configuration)
    }()

    func login(username: String, password: String) async throws -> AuthTokens {
        let body: [String: String] = [
            "username": username,
            "password": password,
            "clientId": JestyClientIdentity.id,
            "deviceName": JestyClientIdentity.deviceName,
        ]
        let data = try JSONEncoder().encode(body)
        let response = try await send("/api/auth/login", method: "POST", body: data)
        return try JestyJSON.decoder.decode(AuthTokens.self, from: response)
    }

    func register(
        username: String,
        email: String,
        password: String,
        inviteCode: String
    ) async throws -> AuthTokens {
        var body: [String: String] = [
            "username": username,
            "email": email,
            "password": password,
            "clientId": JestyClientIdentity.id,
            "deviceName": JestyClientIdentity.deviceName,
        ]
        let code = inviteCode.trimmingCharacters(in: .whitespacesAndNewlines)
        if !code.isEmpty {
            body["inviteCode"] = code
        }
        let data = try JSONEncoder().encode(body)
        let response = try await send("/api/auth/register", method: "POST", body: data)
        return try JestyJSON.decoder.decode(AuthTokens.self, from: response)
    }

    func registrationStatus() async throws -> RegistrationStatus {
        let data = try await send("/api/auth/registration")
        return try JestyJSON.decoder.decode(RegistrationStatus.self, from: data)
    }

    /// True when this base URL answers as a live Jesty server, so a typo like
    /// "aaa" is rejected before it is added to the saved server list.
    func health() async -> Bool {
        guard let url = URL(string: "/health", relativeTo: baseURL)?.absoluteURL else {
            return false
        }
        var request = URLRequest(url: url)
        request.timeoutInterval = 5
        request.setValue("application/json", forHTTPHeaderField: "Accept")
        do {
            let (data, response) = try await Self.session.data(for: request)
            guard let http = response as? HTTPURLResponse,
                  (200..<300).contains(http.statusCode) else {
                return false
            }
            struct Health: Decodable { let status: String? }
            return (try? JSONDecoder().decode(Health.self, from: data))?.status == "ok"
        } catch {
            return false
        }
    }

    func serverUpdate(token: String) async throws -> ServerUpdateStatus {
        let data = try await send("/api/server/update", token: token)
        return try JestyJSON.decoder.decode(ServerUpdateStatus.self, from: data)
    }

    func serverUpdateState(token: String) async throws -> ServerUpdateState {
        let data = try await send("/api/server/update/state", token: token)
        return try JestyJSON.decoder.decode(ServerUpdateState.self, from: data)
    }

    func startServerUpdate(token: String) async throws -> String {
        struct Response: Codable { let message: String? }
        let data = try await send("/api/server/update", method: "POST", token: token)
        let response = try? JestyJSON.decoder.decode(Response.self, from: data)
        return response?.message ?? "Updating the server. It restarts on its own when ready."
    }

    func refresh(_ refreshToken: String) async throws -> AuthTokens {
        let body = try JSONEncoder().encode([
            "refreshToken": refreshToken,
            "clientId": JestyClientIdentity.id,
            "deviceName": JestyClientIdentity.deviceName,
        ])
        let data = try await send("/api/auth/refresh", method: "POST", body: body)
        return try JestyJSON.decoder.decode(AuthTokens.self, from: data)
    }

    func sessions(token: String) async throws -> [AccountSession] {
        let data = try await send("/api/auth/sessions", token: token)
        return try JestyJSON.decoder.decode([AccountSession].self, from: data)
    }

    func revokeSession(id: UUID, token: String) async throws {
        _ = try await send("/api/auth/sessions/\(id.uuidString)", method: "DELETE", token: token)
    }

    func scrobbling(token: String) async throws -> ScrobblingSettings {
        let data = try await send("/api/account/scrobbling", token: token)
        return try JestyJSON.decoder.decode(ScrobblingSettings.self, from: data)
    }

    func updateScrobbling(
        listenBrainzToken: String?,
        token: String
    ) async throws -> ScrobblingSettings {
        let body = try JSONEncoder().encode(UpdateScrobblingBody(listenBrainzToken: listenBrainzToken))
        let data = try await send(
            "/api/account/scrobbling",
            method: "PUT",
            token: token,
            body: body
        )
        return try JestyJSON.decoder.decode(ScrobblingSettings.self, from: data)
    }

    /// Revokes the refresh token server-side so it cannot be replayed after sign-out.
    func logout(refreshToken: String) async throws {
        let body = try JSONEncoder().encode(["refreshToken": refreshToken])
        _ = try await send("/api/auth/logout", method: "POST", body: body)
    }

    func songs(token: String) async throws -> [Song] {
        let data = try await send("/api/songs", token: token)
        return try JestyJSON.decoder.decode([Song].self, from: data)
    }

    func song(id: UUID, token: String) async throws -> Song {
        let data = try await send("/api/songs/\(id.uuidString)", token: token)
        return try JestyJSON.decoder.decode(Song.self, from: data)
    }

    func libraryMeta(token: String, mode: String? = nil) async throws -> LibraryMeta {
        var path = "/api/library/meta"
        if let mode, mode == "paged" || mode == "full" {
            path += "?mode=\(mode)"
        }
        let data = try await send(path, token: token)
        return try JestyJSON.decoder.decode(LibraryMeta.self, from: data)
    }

    func songsPage(
        token: String,
        page: Int = 1,
        pageSize: Int = 60,
        query: String? = nil,
        sort: String = "title",
        direction: String = "asc",
        artist: String? = nil,
        album: String? = nil,
        likedOnly: Bool = false
    ) async throws -> PagedSongs {
        var items = [
            URLQueryItem(name: "page", value: String(page)),
            URLQueryItem(name: "pageSize", value: String(pageSize)),
            URLQueryItem(name: "sort", value: sort),
            URLQueryItem(name: "direction", value: direction),
        ]
        if let query {
            let trimmed = query.trimmingCharacters(in: .whitespacesAndNewlines)
            if !trimmed.isEmpty {
                items.append(URLQueryItem(name: "q", value: trimmed))
            }
        }
        if let artist, !artist.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            items.append(URLQueryItem(name: "artist", value: artist.trimmingCharacters(in: .whitespacesAndNewlines)))
        }
        if let album, !album.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            items.append(URLQueryItem(name: "album", value: album.trimmingCharacters(in: .whitespacesAndNewlines)))
        }
        var components = URLComponents()
        components.path = likedOnly ? "/api/songs/liked" : "/api/songs"
        components.queryItems = items
        let data = try await send(components.string ?? "/api/songs", token: token)
        return try JestyJSON.decoder.decode(PagedSongs.self, from: data)
    }

    func playlists(token: String) async throws -> [PlaylistSummary] {
        let data = try await send("/api/playlists", token: token)
        return try JestyJSON.decoder.decode([PlaylistSummary].self, from: data)
    }

    func playlist(id: UUID, token: String) async throws -> PlaylistDetails {
        let data = try await send("/api/playlists/\(id.uuidString)", token: token)
        return try JestyJSON.decoder.decode(PlaylistDetails.self, from: data)
    }

    /// The artist's photo and discography as Deezer knows them.
    func artist(name: String, token: String) async throws -> ArtistProfile {
        var components = URLComponents()
        components.path = "/api/artists"
        components.queryItems = [URLQueryItem(name: "name", value: name)]
        let data = try await send(components.string ?? "/api/artists", token: token)
        return try JestyJSON.decoder.decode(ArtistProfile.self, from: data)
    }

    func copyPlaylist(
        ownerUserId: UUID,
        playlistId: UUID,
        token: String
    ) async throws -> PlaylistSummary {
        let data = try await send(
            "/api/users/\(ownerUserId.uuidString)/playlists/\(playlistId.uuidString)/copy",
            method: "POST",
            token: token,
            body: Data("{}".utf8)
        )
        return try JestyJSON.decoder.decode(PlaylistSummary.self, from: data)
    }

    // MARK: Playlists shared by a synced server

    func sharedPlaylists(token: String) async throws -> [SharedPlaylistInfo] {
        let data = try await send("/api/sync/shared-playlists", token: token)
        return try JestyJSON.decoder.decode([SharedPlaylistInfo].self, from: data)
    }

    func sharedPlaylist(id: UUID, token: String) async throws -> SharedPlaylistDetails {
        let data = try await send("/api/sync/shared-playlists/\(id.uuidString)", token: token)
        return try JestyJSON.decoder.decode(SharedPlaylistDetails.self, from: data)
    }

    func importSharedPlaylist(id: UUID, token: String) async throws -> SharedPlaylistImportResult {
        let data = try await send(
            "/api/sync/shared-playlists/\(id.uuidString)/import",
            method: "POST",
            token: token,
            body: Data("{}".utf8)
        )
        return try JestyJSON.decoder.decode(SharedPlaylistImportResult.self, from: data)
    }

    func dismissSharedPlaylist(id: UUID, token: String) async throws {
        _ = try await send(
            "/api/sync/shared-playlists/\(id.uuidString)/dismiss",
            method: "POST",
            token: token,
            body: Data("{}".utf8)
        )
    }

    func restoreSharedPlaylist(id: UUID, token: String) async throws {
        _ = try await send(
            "/api/sync/shared-playlists/\(id.uuidString)/dismiss",
            method: "DELETE",
            token: token
        )
    }

    func playbackTicket(songId: UUID, token: String) async throws -> PlaybackTicket {
        let data = try await send(
            "/api/songs/\(songId.uuidString)/playback",
            method: "POST",
            token: token
        )
        return try JestyJSON.decoder.decode(PlaybackTicket.self, from: data)
    }

    func recordPlay(
        songId: UUID,
        sessionId: UUID,
        recommendationReason: String? = nil,
        token: String
    ) async throws {
        struct Start: Encodable {
            let sessionId: UUID
            let device: String
            let recommendationReason: String?
        }
        let body = try JSONEncoder().encode(Start(
            sessionId: sessionId,
            device: "ios",
            recommendationReason: recommendationReason
        ))
        _ = try await send(
            "/api/songs/\(songId.uuidString)/played",
            method: "POST",
            token: token,
            body: body
        )
    }

    /// Ends the play the server opened for this song with the seconds actually heard.
    func recordListened(
        songId: UUID,
        sessionId: UUID,
        listenedSeconds: Int,
        completed: Bool,
        skipped: Bool,
        token: String
    ) async throws {
        struct Outcome: Encodable {
            let sessionId: UUID
            let listenedSeconds: Int
            let completed: Bool
            let skipped: Bool
        }
        let body = try JSONEncoder().encode(Outcome(
            sessionId: sessionId,
            listenedSeconds: max(0, listenedSeconds),
            completed: completed,
            skipped: skipped
        ))
        _ = try await send(
            "/api/songs/\(songId.uuidString)/listened",
            method: "POST",
            token: token,
            body: body
        )
    }

    func sendPresence(
        songId: UUID?,
        isPlaying: Bool,
        clientId: String,
        radioName: String? = nil,
        radioDetail: String? = nil,
        deviceName: String? = nil,
        token: String
    ) async throws -> Bool {
        let body = try JSONEncoder().encode(
            PresenceRequest(
                songId: songId,
                isPlaying: isPlaying,
                clientId: clientId,
                radioName: radioName,
                radioDetail: radioDetail,
                deviceName: deviceName
            )
        )
        let data = try await send("/api/presence", method: "POST", token: token, body: body)
        return (try? JestyJSON.decoder.decode(PresenceAck.self, from: data))?.shouldPause ?? false
    }

    func cover(songId: UUID, token: String) async throws -> Data {
        try await send("/api/songs/\(songId.uuidString)/cover", token: token)
    }

    func playlistCover(playlistId: UUID, token: String, revision: Int? = nil) async throws -> Data {
        var path = "/api/playlists/\(playlistId.uuidString)/cover"
        if let revision {
            path += "?v=\(revision)"
        }
        return try await send(path, token: token)
    }

    func activity(token: String) async throws -> [ActivityUser] {
        let data = try await send("/api/server/activity", token: token)
        return try JestyJSON.decoder.decode([ActivityUser].self, from: data)
    }

    // MARK: - Direct messages

    func messageThreads(token: String) async throws -> [MessageThread] {
        let data = try await send("/api/messages/threads", token: token)
        return try JestyJSON.decoder.decode([MessageThread].self, from: data)
    }

    func conversation(withUserId: UUID, token: String) async throws -> [ChatMessage] {
        var components = URLComponents()
        components.path = "/api/messages"
        components.queryItems = [URLQueryItem(name: "withUserId", value: withUserId.uuidString)]
        let data = try await send(components.string ?? "/api/messages", token: token)
        return try JestyJSON.decoder.decode([ChatMessage].self, from: data)
    }

    func sendMessage(_ payload: SendMessagePayload, token: String) async throws -> ChatMessage {
        let body = try JSONEncoder().encode(payload)
        let data = try await send("/api/messages", method: "POST", token: token, body: body)
        return try JestyJSON.decoder.decode(ChatMessage.self, from: data)
    }

    func markMessagesRead(withUserId: UUID, token: String) async throws {
        struct Body: Encodable { let withUserId: UUID }
        let body = try JSONEncoder().encode(Body(withUserId: withUserId))
        _ = try await send("/api/messages/read", method: "POST", token: token, body: body)
    }

    func unreadMessageCount(token: String) async throws -> Int {
        struct Response: Codable { let count: Int }
        let data = try await send("/api/messages/unread", token: token)
        return try JestyJSON.decoder.decode(Response.self, from: data).count
    }

    func messagePlaylist(messageId: UUID, token: String) async throws -> PlaylistDetails {
        let data = try await send("/api/messages/\(messageId.uuidString)/playlist", token: token)
        return try JestyJSON.decoder.decode(PlaylistDetails.self, from: data)
    }

    func copyMessagePlaylist(messageId: UUID, token: String) async throws -> PlaylistSummary {
        let data = try await send(
            "/api/messages/\(messageId.uuidString)/playlist/copy",
            method: "POST",
            token: token,
            body: Data("{}".utf8)
        )
        return try JestyJSON.decoder.decode(PlaylistSummary.self, from: data)
    }

    func radioStations(
        query: String?,
        country: String?,
        tag: String?,
        limit: Int = 48,
        token: String
    ) async throws -> [RadioStation] {
        var components = URLComponents()
        components.path = "/api/radio/search"
        var items = [URLQueryItem(name: "limit", value: String(limit))]
        let trimmed = query?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        if !trimmed.isEmpty {
            items.append(URLQueryItem(name: "q", value: trimmed))
        }
        if let country, !country.isEmpty {
            items.append(URLQueryItem(name: "country", value: country))
        }
        if let tag, !tag.isEmpty {
            items.append(URLQueryItem(name: "tag", value: tag))
        }
        components.queryItems = items
        let path = components.string ?? "/api/radio/search"
        let data = try await send(path, token: token)
        return try JestyJSON.decoder.decode([RadioStation].self, from: data)
    }

    func radioCountries(token: String) async throws -> [RadioCountry] {
        let data = try await send("/api/radio/countries", token: token)
        return try JestyJSON.decoder.decode([RadioCountry].self, from: data)
    }

    // MARK: - Radio DJ

    func radioDjStatus(token: String) async throws -> RadioDJStatus {
        let data = try await send("/api/radio-dj/status", token: token)
        return try JestyJSON.decoder.decode(RadioDJStatus.self, from: data)
    }

    func radioDjIntro(
        nextSongId: UUID,
        previousSongId: UUID? = nil,
        localHour: Int? = nil,
        token: String
    ) async throws -> RadioDJIntro {
        struct Body: Encodable {
            let nextSongId: UUID
            let previousSongId: UUID?
            let localHour: Int?
        }
        let body = try JSONEncoder().encode(Body(
            nextSongId: nextSongId,
            previousSongId: previousSongId,
            localHour: localHour
        ))
        let data = try await send(
            "/api/radio-dj/intro",
            method: "POST",
            token: token,
            body: body,
            timeout: radioDJRequestTimeout
        )
        return try JestyJSON.decoder.decode(RadioDJIntro.self, from: data)
    }

    func radioDjPreview(localHour: Int? = nil, token: String) async throws -> RadioDJIntro {
        struct Body: Encodable {
            let localHour: Int?
        }
        let body = try JSONEncoder().encode(Body(localHour: localHour))
        let data = try await send(
            "/api/radio-dj/preview",
            method: "POST",
            token: token,
            body: body,
            timeout: radioDJRequestTimeout
        )
        return try JestyJSON.decoder.decode(RadioDJIntro.self, from: data)
    }

    func radioDjClipData(audioUrl: String, token: String) async throws -> Data {
        try await send(audioUrl, token: token, timeout: radioDJRequestTimeout)
    }

    func avatar(userId: UUID, token: String) async throws -> Data {
        try await send("/api/account/avatar/\(userId.uuidString)", token: token)
    }

    func profile(userId: UUID, token: String) async throws -> PublicUserProfile {
        let data = try await send("/api/users/\(userId.uuidString)/profile", token: token)
        return try JestyJSON.decoder.decode(PublicUserProfile.self, from: data)
    }

    func searchUsers(query: String, token: String) async throws -> [UserSearchResult] {
        var components = URLComponents(string: "/api/users/search")!
        components.queryItems = [URLQueryItem(name: "q", value: query)]
        let path = components.string ?? "/api/users/search"
        let data = try await send(path, token: token)
        return try JestyJSON.decoder.decode([UserSearchResult].self, from: data)
    }

    func searchArtists(query: String, limit: Int = 8, token: String) async throws -> [ArtistSearchResult] {
        var components = URLComponents(string: "/api/artists/search")!
        components.queryItems = [
            URLQueryItem(name: "q", value: query),
            URLQueryItem(name: "limit", value: String(limit)),
        ]
        let path = components.string ?? "/api/artists/search"
        let data = try await send(path, token: token)
        return try JestyJSON.decoder.decode([ArtistSearchResult].self, from: data)
    }

    /// One request for the search bar: relevance-ranked songs plus the top
    /// artists, albums and accounts from the server's in-memory index.
    func searchLibrary(
        query: String,
        limit: Int? = nil,
        likedOnly: Bool = false,
        token: String
    ) async throws -> UnifiedSearchResponse {
        var items = [URLQueryItem(name: "q", value: query)]
        if let limit {
            items.append(URLQueryItem(name: "limit", value: String(limit)))
        }
        if likedOnly {
            items.append(URLQueryItem(name: "liked", value: "true"))
        }
        var components = URLComponents()
        components.path = "/api/search"
        components.queryItems = items
        let data = try await send(components.string ?? "/api/search", token: token)
        return try JestyJSON.decoder.decode(UnifiedSearchResponse.self, from: data)
    }

    func home(token: String, filters: HomeFilters = HomeFilters(), refresh: String? = nil) async throws -> HomeData {
        var query: [String] = []
        if filters.preset != .forYou {
            query.append("preset=\(filters.preset.rawValue)")
        }
        if abs(filters.familiarity - 0.5) > 0.001 {
            query.append("familiarity=\(String(format: "%.2f", filters.familiarity))")
        }
        if filters.hideRecent {
            query.append("hideRecent=true")
        }
        if filters.likedArtistsOnly {
            query.append("likedArtistsOnly=true")
        }
        if let genre = filters.genre?.trimmingCharacters(in: .whitespacesAndNewlines),
           !genre.isEmpty,
           let encoded = genre.addingPercentEncoding(
               withAllowedCharacters: .urlQueryAllowed.subtracting(CharacterSet(charactersIn: "&="))
           ) {
            query.append("genre=\(encoded)")
        }
        if let origin = filters.origin?.trimmingCharacters(in: .whitespacesAndNewlines),
           !origin.isEmpty,
           let encoded = origin.addingPercentEncoding(
               withAllowedCharacters: .urlQueryAllowed.subtracting(CharacterSet(charactersIn: "&="))
           ) {
            query.append("origin=\(encoded)")
        }
        if let yearFrom = filters.yearFrom {
            query.append("yearFrom=\(yearFrom)")
        }
        if let yearTo = filters.yearTo {
            query.append("yearTo=\(yearTo)")
        }
        if let energy = filters.energy {
            query.append("energy=\(String(format: "%.2f", energy))")
        }
        if let valence = filters.valence {
            query.append("valence=\(String(format: "%.2f", valence))")
        }
        // Re-rolling the shelf now instead of waiting for the three-hour window.
        if let refresh, !refresh.isEmpty {
            query.append("refresh=\(refresh)")
        }
        let path = "/api/home" + (query.isEmpty ? "" : "?" + query.joined(separator: "&"))
        let data = try await send(path, token: token)
        return try JestyJSON.decoder.decode(HomeData.self, from: data)
    }

    func sendRecommendationFeedback(
        songId: UUID,
        kind: RecommendationFeedbackKind,
        token: String
    ) async throws {
        let body = try JSONEncoder().encode(
            RecommendationFeedbackRequest(songId: songId, kind: kind.rawValue)
        )
        _ = try await send(
            "/api/recommendations/feedback",
            method: "POST",
            token: token,
            body: body
        )
    }

    /// Artists this listener asked to keep out of Home and the radio.
    func blockedArtists(token: String) async throws -> [String] {
        let data = try await send("/api/recommendations/blocked-artists", token: token)
        return try JestyJSON.decoder.decode([String].self, from: data)
    }

    func blockArtist(_ artist: String, token: String) async throws {
        let body = try JSONEncoder().encode(["artist": artist])
        _ = try await send(
            "/api/recommendations/blocked-artists",
            method: "POST",
            token: token,
            body: body
        )
    }

    func unblockArtist(_ artist: String, token: String) async throws {
        var components = URLComponents()
        components.path = "/api/recommendations/blocked-artists"
        components.queryItems = [URLQueryItem(name: "artist", value: artist)]
        _ = try await send(
            components.string ?? "/api/recommendations/blocked-artists",
            method: "DELETE",
            token: token
        )
    }

    /// Tracks to keep playback going with once a queue runs out. `exclude`
    /// should carry everything already queued so the radio keeps moving;
    /// `seedSongId` is the track the queue started from, and `filters` are the
    /// Home controls, applied to the radio too.
    func recommendations(
        exclude: [UUID],
        count: Int,
        seedSongId: UUID? = nil,
        filters: RadioRecommendationFilters? = nil,
        stationStartedAt: Date? = nil,
        token: String
    ) async throws -> [Recommendation] {
        // A local encoder with ISO dates: the shared JestyJSON encoder is not
        // documented as thread-safe, and radio fills can run concurrently.
        let encoder = JSONEncoder()
        encoder.dateEncodingStrategy = .iso8601
        let body = try encoder.encode(
            RadioRecommendationRequest(
                exclude: exclude,
                count: count,
                seedSongId: seedSongId,
                filters: filters,
                stationStartedAt: stationStartedAt
            )
        )
        let data = try await send(
            "/api/recommendations",
            method: "POST",
            token: token,
            body: body
        )
        return try JestyJSON.decoder.decode([Recommendation].self, from: data)
    }

    /// Tracks whose measured sound is closest to one song, from the whole
    /// library. The server ranks by content only, so familiar and unfamiliar
    /// tracks compete the same way.
    func similarSongs(
        songId: UUID,
        count: Int = 20,
        token: String,
        exclude: [UUID] = []
    ) async throws -> [Recommendation] {
        var path = "/api/songs/\(songId)/similar?count=\(count)"
        if !exclude.isEmpty {
            let ids = exclude.prefix(200).map(\.uuidString).joined(separator: ",")
            path += "&exclude=\(ids)"
        }
        let data = try await send(path, token: token)
        return try JestyJSON.decoder.decode([Recommendation].self, from: data)
    }

    /// New albums by the artists on this listener's history. The server checks
    /// Deezer once a day, so this is a cache read.
    func releaseNotifications(token: String) async throws -> [ReleaseNotification] {
        let data = try await send("/api/notifications/releases", token: token)
        return try JestyJSON.decoder.decode([ReleaseNotification].self, from: data)
    }

    /// The shared "seen" marker behind the bell, so opening it on another device
    /// clears this phone's badge too.
    func releaseSeen(token: String) async throws -> ReleaseSeenState {
        let data = try await send("/api/notifications/releases/seen", token: token)
        return try JestyJSON.decoder.decode(ReleaseSeenState.self, from: data)
    }

    /// Marks the bell as opened on the server, for every device.
    func markReleasesSeen(date: String, token: String) async throws -> ReleaseSeenState {
        let body = try JSONEncoder().encode(["date": date])
        let data = try await send(
            "/api/notifications/releases/seen",
            method: "POST",
            token: token,
            body: body
        )
        return try JestyJSON.decoder.decode(ReleaseSeenState.self, from: data)
    }

    /// Hands this phone's APNs token to the server so it can push new releases.
    func registerPushDevice(
        deviceToken: String,
        platform: String = "ios",
        token: String
    ) async throws {
        struct Body: Encodable {
            let token: String
            let platform: String
        }
        let body = try JSONEncoder().encode(Body(token: deviceToken, platform: platform))
        _ = try await send(
            "/api/notifications/devices",
            method: "POST",
            token: token,
            body: body
        )
    }

    func unregisterPushDevice(deviceToken: String, token: String) async throws {
        _ = try await send(
            "/api/notifications/devices/\(deviceToken)",
            method: "DELETE",
            token: token
        )
    }

    func scanLibrary(token: String) async throws -> ScanResult {
        let data = try await send(
            "/api/songs/scan",
            method: "POST",
            token: token,
            timeout: longRequestTimeout
        )
        return try JestyJSON.decoder.decode(ScanResult.self, from: data)
    }

    func audioAnalysis(token: String) async throws -> AudioAnalysisStatus? {
        let data = try await send("/api/library/analysis", token: token)
        if data.isEmpty || String(data: data, encoding: .utf8) == "null" {
            return nil
        }
        return try JestyJSON.decoder.decode(AudioAnalysisStatus.self, from: data)
    }

    func startAudioAnalysis(token: String) async throws -> AudioAnalysisStatus {
        let data = try await send(
            "/api/library/analysis",
            method: "POST",
            token: token
        )
        return try JestyJSON.decoder.decode(AudioAnalysisStatus.self, from: data)
    }

    func genreLookup(token: String) async throws -> GenreLookupStatus? {
        let data = try await send("/api/library/genres", token: token)
        if data.isEmpty || String(data: data, encoding: .utf8) == "null" {
            return nil
        }
        return try JestyJSON.decoder.decode(GenreLookupStatus.self, from: data)
    }

    func startGenreLookup(token: String) async throws -> GenreLookupStatus {
        let data = try await send(
            "/api/library/genres",
            method: "POST",
            token: token
        )
        return try JestyJSON.decoder.decode(GenreLookupStatus.self, from: data)
    }

    func importSongs(_ files: [ImportedAudioFile], token: String) async throws -> ScanResult {
        let boundary = "JestyBoundary-\(UUID().uuidString)"
        var body = Data()
        for file in files {
            let safeName = file.name
                .replacingOccurrences(of: "\"", with: "")
                .replacingOccurrences(of: "\r", with: "")
                .replacingOccurrences(of: "\n", with: "")
            body.append("--\(boundary)\r\n")
            body.append("Content-Disposition: form-data; name=\"files\"; filename=\"\(safeName)\"\r\n")
            body.append("Content-Type: \(file.contentType)\r\n\r\n")
            body.append(file.data)
            body.append("\r\n")
        }
        body.append("--\(boundary)--\r\n")
        let data = try await send(
            "/api/songs/import",
            method: "POST",
            token: token,
            body: body,
            contentType: "multipart/form-data; boundary=\(boundary)",
            timeout: longRequestTimeout
        )
        return try JestyJSON.decoder.decode(ScanResult.self, from: data)
    }

    func accountProfile(token: String) async throws -> AccountProfile {
        let data = try await send("/api/account/profile", token: token)
        return try JestyJSON.decoder.decode(AccountProfile.self, from: data)
    }

    func deleteAccount(token: String) async throws {
        _ = try await send("/api/account", method: "DELETE", token: token)
    }

    /// Changes the account password. The server signs every other session out
    /// and returns the fresh tokens for this device.
    func changeAccountPassword(
        currentPassword: String,
        newPassword: String,
        token: String
    ) async throws -> AuthTokens {
        let body = try JSONEncoder().encode([
            "currentPassword": currentPassword,
            "newPassword": newPassword,
            "clientId": JestyClientIdentity.id,
            "deviceName": JestyClientIdentity.deviceName,
        ])
        let data = try await send(
            "/api/account/profile/password",
            method: "PUT",
            token: token,
            body: body
        )
        return try JestyJSON.decoder.decode(AuthTokens.self, from: data)
    }

    func updateAvatar(image: Data, token: String) async throws {
        _ = try await sendMultipart(
            "/api/account/avatar",
            method: "PUT",
            token: token,
            fileName: "avatar.jpg",
            contentType: "image/jpeg",
            data: image
        )
    }

    func deleteAvatar(token: String) async throws {
        _ = try await send("/api/account/avatar", method: "DELETE", token: token)
    }

    func createPlaylist(name: String, token: String) async throws -> PlaylistSummary {
        let body = try JSONEncoder().encode(["name": name])
        let data = try await send("/api/playlists", method: "POST", token: token, body: body)
        return try JestyJSON.decoder.decode(PlaylistSummary.self, from: data)
    }

    func setPlaylistVisibility(
        playlistId: UUID,
        isPublic: Bool,
        token: String
    ) async throws {
        let body = try JSONEncoder().encode(["isPublic": isPublic])
        _ = try await send(
            "/api/playlists/\(playlistId.uuidString)/visibility",
            method: "PUT",
            token: token,
            body: body
        )
    }

    func leavePlaylist(playlistId: UUID, token: String) async throws {
        _ = try await send(
            "/api/playlists/\(playlistId.uuidString)/membership",
            method: "DELETE",
            token: token
        )
    }

    func updatePlaylistCover(playlistId: UUID, image: Data, token: String) async throws {
        _ = try await sendMultipart(
            "/api/playlists/\(playlistId.uuidString)/cover",
            method: "PUT",
            token: token,
            fileName: "cover.jpg",
            contentType: "image/jpeg",
            data: image
        )
    }

    func deletePlaylistCover(playlistId: UUID, token: String) async throws {
        _ = try await send(
            "/api/playlists/\(playlistId.uuidString)/cover",
            method: "DELETE",
            token: token
        )
    }

    func invites(token: String) async throws -> [Invite] {
        let data = try await send("/api/invites", token: token)
        return try JestyJSON.decoder.decode([Invite].self, from: data)
    }

    func createInvite(
        note: String?,
        expiresInDays: Int?,
        maxUses: Int?,
        token: String
    ) async throws -> Invite {
        let body = try JSONEncoder().encode(
            CreateInviteRequest(note: note, expiresInDays: expiresInDays, maxUses: maxUses)
        )
        let data = try await send("/api/invites", method: "POST", token: token, body: body)
        return try JestyJSON.decoder.decode(Invite.self, from: data)
    }

    func revokeInvite(id: UUID, token: String) async throws {
        _ = try await send("/api/invites/\(id.uuidString)", method: "DELETE", token: token)
    }

    /// Admin-only account list and password reset for a forgotten password.
    func adminUsers(token: String) async throws -> [AdminUserSummary] {
        let data = try await send("/api/admin/users", token: token)
        return try JestyJSON.decoder.decode([AdminUserSummary].self, from: data)
    }

    func resetUserPassword(userId: UUID, token: String) async throws -> AdminPasswordReset {
        let data = try await send(
            "/api/admin/users/\(userId.uuidString)/reset-password",
            method: "POST",
            token: token
        )
        return try JestyJSON.decoder.decode(AdminPasswordReset.self, from: data)
    }

    func serverSettings(token: String) async throws -> ServerSettings {
        let data = try await send("/api/server/settings", token: token)
        return try JestyJSON.decoder.decode(ServerSettings.self, from: data)
    }

    /// The address and reusable invite a phone needs to pair with this server.
    func serverConnectInfo(token: String) async throws -> ServerConnectInfo {
        let data = try await send("/api/server/connect", token: token)
        return try JestyJSON.decoder.decode(ServerConnectInfo.self, from: data)
    }

    /// The pairing QR as a PNG, drawn by the server so the address and invite
    /// match the web admin panel exactly.
    func serverConnectQr(token: String) async throws -> Data {
        try await send("/api/server/connect/qr.png", token: token)
    }

    func libraryLocation(token: String) async throws -> LibraryLocation {
        let data = try await send("/api/server/library-location", token: token)
        return try JestyJSON.decoder.decode(LibraryLocation.self, from: data)
    }

    func updateLibraryLocation(path: String, token: String) async throws -> LibraryLocation {
        let body = try JSONEncoder().encode(["path": path])
        let data = try await send(
            "/api/server/library-location",
            method: "PUT",
            token: token,
            body: body
        )
        return try JestyJSON.decoder.decode(LibraryLocation.self, from: data)
    }

    // MARK: - Listening parties

    func currentParty(token: String) async throws -> PartyState? {
        let data = try await send("/api/parties/current", token: token)
        return try JestyJSON.decoder.decode(PartyState?.self, from: data)
    }

    func createParty(clientId: String, token: String) async throws -> PartyState {
        let data = try await send(
            "/api/parties",
            method: "POST",
            token: token,
            headers: ["X-Jesty-Party-Client": clientId]
        )
        return try JestyJSON.decoder.decode(PartyState.self, from: data)
    }

    func joinParty(code: String, token: String) async throws -> PartyState {
        let body = try JSONEncoder().encode(["code": code])
        let data = try await send(
            "/api/parties/join",
            method: "POST",
            token: token,
            body: body
        )
        return try JestyJSON.decoder.decode(PartyState.self, from: data)
    }

    func party(id: UUID, token: String) async throws -> PartyState {
        let data = try await send("/api/parties/\(id.uuidString)", token: token)
        return try JestyJSON.decoder.decode(PartyState.self, from: data)
    }

    func leaveParty(id: UUID, token: String) async throws {
        _ = try await send(
            "/api/parties/\(id.uuidString)",
            method: "DELETE",
            token: token
        )
    }

    func updatePartyPlayback(
        id: UUID,
        update: PartyPlaybackUpdate,
        clientId: String,
        token: String
    ) async throws -> PartyState {
        let body = try JSONEncoder().encode(update)
        let data = try await send(
            "/api/parties/\(id.uuidString)/state",
            method: "PUT",
            token: token,
            body: body,
            headers: ["X-Jesty-Party-Client": clientId]
        )
        return try JestyJSON.decoder.decode(PartyState.self, from: data)
    }

    func setPartyHostOnlyAudio(
        id: UUID,
        enabled: Bool,
        clientId: String,
        token: String
    ) async throws -> PartyState {
        let body = try JSONEncoder().encode(["enabled": enabled])
        let data = try await send(
            "/api/parties/\(id.uuidString)/host-only-audio",
            method: "PUT",
            token: token,
            body: body,
            headers: ["X-Jesty-Party-Client": clientId]
        )
        return try JestyJSON.decoder.decode(PartyState.self, from: data)
    }

    func acknowledgePartyRequest(
        id: UUID,
        requestId: UUID,
        clientId: String,
        token: String
    ) async throws -> PartyState {
        let data = try await send(
            "/api/parties/\(id.uuidString)/requests/\(requestId.uuidString)/ack",
            method: "POST",
            token: token,
            headers: ["X-Jesty-Party-Client": clientId]
        )
        return try JestyJSON.decoder.decode(PartyState.self, from: data)
    }

    func sendPartyCommand(
        id: UUID,
        command: PartyCommandInput,
        token: String
    ) async throws -> PartyState {
        let body = try JSONEncoder().encode(command)
        let data = try await send(
            "/api/parties/\(id.uuidString)/commands",
            method: "POST",
            token: token,
            body: body
        )
        return try JestyJSON.decoder.decode(PartyState.self, from: data)
    }

    func acknowledgePartyCommand(
        id: UUID,
        commandId: UUID,
        clientId: String,
        token: String
    ) async throws -> PartyState {
        let data = try await send(
            "/api/parties/\(id.uuidString)/commands/\(commandId.uuidString)/ack",
            method: "POST",
            token: token,
            headers: ["X-Jesty-Party-Client": clientId]
        )
        return try JestyJSON.decoder.decode(PartyState.self, from: data)
    }

    func updateServerSettings(requireInvite: Bool, token: String) async throws -> ServerSettings {
        let body = try JSONEncoder().encode(["requireInvite": requireInvite])
        let data = try await send("/api/server/settings", method: "PUT", token: token, body: body)
        return try JestyJSON.decoder.decode(ServerSettings.self, from: data)
    }

    func playlistMembers(playlistId: UUID, token: String) async throws -> [PlaylistMemberInfo] {
        let data = try await send("/api/playlists/\(playlistId.uuidString)/members", token: token)
        return try JestyJSON.decoder.decode([PlaylistMemberInfo].self, from: data)
    }

    func addPlaylistMember(
        playlistId: UUID,
        username: String,
        token: String
    ) async throws {
        let body = try JSONEncoder().encode(["username": username])
        _ = try await send(
            "/api/playlists/\(playlistId.uuidString)/members",
            method: "POST",
            token: token,
            body: body
        )
    }

    func removePlaylistMember(
        playlistId: UUID,
        memberId: UUID,
        token: String
    ) async throws {
        _ = try await send(
            "/api/playlists/\(playlistId.uuidString)/members/\(memberId.uuidString)",
            method: "DELETE",
            token: token
        )
    }

    func likedSongs(token: String) async throws -> [Song] {
        let data = try await send("/api/songs/liked", token: token)
        return try JestyJSON.decoder.decode([Song].self, from: data)
    }

    func like(songId: UUID, token: String) async throws {
        _ = try await send("/api/songs/\(songId.uuidString)/like", method: "PUT", token: token)
    }

    func unlike(songId: UUID, token: String) async throws {
        _ = try await send("/api/songs/\(songId.uuidString)/like", method: "DELETE", token: token)
    }

    func ratings(token: String) async throws -> [SongRatingInfo] {
        let data = try await send("/api/ratings", token: token)
        return try JestyJSON.decoder.decode([SongRatingInfo].self, from: data)
    }

    func rateSong(songId: UUID, rating: Int, token: String) async throws {
        let body = try JSONEncoder().encode(["rating": rating])
        _ = try await send(
            "/api/songs/\(songId.uuidString)/rating",
            method: "PUT",
            token: token,
            body: body
        )
    }

    func clearRating(songId: UUID, token: String) async throws {
        _ = try await send(
            "/api/songs/\(songId.uuidString)/rating",
            method: "DELETE",
            token: token
        )
    }

    func smartPlaylists(token: String) async throws -> [SmartPlaylistSummary] {
        let data = try await send("/api/smart-playlists", token: token)
        return try JestyJSON.decoder.decode([SmartPlaylistSummary].self, from: data)
    }

    func smartPlaylist(id: String, token: String) async throws -> SmartPlaylistDetails {
        let encoded = id.addingPercentEncoding(withAllowedCharacters: .urlPathAllowed) ?? id
        let data = try await send("/api/smart-playlists/\(encoded)", token: token)
        return try JestyJSON.decoder.decode(SmartPlaylistDetails.self, from: data)
    }

    func createSmartPlaylist(
        name: String,
        rules: SmartPlaylistRules,
        token: String
    ) async throws -> SmartPlaylistDetails {
        let body = try JSONEncoder().encode(SmartPlaylistWrite(name: name, rules: rules))
        let data = try await send("/api/smart-playlists", method: "POST", token: token, body: body)
        return try JestyJSON.decoder.decode(SmartPlaylistDetails.self, from: data)
    }

    func updateSmartPlaylist(
        id: String,
        name: String,
        rules: SmartPlaylistRules,
        token: String
    ) async throws -> SmartPlaylistDetails {
        let encoded = id.addingPercentEncoding(withAllowedCharacters: .urlPathAllowed) ?? id
        let body = try JSONEncoder().encode(SmartPlaylistWrite(name: name, rules: rules))
        let data = try await send(
            "/api/smart-playlists/\(encoded)",
            method: "PUT",
            token: token,
            body: body
        )
        return try JestyJSON.decoder.decode(SmartPlaylistDetails.self, from: data)
    }

    func deleteSmartPlaylist(id: String, token: String) async throws {
        let encoded = id.addingPercentEncoding(withAllowedCharacters: .urlPathAllowed) ?? id
        _ = try await send("/api/smart-playlists/\(encoded)", method: "DELETE", token: token)
    }

    func tasteProfile(token: String) async throws -> TasteProfile {
        let data = try await send("/api/account/taste", token: token)
        return try JestyJSON.decoder.decode(TasteProfile.self, from: data)
    }

    func updateTasteProfile(
        genres: [String],
        origins: [String],
        artists: [String],
        token: String
    ) async throws -> TasteProfile {
        let body = try JSONEncoder().encode(
            TasteProfileUpdate(genres: genres, origins: origins, artists: artists)
        )
        let data = try await send("/api/account/taste", method: "PUT", token: token, body: body)
        return try JestyJSON.decoder.decode(TasteProfile.self, from: data)
    }

    func recap(year: Int, token: String) async throws -> YearRecap {
        let data = try await send("/api/recap?year=\(year)", token: token)
        return try JestyJSON.decoder.decode(YearRecap.self, from: data)
    }

    func addSongToPlaylist(
        playlistId: UUID,
        songId: UUID,
        token: String,
        allowDuplicate: Bool = false
    ) async throws {
        _ = try await send(
            "/api/playlists/\(playlistId.uuidString)/songs/\(songId.uuidString)?allowDuplicate=\(allowDuplicate)",
            method: "PUT",
            token: token
        )
    }

    func removeSongFromPlaylist(
        playlistId: UUID,
        songId: UUID,
        token: String
    ) async throws {
        _ = try await send(
            "/api/playlists/\(playlistId.uuidString)/songs/\(songId.uuidString)",
            method: "DELETE",
            token: token
        )
    }

    func deletePlaylist(id: UUID, token: String) async throws {
        _ = try await send("/api/playlists/\(id.uuidString)", method: "DELETE", token: token)
    }

    func deleteSong(id: UUID, token: String) async throws {
        _ = try await send("/api/songs/\(id.uuidString)", method: "DELETE", token: token)
    }

    func updateSong(
        id: UUID,
        title: String,
        artist: String?,
        album: String?,
        token: String
    ) async throws -> Song {
        let body = try JSONEncoder().encode(
            UpdateSongRequest(title: title, artist: artist, album: album)
        )
        let data = try await send("/api/songs/\(id.uuidString)", method: "PUT", token: token, body: body)
        return try JestyJSON.decoder.decode(Song.self, from: data)
    }

    func lyrics(songId: UUID, token: String) async throws -> SongLyrics? {
        do {
            let data = try await send("/api/songs/\(songId.uuidString)/lyrics", token: token)
            return try JestyJSON.decoder.decode(SongLyrics.self, from: data)
        } catch let error as APIError {
            if case .http(404, _) = error {
                return nil
            }
            throw error
        }
    }

    private func sendMultipart(
        _ path: String,
        method: String,
        token: String,
        fileName: String,
        contentType: String,
        data: Data,
        timeout: TimeInterval = longRequestTimeout
    ) async throws -> Data {
        let boundary = "JestyBoundary-\(UUID().uuidString)"
        var body = Data()
        body.append("--\(boundary)\r\n")
        body.append("Content-Disposition: form-data; name=\"file\"; filename=\"\(fileName)\"\r\n")
        body.append("Content-Type: \(contentType)\r\n\r\n")
        body.append(data)
        body.append("\r\n--\(boundary)--\r\n")
        return try await send(
            path,
            method: method,
            token: token,
            body: body,
            contentType: "multipart/form-data; boundary=\(boundary)",
            timeout: timeout
        )
    }

    private func send(
        _ path: String,
        method: String = "GET",
        token: String? = nil,
        body: Data? = nil,
        contentType: String? = nil,
        headers: [String: String]? = nil,
        timeout: TimeInterval = defaultRequestTimeout
    ) async throws -> Data {
        guard let url = URL(string: path, relativeTo: baseURL)?.absoluteURL else {
            throw APIError.encoding
        }

        var request = URLRequest(url: url)
        request.httpMethod = method
        request.timeoutInterval = timeout
        if let token {
            request.setValue("Bearer \(token)", forHTTPHeaderField: "Authorization")
        }
        if let body {
            request.httpBody = body
            request.setValue(contentType ?? "application/json", forHTTPHeaderField: "Content-Type")
        }
        for (name, value) in headers ?? [:] {
            request.setValue(value, forHTTPHeaderField: name)
        }

        let data: Data
        let response: URLResponse
        do {
            (data, response) = try await Self.session.data(for: request)
        } catch let error as URLError {
            if error.code == .cancelled {
                // A cancelled pull-to-refresh is not a network failure.
                throw CancellationError()
            }
            throw APIError.transport(
                Self.transportMessage(for: error, host: baseURL.host),
                offline: Self.isOffline(code: error.code)
            )
        }
        guard let http = response as? HTTPURLResponse else {
            throw APIError.encoding
        }
        guard (200..<300).contains(http.statusCode) else {
            throw APIError.http(status: http.statusCode, message: Self.message(from: data))
        }
        return data
    }

    /// True when the request could not reach the server: no connectivity, lost
    /// connection, DNS failure or a timeout. A cancelled request says nothing
    /// about connectivity.
    private static func isOffline(code: URLError.Code) -> Bool {
        switch code {
        case .notConnectedToInternet, .networkConnectionLost, .cannotConnectToHost,
             .cannotFindHost, .dnsLookupFailed, .timedOut:
            return true
        default:
            return false
        }
    }

    /// Turns the cryptic `NSURLErrorDomain` codes (the certificate mismatch that
    /// used to show up as `-1202`) into something actionable.
    private static func transportMessage(for error: URLError, host: String?) -> String {
        let target = host ?? "the server"
        switch error.code {
        case .serverCertificateUntrusted,
             .serverCertificateHasBadDate,
             .serverCertificateNotYetValid,
             .serverCertificateHasUnknownRoot:
            return "The security certificate for \(target) is not valid for this address. "
                + "It was probably issued for a different domain, so use the exact "
                + "address on the certificate, or an http:// address if you reach the "
                + "server over a local network or VPN such as Tailscale."
        case .secureConnectionFailed:
            return "Could not open a secure connection to \(target). Check the address, "
                + "or try http:// if the server does not have a certificate."
        case .cannotFindHost, .dnsLookupFailed:
            return "Could not find \(target). Check the address and that this device is online."
        case .cannotConnectToHost:
            return "Could not connect to \(target). Make sure the server is running and "
                + "reachable from this device."
        case .notConnectedToInternet, .networkConnectionLost:
            return "The network connection was lost. Reconnect and try again."
        case .timedOut:
            return "\(target) took too long to respond. Check the connection and try again."
        case .appTransportSecurityRequiresSecureConnection:
            return "iOS blocked an insecure connection to \(target). Use https:// instead."
        default:
            return error.localizedDescription
        }
    }

    private static func message(from data: Data) -> String? {
        if let object = try? JSONSerialization.jsonObject(with: data) as? [String: Any] {
            if let error = object["error"] as? String, !error.isEmpty {
                return error
            }
            if let detail = object["detail"] as? String, !detail.isEmpty {
                return detail
            }
            if let title = object["title"] as? String, !title.isEmpty {
                return title
            }
            if let errors = object["errors"] as? [String: Any] {
                for values in errors.values {
                    if let list = values as? [String], let first = list.first, !first.isEmpty {
                        return first
                    }
                    if let value = values as? String, !value.isEmpty {
                        return value
                    }
                }
            }
        }

        // Fall back to the raw body so unexpected statuses (for example a plain
        // 400 from a proxy in front of the server) are easier to diagnose.
        let text = String(data: data, encoding: .utf8)?
            .trimmingCharacters(in: .whitespacesAndNewlines)
        if let text, !text.isEmpty {
            return String(text.prefix(300))
        }
        return nil
    }
}

private extension Data {
    mutating func append(_ string: String) {
        guard let data = string.data(using: .utf8) else {
            return
        }
        append(data)
    }
}
