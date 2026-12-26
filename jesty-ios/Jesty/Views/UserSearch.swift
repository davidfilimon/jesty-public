import SwiftUI

/// Debounced account and artist search shared by the Home and Library search
/// bars. Accounts are shown before artists when names overlap.
@MainActor
final class UserSearchModel: ObservableObject {
    @Published private(set) var results: [UserSearchResult] = []
    @Published private(set) var artistResults: [ArtistSearchResult] = []
    @Published private(set) var isLoading = false

    private var generation = 0

    func search(query: String, session: Session, fallbackSongs: [Song] = []) async {
        let trimmed = query.trimmingCharacters(in: .whitespacesAndNewlines)
        generation += 1
        let current = generation

        guard trimmed.count >= 2 else {
            if !results.isEmpty { results = [] }
            if !artistResults.isEmpty { artistResults = [] }
            if isLoading { isLoading = false }
            return
        }

        // Avoid republishing for every keystroke while an earlier search is
        // still waiting on the debounce or the network.
        if !isLoading { isLoading = true }
        do {
            try await Task.sleep(for: .milliseconds(250))
            guard current == generation else { return }

            async let usersTask: [UserSearchResult]? = try? await session.authorized { api, token in
                try await api.searchUsers(query: trimmed, token: token)
            }
            async let artistsTask: [ArtistSearchResult]? = try? await session.authorized { api, token in
                try await api.searchArtists(query: trimmed, token: token)
            }

            let (foundUsers, foundArtists) = await (usersTask, artistsTask)
            guard current == generation else {
                return
            }

            let nextUsers = foundUsers ?? []
            if results != nextUsers { results = nextUsers }

            let nextArtists = foundArtists ?? Self.localArtistMatches(query: trimmed, songs: fallbackSongs)
            if artistResults != nextArtists { artistResults = nextArtists }
        } catch {
            guard current == generation, !(error is CancellationError) else {
                return
            }
            if !results.isEmpty { results = [] }
            if !artistResults.isEmpty { artistResults = [] }
        }
        if current == generation, isLoading {
            isLoading = false
        }
    }

    func clear() {
        generation += 1
        if !results.isEmpty { results = [] }
        if !artistResults.isEmpty { artistResults = [] }
        if isLoading { isLoading = false }
    }

    private static func localArtistMatches(query: String, songs: [Song]) -> [ArtistSearchResult] {
        let needle = fold(query)
        guard needle.count >= 2 else { return [] }
        var grouped: [String: (name: String, count: Int, coverId: UUID?, popularity: Int)] = [:]
        for song in songs {
            let lead = ArtistMatching.primary(song.artist)
            guard !lead.isEmpty else { continue }
            let key = fold(lead)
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

    private static func fold(_ value: String) -> String {
        value.folding(options: [.diacriticInsensitive, .caseInsensitive], locale: .current)
            .lowercased()
            .components(separatedBy: CharacterSet.alphanumerics.union(.whitespacesAndNewlines).inverted)
            .joined()
            .split(whereSeparator: { $0.isWhitespace })
            .joined(separator: " ")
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
