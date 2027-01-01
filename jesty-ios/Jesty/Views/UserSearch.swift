import SwiftUI

/// Bounded LRU cache for unified `/api/search` answers: backspacing to a query
/// that was already typed answers from memory instead of the network. Owned by
/// the view or model on the main actor, like the search state itself.
final class SearchCache {
    /// Queries kept before the oldest one is evicted.
    static let capacity = 50

    private let limit: Int
    private var order: [String] = []
    private var storage: [String: UnifiedSearchResponse] = [:]

    init(limit: Int = SearchCache.capacity) {
        self.limit = max(1, limit)
    }

    /// Normalised query plus the liked-only flag: the same text searches a
    /// different set inside the library's liked view.
    static func key(query: String, likedOnly: Bool) -> String {
        let folded = query
            .trimmingCharacters(in: .whitespacesAndNewlines)
            .folding(options: [.diacriticInsensitive, .caseInsensitive], locale: .current)
            .lowercased()
        return likedOnly ? "liked|\(folded)" : "all|\(folded)"
    }

    func value(for key: String) -> UnifiedSearchResponse? {
        guard let hit = storage[key] else { return nil }
        // A hit counts as recent use, so it stays away from eviction.
        if let index = order.firstIndex(of: key) {
            order.remove(at: index)
            order.append(key)
        }
        return hit
    }

    func insert(_ value: UnifiedSearchResponse, for key: String) {
        storage[key] = value
        order.removeAll { $0 == key }
        order.append(key)
        while order.count > limit {
            storage.removeValue(forKey: order.removeFirst())
        }
    }

    func removeAll() {
        storage.removeAll()
        order.removeAll()
    }
}

/// Folding and prefix narrowing shared by the suggestion model and the paged
/// library search.
enum SearchNarrowing {
    static func fold(_ value: String) -> String {
        value.folding(options: [.diacriticInsensitive, .caseInsensitive], locale: .current)
            .lowercased()
            .components(separatedBy: CharacterSet.alphanumerics.union(.whitespacesAndNewlines).inverted)
            .joined()
            .split(whereSeparator: { $0.isWhitespace })
            .joined(separator: " ")
    }

    /// True when `query` only extends `previous` ("dra" → "drak"), so the rows
    /// already on screen are a superset of the new matches.
    static func extends(_ query: String, from previous: String) -> Bool {
        let folded = fold(query)
        let base = fold(previous)
        guard !folded.isEmpty, !base.isEmpty else { return false }
        return folded != base && folded.hasPrefix(base)
    }

    static func accounts(_ rows: [UserSearchResult], matching query: String) -> [UserSearchResult] {
        let needle = fold(query)
        guard !needle.isEmpty else { return [] }
        return rows.filter { fold($0.username).contains(needle) }
    }

    static func artists(_ rows: [ArtistSearchResult], matching query: String) -> [ArtistSearchResult] {
        let needle = fold(query)
        guard !needle.isEmpty else { return [] }
        return rows.filter { fold($0.name).contains(needle) }
    }

    static func songs(_ rows: [Song], matching query: String) -> [Song] {
        let tokens = SongSearch.tokens(query)
        guard !tokens.isEmpty else { return [] }
        return rows.filter { song in
            let haystack = SongSearch.haystack(for: song)
            return tokens.allSatisfy { haystack.contains($0) }
        }
    }
}

/// Identity of a search task: the query and the library version its cached
/// answers belong to, so a library reload reruns the request.
struct UserSearchTaskKey: Equatable {
    let query: String
    let libraryVersion: String
}

/// Debounced account, artist and song search shared by the Home and Library
/// search bars. Everything comes from one `/api/search` request over the
/// server's in-memory index; the 75 ms debounce, LRU cache and prefix narrowing
/// keep typing instant on a large paged library.
@MainActor
final class UserSearchModel: ObservableObject {
    @Published private(set) var results: [UserSearchResult] = []
    @Published private(set) var artistResults: [ArtistSearchResult] = []
    @Published private(set) var songResults: [Song] = []
    @Published private(set) var isLoading = false

    private var generation = 0
    private let cache = SearchCache()
    private var cacheVersion: String?
    /// The last server answer and the query it belongs to. A longer query that
    /// extends it narrows these rows locally while the request is in flight.
    private var published: (query: String, response: UnifiedSearchResponse)?

    func search(
        query: String,
        session: Session,
        fallbackSongs: [Song] = [],
        libraryVersion: String = ""
    ) async {
        let trimmed = query.trimmingCharacters(in: .whitespacesAndNewlines)
        generation += 1
        let current = generation

        if libraryVersion != cacheVersion {
            cacheVersion = libraryVersion
            cache.removeAll()
            published = nil
        }

        guard !trimmed.isEmpty else {
            if !results.isEmpty { results = [] }
            if !artistResults.isEmpty { artistResults = [] }
            if !songResults.isEmpty { songResults = [] }
            if isLoading { isLoading = false }
            published = nil
            return
        }

        let key = SearchCache.key(query: trimmed, likedOnly: false)
        if let hit = cache.value(for: key) {
            published = (trimmed, hit)
            publish(hit)
            if isLoading { isLoading = false }
            return
        }

        // Prefix narrowing: "kend" → "kendr" filters the rows already on screen
        // on the same frame, so the list never waits for the request. When the
        // filter matches nothing the previous rows stay visible instead.
        if let base = published, SearchNarrowing.extends(trimmed, from: base.query) {
            let accounts = SearchNarrowing.accounts(base.response.accounts, matching: trimmed)
            let artists = SearchNarrowing.artists(base.response.artists, matching: trimmed)
            let songs = SearchNarrowing.songs(base.response.songs, matching: trimmed)
            if !accounts.isEmpty || !artists.isEmpty || !songs.isEmpty {
                if results != accounts { results = accounts }
                if artistResults != artists { artistResults = artists }
                if songResults != songs { songResults = songs }
            }
        }

        // Avoid republishing for every keystroke while an earlier search is
        // still waiting on the debounce or the network.
        if !isLoading { isLoading = true }
        do {
            try await Task.sleep(for: .milliseconds(75))
        } catch {
            if current == generation, isLoading { isLoading = false }
            return
        }
        guard current == generation else { return }

        let found: UnifiedSearchResponse? = try? await session.authorized { api, token in
            try await api.searchLibrary(query: trimmed, token: token)
        }
        guard current == generation else { return }

        if let found {
            cache.insert(found, for: key)
            published = (trimmed, found)
            publish(found)
        } else {
            // Offline or a failed request: keep the rows already on screen and
            // fall back to artist matches derived from the local library.
            let local = Self.localArtistMatches(query: trimmed, songs: fallbackSongs)
            if !local.isEmpty, local != artistResults {
                artistResults = local
            }
        }
        if current == generation, isLoading {
            isLoading = false
        }
    }

    func clear() {
        generation += 1
        if !results.isEmpty { results = [] }
        if !artistResults.isEmpty { artistResults = [] }
        if !songResults.isEmpty { songResults = [] }
        if isLoading { isLoading = false }
        published = nil
    }

    private func publish(_ response: UnifiedSearchResponse) {
        if results != response.accounts { results = response.accounts }
        if artistResults != response.artists { artistResults = response.artists }
        if songResults != response.songs { songResults = response.songs }
    }

    private static func localArtistMatches(query: String, songs: [Song]) -> [ArtistSearchResult] {
        let needle = SearchNarrowing.fold(query)
        guard needle.count >= 2 else { return [] }
        var grouped: [String: (name: String, count: Int, coverId: UUID?, popularity: Int)] = [:]
        for song in songs {
            let lead = ArtistMatching.primary(song.artist)
            guard !lead.isEmpty else { continue }
            let key = SearchNarrowing.fold(lead)
            guard key.contains(needle) else { continue }
            let popularity = max(0, song.externalPopularity ?? 0)
            if let existing = grouped[key] {
                grouped[key] = (
                    existing.name,
                    existing.count + 1,
                    existing.coverId ?? song.id,
                    existing.popularity + popularity
                )
            } else {
                grouped[key] = (lead, 1, song.id, popularity)
            }
        }
        return grouped
            .sorted { lhs, rhs in
                let rankL = lhs.key == needle ? 0 : (lhs.key.hasPrefix(needle) ? 1 : 2)
                let rankR = rhs.key == needle ? 0 : (rhs.key.hasPrefix(needle) ? 1 : 2)
                if rankL != rankR { return rankL < rankR }
                if lhs.value.count != rhs.value.count { return lhs.value.count > rhs.value.count }
                if lhs.value.popularity != rhs.value.popularity {
                    return lhs.value.popularity > rhs.value.popularity
                }
                return lhs.value.name.localizedCaseInsensitiveCompare(rhs.value.name) == .orderedAscending
            }
            .prefix(8)
            .map {
                ArtistSearchResult(
                    name: $0.value.name,
                    songCount: $0.value.count,
                    coverSongId: $0.value.coverId,
                    pictureUrl: nil,
                    popularity: $0.value.popularity
                )
            }
    }
}

/// The account rows shown above the artist and song results in the search screens.
struct AccountSearchSection: View {
    let results: [UserSearchResult]
    let onSelect: (UserSearchResult) -> Void

    var body: some View {
        VStack(alignment: .leading, spacing: 2) {
            Text("Accounts")
                .font(.caption.weight(.semibold))
                .foregroundStyle(Theme.muted)
                .textCase(.uppercase)
                .padding(.bottom, 4)

            ForEach(results) { account in
                Button {
                    onSelect(account)
                } label: {
                    HStack(spacing: 12) {
                        AvatarView(
                            userId: account.userId,
                            hasAvatar: account.hasAvatar,
                            size: 40,
                            isOnline: account.isOnline
                        )
                        VStack(alignment: .leading, spacing: 1) {
                            Text(account.username)
                                .font(.subheadline.weight(.semibold))
                                .foregroundStyle(Theme.text)
                                .lineLimit(1)
                            Text(account.role == "admin" ? "Administrator" : "Account")
                                .font(.caption)
                                .foregroundStyle(Theme.secondary)
                        }
                        Spacer(minLength: 4)
                        if account.isOnline {
                            Circle()
                                .fill(Theme.accent)
                                .frame(width: 7, height: 7)
                                .accessibilityLabel("Online")
                        }
                    }
                    .padding(.vertical, 6)
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .accessibilityLabel("Open \(account.username)'s profile")
            }
        }
    }
}

/// Artist matches shown right below accounts (accounts keep priority on ties).
struct ArtistSearchSection: View {
    let results: [ArtistSearchResult]
    let onSelect: (ArtistSearchResult) -> Void

    var body: some View {
        VStack(alignment: .leading, spacing: 2) {
            Text("Artists")
                .font(.caption.weight(.semibold))
                .foregroundStyle(Theme.muted)
                .textCase(.uppercase)
                .padding(.bottom, 4)

            ForEach(results) { artist in
                Button {
                    onSelect(artist)
                } label: {
                    HStack(spacing: 12) {
                        ArtistSearchArtwork(pictureUrl: artist.pictureUrl)
                        VStack(alignment: .leading, spacing: 1) {
                            Text(artist.name)
                                .font(.subheadline.weight(.semibold))
                                .foregroundStyle(Theme.text)
                                .lineLimit(1)
                            Text("Artist · \(artist.songCount) \(artist.songCount == 1 ? "song" : "songs")\((artist.popularity ?? 0) > 0 ? " · \((artist.popularity ?? 0).compactCount)" : "")")
                                .font(.caption)
                                .foregroundStyle(Theme.secondary)
                        }
                        Spacer(minLength: 4)
                    }
                    .padding(.vertical, 6)
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .accessibilityLabel("Open artist \(artist.name)")
            }
        }
    }
}

/// The round Deezer photo for an artist search row, falling back to the mic
/// icon when the server could not attach one in time.
private struct ArtistSearchArtwork: View {
    let pictureUrl: String?

    var body: some View {
        ZStack {
            Circle()
                .fill(Theme.accent.opacity(0.14))
            if let raw = pictureUrl?.trimmingCharacters(in: .whitespacesAndNewlines),
               raw.lowercased().hasPrefix("http"),
               let url = URL(string: raw) {
                AsyncImage(url: url) { phase in
                    switch phase {
                    case .success(let image):
                        image
                            .resizable()
                            .scaledToFill()
                    default:
                        placeholder
                    }
                }
            } else {
                placeholder
            }
        }
        .frame(width: 40, height: 40)
        .clipShape(Circle())
    }

    private var placeholder: some View {
        Image(systemName: "music.mic")
            .font(.system(size: 16, weight: .semibold))
            .foregroundStyle(Theme.accent)
    }
}
