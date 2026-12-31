import SwiftUI
import UIKit

/// Identifies the artist a sheet should open; used with `sheet(item:)`.
struct ArtistTarget: Identifiable {
    let name: String
    var id: String { name }
}

/// An artist sheet shaped like the album sheet but scaled up: photo, albums in a
/// horizontal shelf and the tracks that artist leads, previewed and then expanded
/// on request so a long discography does not build every row up front.
struct ArtistView: View {
    let artist: String

    @EnvironmentObject private var session: Session
    @EnvironmentObject private var player: PlayerModel
    @EnvironmentObject private var library: LibraryStore
    @EnvironmentObject private var home: HomeStore
    @EnvironmentObject private var share: ShareCoordinator
    @Environment(\.dismiss) private var dismiss

    @State private var profile: ArtistProfile?
    @State private var loading = true
    @State private var errorMessage: String?
    @State private var selectedAlbum: AlbumRecommendation?
    // Whether this artist is kept out of Home and the radio, plus the in-flight
    // state of the toggle so a double tap cannot race itself.
    @State private var blocked = false
    @State private var blockBusy = false
    @State private var blockError: String?
    @State private var pendingDelete: Song?

    private var isAdmin: Bool {
        session.tokens?.role == "admin"
    }

    /// Everything below is computed once when the sheet opens: filtering the whole
    /// library on every render is what made the sheet feel slow.
    @State private var artistSongs: [Song] = []
    @State private var localLibrarySongs: [Song] = []
    @State private var localAlbumList: [LocalAlbum] = []
    @State private var albumCards: [AlbumCard] = []
    @State private var songsExpanded = false

    private static let songPreviewCount = 20

    private struct LocalAlbum {
        let album: String
        let cover: Song
        var count: Int
    }

    private struct AlbumCard: Identifiable {
        let id: String
        let title: String
        let subtitle: String
        let coverUrl: String?
        let link: String?
        let local: LocalAlbum?
    }

    private var previewSongs: [Song] {
        songsExpanded ? artistSongs : Array(artistSongs.prefix(Self.songPreviewCount))
    }

    var body: some View {
        VStack(spacing: 0) {
            JestySheetHeader(title: artist, subtitle: subtitle) {
                dismiss()
            }

            ScrollView {
                VStack(alignment: .leading, spacing: 22) {
                    hero
                        .frame(maxWidth: .infinity)
                        .padding(.horizontal, 20)

                    HStack(spacing: 10) {
                        if !artistSongs.isEmpty {
                            JestyPillButton(title: "Play", systemImage: "play.fill") {
                                if let first = artistSongs.first {
                                    start(first, queue: artistSongs)
                                }
                            }
                            JestyPillButton(
                                title: "Shuffle",
                                systemImage: "shuffle",
                                kind: .secondary
                            ) {
                                shuffle(artistSongs)
                            }
                        }
                        JestyPillButton(
                            title: "Share",
                            systemImage: "square.and.arrow.up",
                            kind: .secondary
                        ) {
                            share.share(.artist(artist))
                        }
                    }
                    .padding(.horizontal, 20)

                    JestyPillButton(
                        title: blocked ? "Show in recommendations" : "Hide from recommendations",
                        systemImage: blocked ? "eye" : "eye.slash",
                        kind: .secondary,
                        busy: blockBusy
                    ) {
                        Task { await toggleBlock() }
                    }
                    .padding(.horizontal, 20)

                    if blocked {
                        Text("This artist won’t appear in your recommendations.")
                            .font(.caption2)
                            .foregroundStyle(Theme.muted)
                            .padding(.horizontal, 20)
                    }
                    if let blockError {
                        Text(blockError)
                            .font(.caption2)
                            .foregroundStyle(Theme.muted)
                            .padding(.horizontal, 20)
                    }

                    if !albumCards.isEmpty {
                        albumsShelf
                    }

                    songsSection
                }
                .padding(.top, 4)
                .padding(.bottom, 28)
            }
        }
        .background(Theme.background.ignoresSafeArea())
        .presentationDetents([.large])
        .presentationDragIndicator(.hidden)
        .task {
            await prepare()
        }
        .sheet(item: $selectedAlbum) { album in
            AlbumDetailView(album: album)
                .environmentObject(session)
                .environmentObject(player)
                .environmentObject(library)
        }
        .alert(
            "Delete \(pendingDelete?.title ?? "song")?",
            isPresented: Binding(
                get: { pendingDelete != nil },
                set: { if !$0 { pendingDelete = nil } }
            )
        ) {
            Button("Delete", role: .destructive) {
                guard let song = pendingDelete else { return }
                pendingDelete = nil
                Task {
                    if await library.deleteSong(song, session: session) {
                        artistSongs.removeAll { $0.id == song.id }
                        let albums = groupAlbums(artistSongs)
                        localAlbumList = albums
                        albumCards = cards(local: albums, deezer: profile?.albums ?? [])
                        if player.currentSong?.id == song.id {
                            player.stop()
                        }
                    }
                }
            }
            Button("Cancel", role: .cancel) {
                pendingDelete = nil
            }
        } message: {
            Text("This permanently deletes the song from the server. This cannot be undone.")
        }
    }

    private var subtitle: String {
        let songCount = artistSongs.count
        let albumCount = localAlbumList.count
        return "\(songCount) \(songCount == 1 ? "song" : "songs") · "
            + "\(albumCount) \(albumCount == 1 ? "album" : "albums") in your library"
    }

    private var hero: some View {
        VStack(spacing: 12) {
            Group {
                if let picture = profile?.pictureUrl, let url = URL(string: picture) {
                    AsyncImage(url: url) { phase in
                        if case .success(let image) = phase {
                            image
                                .resizable()
                                .scaledToFill()
                        } else {
                            photoPlaceholder
                        }
                    }
                } else {
                    photoPlaceholder
                }
            }
            .frame(width: 152, height: 152)
            .clipShape(Circle())
            .overlay(Circle().stroke(Color.white.opacity(0.08), lineWidth: 1))
            .shadow(color: .black.opacity(0.35), radius: 18, y: 8)

            Text(artist)
                .font(.title2.weight(.bold))
                .foregroundStyle(Theme.text)
                .multilineTextAlignment(.center)

            if loading {
                Text("Looking up the artist…")
                    .font(.caption)
                    .foregroundStyle(Theme.muted)
            } else if let errorMessage {
                Text(errorMessage)
                    .font(.caption)
                    .foregroundStyle(Theme.muted)
                    .multilineTextAlignment(.center)
            } else {
                VStack(spacing: 2) {
                    if let fans = profile?.fans, fans > 0 {
                        Text("\(fans.compactCount) fans on Deezer")
                            .font(.caption2)
                            .foregroundStyle(Theme.muted)
                    }
                    if let url = validatedWebURL(profile?.deezerUrl) {
                        Link(destination: url) {
                            Text("Open on Deezer")
                                .font(.caption2.weight(.semibold))
                                .foregroundStyle(Theme.accent)
                        }
                    }
                }
            }
        }
    }

    private var photoPlaceholder: some View {
        Circle()
            .fill(Theme.surface)
            .overlay(
                Image(systemName: "person.fill")
                    .font(.system(size: 48, weight: .semibold))
                    .foregroundStyle(Theme.muted)
            )
    }

    private var albumsShelf: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text("Albums")
                .font(.footnote.weight(.semibold))
                .foregroundStyle(Theme.secondary)
                .textCase(.uppercase)
                .kerning(0.03)
                .padding(.horizontal, 20)

            ScrollView(.horizontal, showsIndicators: false) {
                LazyHStack(alignment: .top, spacing: 14) {
                    ForEach(albumCards) { card in
                        albumCard(card)
                    }
                }
                .padding(.horizontal, 20)
            }
        }
    }

    private func albumCard(_ card: AlbumCard) -> some View {
        Button {
            if let local = card.local {
                Task { @MainActor in
                    selectedAlbum = await library.albumRecommendation(
                        for: local.cover,
                        session: session
                    )
                }
            } else if let url = validatedWebURL(card.link) {
                UIApplication.shared.open(url)
            }
        } label: {
            VStack(alignment: .leading, spacing: 6) {
                Group {
                    if let local = card.local {
                        ArtworkView(songId: local.cover.id, size: 140)
                    } else if let cover = card.coverUrl, let url = URL(string: cover) {
                        AsyncImage(url: url) { phase in
                            if case .success(let image) = phase {
                                image
                                    .resizable()
                                    .scaledToFill()
                            } else {
                                RoundedRectangle(cornerRadius: 12, style: .continuous)
                                    .fill(Theme.surface)
                            }
                        }
                        .frame(width: 140, height: 140)
                        .clipShape(RoundedRectangle(cornerRadius: 12, style: .continuous))
                    } else {
                        RoundedRectangle(cornerRadius: 12, style: .continuous)
                            .fill(Theme.surface)
                            .frame(width: 140, height: 140)
                            .overlay(
                                Image(systemName: "music.note")
                                    .font(.system(size: 26, weight: .semibold))
                                    .foregroundStyle(Theme.muted)
                            )
                    }
                }
                .opacity(card.local == nil ? 0.72 : 1)

                Text(card.title)
                    .font(.caption.weight(.semibold))
                    .foregroundStyle(Theme.text)
                    .lineLimit(1)
                Text(card.subtitle)
                    .font(.caption2)
                    .foregroundStyle(card.local == nil ? Theme.muted : Theme.accent)
                    .lineLimit(1)
            }
            .frame(width: 140, alignment: .leading)
        }
        .buttonStyle(.plain)
        .disabled(card.local == nil && card.link == nil)
        .accessibilityLabel("\(card.title), \(card.subtitle)")
    }

    @ViewBuilder
    private var songsSection: some View {
        VStack(alignment: .leading, spacing: 8) {
            Text("Songs")
                .font(.footnote.weight(.semibold))
                .foregroundStyle(Theme.secondary)
                .textCase(.uppercase)
                .kerning(0.03)
                .padding(.horizontal, 20)

            if artistSongs.isEmpty {
                Text("No songs led by this artist are in your library yet.")
                    .font(.caption)
                    .foregroundStyle(Theme.muted)
                    .padding(.horizontal, 20)
            } else {
                LazyVStack(spacing: 0) {
                    ForEach(Array(previewSongs.enumerated()), id: \.element.id) { index, song in
                        songRow(song, index: index, queue: artistSongs)
                        if index < previewSongs.count - 1 {
                            Rectangle()
                                .fill(Theme.line)
                                .frame(height: 0.5)
                                .padding(.leading, 76)
                        }
                    }
                }
                .padding(.horizontal, 20)

                if !songsExpanded && artistSongs.count > Self.songPreviewCount {
                    Button {
                        songsExpanded = true
                    } label: {
                        Text("Show all \(artistSongs.count) songs")
                            .font(.subheadline.weight(.semibold))
                            .foregroundStyle(Theme.accent)
                            .frame(maxWidth: .infinity)
                            .padding(.vertical, 10)
                    }
                    .buttonStyle(.plain)
                }
            }
        }
    }

    private func songRow(_ song: Song, index: Int, queue: [Song]) -> some View {
        HStack(spacing: 12) {
            Text("\(index + 1)")
                .font(.caption.monospacedDigit())
                .foregroundStyle(Theme.muted)
                .frame(width: 20, alignment: .trailing)
            ArtworkView(songId: song.id, size: 44)
            VStack(alignment: .leading, spacing: 1) {
                Text(song.title)
                    .font(.subheadline.weight(.semibold))
                    .foregroundStyle(player.currentSong?.id == song.id ? Theme.accent : Theme.text)
                    .lineLimit(1)
                Text(rowSubtitle(song))
                    .font(.caption)
                    .foregroundStyle(Theme.secondary)
                    .lineLimit(1)
            }
            Spacer(minLength: 4)
            if let popularity = song.externalPopularity, popularity > 0 {
                Text(popularity.compactCount)
                    .font(.caption2.monospacedDigit())
                    .foregroundStyle(Theme.muted)
                    .accessibilityLabel("Deezer popularity \(popularity)")
            }
            if let seconds = song.durationSeconds {
                Text(durationText(Double(seconds)))
                    .font(.caption2.monospacedDigit())
                    .foregroundStyle(Theme.muted)
            }
        }
        .padding(.vertical, 7)
        .contentShape(Rectangle())
        .onTapGesture {
            start(song, queue: queue)
        }
        .accessibilityAddTraits(.isButton)
        .songSwipeActions(song)
        .contextMenu {
            SongContextMenuContent(
                song: song,
                queue: queue,
                session: session,
                library: library,
                player: player,
                onDelete: isAdmin ? { pendingDelete = song } : nil
            )
        }
    }

    /// The album plus any guests, so a feature is visible without becoming a page.
    private func rowSubtitle(_ song: Song) -> String {
        var parts: [String] = []
        if let album = song.album, !album.isEmpty {
            parts.append(album)
        }
        let features = Array(ArtistMatching.names(song.artist).dropFirst())
        if !features.isEmpty {
            parts.append("feat. " + features.joined(separator: ", "))
        }
        return parts.joined(separator: " · ")
    }

    private func prepare() async {
        // One pass over the library, kept in state so scrolling and the profile
        // arriving later do not recompute it.
        var source = library.songs
        if library.isPaged {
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
                        artist: artist
                    )
                }
                guard let result else { break }
                collected.append(contentsOf: result.songs)
                if !result.hasMore { break }
                page = result.page + 1
            }
            source = collected
        }
        localLibrarySongs = source
        let songs = source
            .filter { ArtistMatching.isLead($0.artist, artist: artist) }
            .sorted { left, right in
                let leftRank = left.externalPopularity ?? -1
                let rightRank = right.externalPopularity ?? -1
                if leftRank != rightRank {
                    return leftRank > rightRank
                }
                let leftAlbum = left.album ?? ""
                let rightAlbum = right.album ?? ""
                if leftAlbum.localizedCaseInsensitiveCompare(rightAlbum) != .orderedSame {
                    return leftAlbum.localizedCaseInsensitiveCompare(rightAlbum) == .orderedAscending
                }
                return left.filePath.localizedCaseInsensitiveCompare(right.filePath) == .orderedAscending
            }
        let albums = groupAlbums(songs)
        artistSongs = songs
        localAlbumList = albums
        albumCards = cards(local: albums, deezer: [])

        await loadProfile()
        albumCards = cards(local: albums, deezer: profile?.albums ?? [])
        await loadBlockState()
    }

    private func groupAlbums(_ songs: [Song]) -> [LocalAlbum] {
        var groups: [String: LocalAlbum] = [:]
        for song in songs {
            let album = song.album?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
            guard !album.isEmpty else { continue }
            let key = ArtistMatching.key(album)
            if var existing = groups[key] {
                existing.count += 1
                groups[key] = existing
            } else {
                groups[key] = LocalAlbum(album: album, cover: song, count: 1)
            }
        }
        return groups.values.sorted {
            $0.album.localizedCaseInsensitiveCompare($1.album) == .orderedAscending
        }
    }

    private func cards(local: [LocalAlbum], deezer: [ArtistAlbumInfo]) -> [AlbumCard] {
        var used = Set<String>()
        var result: [AlbumCard] = []

        for album in local {
            used.insert(ArtistMatching.key(album.album))
            result.append(AlbumCard(
                id: "local-\(ArtistMatching.key(album.album))",
                title: album.album,
                subtitle: "\(album.count) \(album.count == 1 ? "song" : "songs") · in your library",
                coverUrl: nil,
                link: nil,
                local: album
            ))
        }

        for album in deezer {
            let key = ArtistMatching.key(album.title)
            guard !used.contains(key) else { continue }
            used.insert(key)
            result.append(AlbumCard(
                id: "deezer-\(album.id)",
                title: album.title,
                subtitle: [album.year, album.typeLabel].compactMap { $0 }.joined(separator: " · "),
                coverUrl: album.coverUrl,
                link: album.link,
                local: nil
            ))
        }

        return result
    }

    private func loadProfile() async {
        guard session.api != nil, session.tokens != nil else {
            loading = false
            return
        }

        loading = true
        do {
            profile = try await session.authorized { api, token in
                try await api.artist(name: artist, token: token)
            }
            errorMessage = nil
        } catch {
            errorMessage = "Deezer could not be reached, so only your library is shown."
        }
        loading = false
    }

    private func loadBlockState() async {
        do {
            let names = try await session.authorized { api, token in
                try await api.blockedArtists(token: token)
            }
            let key = ArtistMatching.key(artist)
            blocked = names.contains { ArtistMatching.key($0) == key }
        } catch {
            // The button keeps its default "hide" state; pressing it still works.
        }
    }

    private func toggleBlock() async {
        guard !blockBusy else { return }
        blockBusy = true
        blockError = nil
        let next = !blocked
        do {
            _ = try await session.authorized { api, token in
                if next {
                    try await api.blockArtist(artist, token: token)
                } else {
                    try await api.unblockArtist(artist, token: token)
                }
            }
            blocked = next
            // Blocking an artist removes its tracks from Home and the radio.
            home.markStale()
        } catch {
            blockError = error.localizedDescription
        }
        blockBusy = false
    }

    private func start(_ song: Song, queue: [Song]) {
        Task {
            await player.play(song, in: queue, session: session)
            dismiss()
        }
    }

    private func shuffle(_ queue: [Song]) {
        Task {
            await player.shufflePlay(queue, session: session)
            dismiss()
        }
    }

    private func durationText(_ seconds: Double) -> String {
        let total = max(0, Int(seconds.rounded()))
        return "\(total / 60):\(String(format: "%02d", total % 60))"
    }
}
