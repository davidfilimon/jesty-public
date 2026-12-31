import Foundation

/// Folds accents and punctuation, treats "feat"/"ft" as the same credit
/// marker, and requires every query word to appear across the song's combined
/// fields. That lets a query mix the artist and title, like "j balvin x".
enum SongSearch {
    struct Query {
        let normalized: String
        let tokens: [String]
    }

    static func normalize(_ value: String) -> String {
        let folded = value
            .folding(
                options: [.diacriticInsensitive, .caseInsensitive, .widthInsensitive],
                locale: .current
            )
            .lowercased()
            .components(separatedBy: CharacterSet.alphanumerics.union(.whitespacesAndNewlines).inverted)
            .joined()
        let tokens = folded
            .split(whereSeparator: { $0.isWhitespace })
            .map(String.init)
        return tokens.flatMap { token -> [String] in
            if token == "feat" || token == "ft" || token == "featuring" {
                return ["feat", "ft"]
            }
            return [token]
        }.joined(separator: " ")
    }

    static func tokens(_ query: String) -> [String] {
        normalize(query).split(separator: " ").map(String.init)
    }

    static func prepare(_ query: String) -> Query {
        let normalized = normalize(query)
        let tokens = normalized.isEmpty ? [] : normalized.split(separator: " ").map(String.init)
        return Query(normalized: normalized, tokens: tokens)
    }

    static func matches(_ haystack: String, tokens: [String]) -> Bool {
        tokens.isEmpty || tokens.allSatisfy { haystack.contains($0) }
    }

    static func matches(_ haystack: String, query: Query) -> Bool {
        matches(haystack, tokens: query.tokens)
    }

    static func matches(_ haystack: String, query: String) -> Bool {
        matches(haystack, query: prepare(query))
    }

    static func haystack(for song: Song, broad: Bool = false) -> String {
        var fields = [song.title, song.artist ?? "", song.album ?? ""]
        if broad {
            fields.append(contentsOf: [song.genre ?? "", song.year.map(String.init) ?? ""])
        }
        return normalize(fields.joined(separator: " "))
    }

    private static func wordScore(_ field: String, _ token: String) -> Int {
        guard !field.isEmpty else { return 0 }
        if field == token { return 4 }
        if field.split(separator: " ").contains(where: { $0.hasPrefix(token) }) { return 2 }
        return field.contains(token) ? 1 : 0
    }

    private static func score(
        title: String,
        artist: String,
        album: String,
        haystack: String,
        query: Query
    ) -> Int {
        if query.tokens.isEmpty { return 1 }
        guard matches(haystack, query: query) else { return 0 }

        var score = 1
        if title == query.normalized { score += 120 }
        else if title.hasPrefix(query.normalized) { score += 85 }
        else if title.contains(query.normalized) { score += 60 }

        if artist == query.normalized { score += 70 }
        else if artist.hasPrefix(query.normalized) { score += 40 }
        else if artist.contains(query.normalized) { score += 30 }
        else if query.tokens.allSatisfy({ artist.contains($0) }) { score += 25 }

        if album == query.normalized { score += 30 }
        else if album.contains(query.normalized) { score += 15 }

        for token in query.tokens {
            score += wordScore(title, token) * 6
            score += wordScore(artist, token) * 4
            score += wordScore(album, token) * 2
        }
        return score
    }

    static func score(_ entry: SongSearchEntry, query: Query) -> Int {
        score(
            title: entry.titleSearch,
            artist: entry.artistSearch,
            album: entry.albumSearch,
            haystack: entry.haystack,
            query: query
        )
    }

    static func score(song: Song, query: Query) -> Int {
        score(
            title: normalize(song.title),
            artist: normalize(song.artist ?? ""),
            album: normalize(song.album ?? ""),
            haystack: haystack(for: song),
            query: query
        )
    }

    static func entry(for song: Song) -> SongSearchEntry {
        let title = normalize(song.title)
        let artist = normalize(song.artist ?? "")
        let album = normalize(song.album ?? "")
        return SongSearchEntry(
            song: song,
            titleSearch: title,
            artistSearch: artist,
            albumSearch: album,
            haystack: [title, artist, album].filter { !$0.isEmpty }.joined(separator: " "),
            broadHaystack: haystack(for: song, broad: true)
        )
    }
}

/// One song plus its folded search text, built once per library change so
/// searching never scans thousands of raw strings on every keystroke.
struct SongSearchEntry {
    let song: Song
    let titleSearch: String
    let artistSearch: String
    let albumSearch: String
    let haystack: String
    let broadHaystack: String
}

/// Shelves whose server stamps moved since the last check. `.catalogue` means the
/// whole library changed and was already reloaded.
struct LibraryMetaChanges: OptionSet {
    let rawValue: Int
    static let catalogue = LibraryMetaChanges(rawValue: 1 << 0)
    static let liked = LibraryMetaChanges(rawValue: 1 << 1)
    static let ratings = LibraryMetaChanges(rawValue: 1 << 2)
    static let playlists = LibraryMetaChanges(rawValue: 1 << 3)
    static let messages = LibraryMetaChanges(rawValue: 1 << 4)
    static let profile = LibraryMetaChanges(rawValue: 1 << 5)
    static let home = LibraryMetaChanges(rawValue: 1 << 6)
    static let sharedPlaylists = LibraryMetaChanges(rawValue: 1 << 7)
}

@MainActor
final class LibraryStore: ObservableObject {
    @Published private(set) var songs: [Song] = []
    @Published private(set) var libraryMeta: LibraryMeta?
    @Published private(set) var songsVersion = 0
    @Published private(set) var likedVersion = 0
    private(set) var searchEntries: [SongSearchEntry] = []

    var isPaged: Bool {
        libraryMeta?.searchMode == "paged"
    }

    var songCount: Int {
        libraryMeta?.songCount ?? songs.count
    }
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
            // The server decides whether this library fits in memory or should
            // be browsed and searched page by page.
            let modeOverride = UserDefaults.standard.string(forKey: "jesty-library-mode")
            let meta = try? await session.authorized { api, token in
                try await api.libraryMeta(token: token, mode: modeOverride)
            }
            let paged = meta?.searchMode == "paged"
            let (songs, playlists, liked, ratingList) = try await session.authorized { api, token in
                async let playlists = api.playlists(token: token)
                async let liked = api.likedSongs(token: token)
                async let ratings = api.ratings(token: token)
                let songs: [Song]
                if paged {
                    songs = []
                } else {
                    songs = try await api.songs(token: token)
                }
                return try await (songs, playlists, liked, ratings)
            }
            let prepared: ([Song], [SongSearchEntry])
            if paged {
                prepared = ([], [])
            } else {
                // Sorting thousands of titles with locale-aware comparison is too
                // expensive for the main thread, especially right after sign-in.
                prepared = await Task.detached(priority: .userInitiated) {
                    let sorted = songs.sorted {
                        $0.title.localizedCaseInsensitiveCompare($1.title) == .orderedAscending
                    }
                    return (sorted, Self.makeSearchEntries(sorted))
                }.value
            }
            let sortedSongs = prepared.0
            let likedIds = await Task.detached(priority: .userInitiated) {
                Set(liked.map(\.id))
            }.value
            var ratingMap: [UUID: Int] = [:]
            for item in ratingList {
                ratingMap[item.songId] = item.rating
            }
            self.libraryMeta = meta ?? LibraryMeta(
                songCount: songs.count,
                libraryVersion: "",
                searchMode: "full",
                threshold: 0
            )
            self.songs = sortedSongs
            self.searchEntries = prepared.1
            self.songsVersion += 1
            self.playlists = playlists
            self.likedSongIds = likedIds
            self.ratings = ratingMap
            self.isOffline = false
            loadedFor = session.tokens?.userId
            if !paged {
                persistCache()
            }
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
                    libraryMeta = nil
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

    /// Lightweight foreground check: the server watches the music folder itself,
    /// so only reload the whole library when `libraryVersion` changed. The
    /// per-shelf stamps let a resume reload just the shelf that moved.
    @discardableResult
    func refreshIfChanged(session: Session) async -> LibraryMetaChanges {
        guard session.tokens != nil, !isLoading, inFlightLoad == nil else { return [] }
        let modeOverride = UserDefaults.standard.string(forKey: "jesty-library-mode")
        let meta = try? await session.authorized { api, token in
            try await api.libraryMeta(token: token, mode: modeOverride)
        }
        guard let meta else { return [] }
        let current = libraryMeta
        if current == nil
            || meta.libraryVersion != current?.libraryVersion
            || meta.searchMode != current?.searchMode {
            await refresh(session: session)
            return .catalogue
        }
        var changes: LibraryMetaChanges = []
        if (meta.likedVersion ?? "") != (current?.likedVersion ?? "") {
            changes.insert(.liked)
            if let liked = try? await session.authorized({ api, token in
                try await api.likedSongs(token: token)
            }) {
                likedSongIds = Set(liked.map(\.id))
                likedVersion += 1
            }
        }
        if (meta.ratingsVersion ?? "") != (current?.ratingsVersion ?? "") {
            changes.insert(.ratings)
            if let list = try? await session.authorized({ api, token in
                try await api.ratings(token: token)
            }) {
                var map: [UUID: Int] = [:]
                for item in list {
                    map[item.songId] = item.rating
                }
                ratings = map
            }
        }
        if (meta.playlistsVersion ?? "") != (current?.playlistsVersion ?? "") {
            changes.insert(.playlists)
            await reloadPlaylists(session: session)
        }
        if (meta.messagesVersion ?? "") != (current?.messagesVersion ?? "") {
            changes.insert(.messages)
        }
        if (meta.profileVersion ?? "") != (current?.profileVersion ?? "") {
            changes.insert(.profile)
        }
        if (meta.homeVersion ?? "") != (current?.homeVersion ?? "") {
            changes.insert(.home)
        }
        if (meta.sharedPlaylistsVersion ?? "") != (current?.sharedPlaylistsVersion ?? "") {
            changes.insert(.sharedPlaylists)
        }
        libraryMeta = meta
        return changes
    }

    func reset() {
        inFlightLoad?.cancel()
        inFlightLoad = nil
        songs = []
        libraryMeta = nil
        searchEntries = []
        songsVersion += 1
        likedVersion += 1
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
        likedVersion += 1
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
            likedVersion += 1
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
            await reloadPlaylists(session: session)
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
            if likedSongIds.remove(song.id) != nil {
                likedVersion += 1
            }
            if let meta = libraryMeta {
                libraryMeta = LibraryMeta(
                    songCount: max(0, meta.songCount - 1),
                    libraryVersion: meta.libraryVersion,
                    searchMode: meta.searchMode,
                    threshold: meta.threshold
                )
            }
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
                searchEntries[index] = SongSearch.entry(for: updated)
            }
            songsVersion += 1
            actionNotice = "Song updated."
            return updated
        } catch {
            actionError = error.localizedDescription
            return nil
        }
    }

    /// Builds the album sheet for a song. Small libraries already have every
    /// track in memory; paged ones fetch the album from the server because only
    /// the current page is loaded.
    func albumRecommendation(for song: Song, session: Session) async -> AlbumRecommendation? {
        if !isPaged {
            return AlbumRecommendation.fromLibrary(song: song, songs: songs)
        }
        guard let album = song.album?.trimmingCharacters(in: .whitespacesAndNewlines),
              !album.isEmpty else {
            return nil
        }
        var collected: [Song] = []
        var page = 1
        while page <= 100 {
            let result = try? await session.authorized { api, token in
                try await api.songsPage(
                    token: token,
                    page: page,
                    pageSize: 200,
                    sort: "title",
                    direction: "asc",
                    album: album
                )
            }
            guard let result else { break }
            collected.append(contentsOf: result.songs)
            if !result.hasMore { break }
            page = result.page + 1
        }
        let tracks = collected.filter { candidate in
            (candidate.album ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
                .localizedCaseInsensitiveCompare(album) == .orderedSame
        }
        var resolved = tracks.isEmpty ? [song] : tracks
        if !resolved.contains(where: { $0.id == song.id }) {
            resolved.append(song)
        }
        resolved.sort {
            $0.filePath.localizedCaseInsensitiveCompare($1.filePath) == .orderedAscending
        }
        guard let cover = resolved.first else { return nil }
        return AlbumRecommendation(
            album: album,
            artist: AlbumRecommendation.resolveArtist(resolved),
            coverSongId: cover.id,
            reason: "",
            songs: resolved
        )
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
        excludeFromBackup(directory)
        return directory.appendingPathComponent("library-\(userId.uuidString).json")
    }

    private func persistCache() {
        guard let userId = loadedFor, !isPaged else {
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

    private nonisolated static func makeSearchEntries(_ songs: [Song]) -> [SongSearchEntry] {
        songs.map { SongSearch.entry(for: $0) }
    }
}
