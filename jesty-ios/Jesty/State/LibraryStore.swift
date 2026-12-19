import Foundation

/// Folds accents and punctuation so "Acasă" and "acasa" are the same word,
/// and requires every query word to appear across the song's combined fields.
/// That lets a query mix the artist and title, like "j balvin x".
enum SongSearch {
    static func normalize(_ value: String) -> String {
        value
            .folding(
                options: [.diacriticInsensitive, .caseInsensitive, .widthInsensitive],
                locale: .current
            )
            .lowercased()
            .components(separatedBy: CharacterSet.alphanumerics.inverted)
            .filter { !$0.isEmpty }
            .joined(separator: " ")
    }

    static func tokens(_ query: String) -> [String] {
        normalize(query).split(separator: " ").map(String.init)
    }

    static func matches(_ haystack: String, tokens: [String]) -> Bool {
        tokens.isEmpty || tokens.allSatisfy { haystack.contains($0) }
    }

    static func matches(_ haystack: String, query: String) -> Bool {
        matches(haystack, tokens: tokens(query))
    }

    static func haystack(for song: Song, broad: Bool = false) -> String {
        var fields = [song.title, song.artist ?? "", song.album ?? ""]
        if broad {
            fields.append(contentsOf: [song.genre ?? "", song.year.map(String.init) ?? ""])
        }
        return normalize(fields.joined(separator: " "))
    }
}

/// One song plus its folded search text, built once per library change so
/// searching never scans thousands of raw strings on every keystroke.
struct SongSearchEntry {
    let song: Song
    let haystack: String
    let broadHaystack: String
}

@MainActor
final class LibraryStore: ObservableObject {
    @Published private(set) var songs: [Song] = []
    @Published private(set) var songsVersion = 0
    private(set) var searchEntries: [SongSearchEntry] = []
    @Published private(set) var playlists: [PlaylistSummary] = []
    @Published private(set) var likedSongIds: Set<UUID> = []
    @Published private(set) var ratings: [UUID: Int] = [:]
    @Published private(set) var isLoading = false
    @Published private(set) var isOffline = false
    @Published private(set) var errorMessage: String?
    @Published var actionError: String?
    @Published var actionNotice: String?

    private var loadedFor: UUID?
    private var hydratedFor: UUID?
    private var inFlightLoad: Task<Void, Never>?
    private var busyLikes: Set<UUID> = []

    /// Restores the last on-disk library off the main thread before the network
    /// calls finish, so Home playlists, likes and search are ready on frame one.
    func hydrateCache(for userId: UUID) async {
        guard songs.isEmpty, hydratedFor != userId else {
            return
        }
        hydratedFor = userId
        let restored = await Task.detached(priority: .userInitiated) {
            Self.readCache(userId: userId).map {
                ($0, Self.makeSearchEntries($0.songs))
            }
        }.value
        guard songs.isEmpty, let restored else {
            return
        }
        let cached = restored.0
        songs = cached.songs
        searchEntries = restored.1
        songsVersion += 1
        playlists = cached.playlists
        likedSongIds = Set(cached.likedSongIds)
        ratings = cached.ratings ?? [:]
    }

    func loadIfNeeded(session: Session) async {
        if loadedFor == session.tokens?.userId {
            return
        }
        if let inFlightLoad {
            await inFlightLoad.value
            return
        }
        await load(session: session)
    }

    func load(session: Session) async {
        guard session.tokens != nil else {
            return
        }
        if let inFlightLoad {
            await inFlightLoad.value
            return
        }
        let task = Task<Void, Never> { [weak self] in
            guard let self else { return }
            await self.performLoad(session: session)
        }
        inFlightLoad = task
        await task.value
        inFlightLoad = nil
    }

    private func performLoad(session: Session) async {
        guard session.tokens != nil else {
            return
        }

        if songs.isEmpty {
            isLoading = true
        }
        errorMessage = nil
        do {
            let (songs, playlists, liked, ratingList) = try await session.authorized { api, token in
                async let songs = api.songs(token: token)
                async let playlists = api.playlists(token: token)
                async let liked = api.likedSongs(token: token)
                async let ratings = api.ratings(token: token)
                return try await (songs, playlists, liked, ratings)
            }
            // Sorting thousands of titles with locale-aware comparison is too
            // expensive for the main thread, especially right after sign-in.
            let prepared = await Task.detached(priority: .userInitiated) {
                let sorted = songs.sorted {
                    $0.title.localizedCaseInsensitiveCompare($1.title) == .orderedAscending
                }
                return (sorted, Self.makeSearchEntries(sorted))
            }.value
            let sortedSongs = prepared.0
            let likedIds = await Task.detached(priority: .userInitiated) {
                Set(liked.map(\.id))
            }.value
            var ratingMap: [UUID: Int] = [:]
            for item in ratingList {
                ratingMap[item.songId] = item.rating
            }
            self.songs = sortedSongs
            self.searchEntries = prepared.1
            self.songsVersion += 1
            self.playlists = playlists
            self.likedSongIds = likedIds
            self.ratings = ratingMap
            self.isOffline = false
            loadedFor = session.tokens?.userId
            persistCache()
        } catch {
            // A cancelled refresh (the view went away mid-request) must not touch
            // the live library or label it offline.
            if error is CancellationError {
                isLoading = false
                return
            }
            // Only a connection-level failure means the phone is offline. A server
            // error (or a single slow endpoint) must not label a fresh library as
            // "showing the last library on this phone".
            let offline = Self.isTransportError(error)
            var restored: (CachedLibrary, [SongSearchEntry])?
            if let userId = session.tokens?.userId {
                // Decoding thousands of songs is too slow for the main thread; read
                // the on-disk copy in the background before painting the library.
                restored = await Task.detached(priority: .userInitiated) {
                    Self.readCache(userId: userId).map {
                        ($0, Self.makeSearchEntries($0.songs))
                    }
                }.value
                if let (cached, entries) = restored {
                    songs = cached.songs
                    searchEntries = entries
                    songsVersion += 1
                    playlists = cached.playlists
                    likedSongIds = Set(cached.likedSongIds)
                    ratings = cached.ratings ?? [:]
                    loadedFor = userId
                }
            }
            isOffline = offline
            errorMessage = restored != nil && offline ? nil : error.localizedDescription
        }
        isLoading = false
    }

    private static func isTransportError(_ error: Error) -> Bool {
        if let error = error as? APIError, case .transport(_, let offline) = error {
            return offline
        }
        return false
    }

    func refresh(session: Session) async {
        loadedFor = nil
        await load(session: session)
    }

    func reset() {
        inFlightLoad?.cancel()
        inFlightLoad = nil
        songs = []
        searchEntries = []
        songsVersion += 1
        playlists = []
        likedSongIds = []
        ratings = [:]
        loadedFor = nil
        hydratedFor = nil
        errorMessage = nil
        isLoading = false
        isOffline = false
        actionError = nil
        actionNotice = nil
        busyLikes = []
    }

    func isLiked(_ song: Song) -> Bool {
        likedSongIds.contains(song.id)
    }

    func rating(for song: Song) -> Int {
        ratings[song.id] ?? 0
    }

    /// Sets (1–5) or clears (0) this listener's star rating, optimistically.
    func setRating(_ rating: Int, for song: Song, session: Session) async {
        let previous = ratings[song.id]
        if rating > 0 {
            ratings[song.id] = rating
        } else {
            ratings.removeValue(forKey: song.id)
        }
        do {
            try await session.authorized { api, token in
                if rating > 0 {
                    try await api.rateSong(songId: song.id, rating: rating, token: token)
                } else {
                    try await api.clearRating(songId: song.id, token: token)
                }
            }
            persistCache()
        } catch {
            if let previous {
                ratings[song.id] = previous
            } else {
                ratings.removeValue(forKey: song.id)
            }
            actionError = error.localizedDescription
        }
    }

    func toggleLike(_ song: Song, session: Session) async {
        guard !busyLikes.contains(song.id) else {
            return
        }
        busyLikes.insert(song.id)
        let wasLiked = likedSongIds.contains(song.id)
        if wasLiked {
            likedSongIds.remove(song.id)
        } else {
            likedSongIds.insert(song.id)
        }
        do {
            try await session.authorized { api, token in
                if wasLiked {
                    try await api.unlike(songId: song.id, token: token)
                } else {
                    try await api.like(songId: song.id, token: token)
                }
            }
        } catch {
            if wasLiked {
                likedSongIds.insert(song.id)
            } else {
                likedSongIds.remove(song.id)
            }
            actionError = error.localizedDescription
        }
        busyLikes.remove(song.id)
    }

    func addToPlaylist(_ song: Song, playlistId: UUID, session: Session) async {
        do {
            try await session.authorized { api, token in
                try await api.addSongToPlaylist(playlistId: playlistId, songId: song.id, token: token)
            }
            actionNotice = "Added to playlist."
            await reloadPlaylists(session: session)
        } catch {
            actionError = error.localizedDescription
        }
    }

    func createPlaylist(named name: String, session: Session) async -> Bool {
        let trimmed = name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else {
            actionError = "Enter a playlist name."
            return false
        }
        do {
            _ = try await session.authorized { api, token in
                try await api.createPlaylist(name: trimmed, token: token)
            }
            await reloadPlaylists(session: session)
            actionNotice = "Playlist created."
            return true
        } catch {
            actionError = error.localizedDescription
            return false
        }
    }

    func deletePlaylist(_ playlist: PlaylistSummary, session: Session) async -> Bool {
        do {
            try await session.authorized { api, token in
                try await api.deletePlaylist(id: playlist.id, token: token)
            }
            await reloadPlaylists(session: session)
            actionNotice = "Playlist deleted."
            return true
        } catch {
            actionError = error.localizedDescription
            return false
        }
    }

    /// Leaves a playlist someone else invited this account to.
    func leavePlaylist(_ playlist: PlaylistSummary, session: Session) async -> Bool {
        do {
            try await session.authorized { api, token in
                try await api.leavePlaylist(playlistId: playlist.id, token: token)
            }
            await reloadPlaylists(session: session)
            actionNotice = "Left \"\(playlist.name)\"."
            return true
        } catch {
            actionError = error.localizedDescription
            return false
        }
    }

    /// Owner-only: show or hide the playlist on the owner's profile.
    func setPlaylistVisibility(
        _ playlist: PlaylistSummary,
        isPublic: Bool,
        session: Session
    ) async -> Bool {
        do {
            try await session.authorized { api, token in
                try await api.setPlaylistVisibility(
                    playlistId: playlist.id,
                    isPublic: isPublic,
                    token: token
                )
            }
            await reloadPlaylists(session: session)
            actionNotice = isPublic ? "Playlist is public." : "Playlist is private."
            return true
        } catch {
            actionError = error.localizedDescription
            return false
        }
    }

    /// Copies a playlist from someone else's profile into this library.
    func copyPlaylist(
        _ playlist: PlaylistSummary,
        ownerUserId: UUID,
        session: Session
    ) async -> Bool {
        do {
            _ = try await session.authorized { api, token in
                try await api.copyPlaylist(
                    ownerUserId: ownerUserId,
                    playlistId: playlist.id,
                    token: token
                )
            }
            await reloadPlaylists(session: session)
            actionNotice = "Saved \"\(playlist.name)\" to your playlists."
            return true
        } catch {
            actionError = error.localizedDescription
            return false
        }
    }

    func removeFromPlaylist(playlistId: UUID, songId: UUID, session: Session) async {
        do {
            try await session.authorized { api, token in
                try await api.removeSongFromPlaylist(playlistId: playlistId, songId: songId, token: token)
            }
        } catch {
            actionError = error.localizedDescription
        }
    }

    func deleteSong(_ song: Song, session: Session) async -> Bool {
        do {
            try await session.authorized { api, token in
                try await api.deleteSong(id: song.id, token: token)
            }
            songs.removeAll { $0.id == song.id }
            searchEntries.removeAll { $0.song.id == song.id }
            songsVersion += 1
            likedSongIds.remove(song.id)
            actionNotice = "Song deleted."
            return true
        } catch {
            actionError = error.localizedDescription
            return false
        }
    }

    func updateSong(
        _ song: Song,
        title: String,
        artist: String?,
        album: String?,
        session: Session
    ) async -> Song? {
        do {
            let updated = try await session.authorized { api, token in
                try await api.updateSong(
                    id: song.id,
                    title: title,
                    artist: artist,
                    album: album,
                    token: token
                )
            }
            if let index = songs.firstIndex(where: { $0.id == updated.id }) {
                songs[index] = updated
            }
            if let index = searchEntries.firstIndex(where: { $0.song.id == updated.id }) {
                searchEntries[index] = SongSearchEntry(
                    song: updated,
                    haystack: Self.searchText(for: updated),
                    broadHaystack: Self.broadSearchText(for: updated)
                )
            }
            songsVersion += 1
            actionNotice = "Song updated."
            return updated
        } catch {
            actionError = error.localizedDescription
            return nil
        }
    }

    private func reloadPlaylists(session: Session) async {
        do {
            playlists = try await session.authorized { api, token in
                try await api.playlists(token: token)
            }
            persistCache()
        } catch {
            actionError = error.localizedDescription
        }
    }

    // MARK: - Offline cache

    private struct CachedLibrary: Codable, Sendable {
        let songs: [Song]
        let playlists: [PlaylistSummary]
        let likedSongIds: [UUID]
        let ratings: [UUID: Int]?
    }

    private nonisolated static func cacheKey(for userId: UUID) -> URL {
        let support = (try? FileManager.default.url(
            for: .applicationSupportDirectory,
            in: .userDomainMask,
            appropriateFor: nil,
            create: true
        )) ?? URL(fileURLWithPath: NSTemporaryDirectory())
        let directory = support.appendingPathComponent("Jesty", isDirectory: true)
        try? FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        return directory.appendingPathComponent("library-\(userId.uuidString).json")
    }

    private func persistCache() {
        guard let userId = loadedFor else {
            return
        }
        let cached = CachedLibrary(
            songs: songs,
            playlists: playlists,
            likedSongIds: Array(likedSongIds),
            ratings: ratings
        )
        let url = Self.cacheKey(for: userId)
        // Encoding the whole library and writing it is too expensive for the main
        // thread right after the first load; hand it to a utility task.
        Task.detached(priority: .utility) {
            guard let data = try? JSONEncoder().encode(cached) else {
                return
            }
            try? data.write(to: url, options: .atomic)
        }
    }

    private nonisolated static func readCache(userId: UUID) -> CachedLibrary? {
        guard let data = try? Data(contentsOf: cacheKey(for: userId)) else {
            return nil
        }
        return try? JSONDecoder().decode(CachedLibrary.self, from: data)
    }

    private nonisolated static func searchText(for song: Song) -> String {
        SongSearch.haystack(for: song)
    }

    private nonisolated static func broadSearchText(for song: Song) -> String {
        SongSearch.haystack(for: song, broad: true)
    }

    private nonisolated static func makeSearchEntries(_ songs: [Song]) -> [SongSearchEntry] {
        songs.map {
            SongSearchEntry(
                song: $0,
                haystack: searchText(for: $0),
                broadHaystack: broadSearchText(for: $0)
            )
        }
    }
}
