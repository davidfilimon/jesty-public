import PhotosUI
import SwiftUI

struct PlaylistDetailView: View {
    let playlist: PlaylistSummary

    @EnvironmentObject private var session: Session
    @EnvironmentObject private var library: LibraryStore
    @EnvironmentObject private var player: PlayerModel
    @EnvironmentObject private var offline: OfflineStore
    @EnvironmentObject private var similar: SimilarStore
    @EnvironmentObject private var share: ShareCoordinator
    @Environment(\.dismiss) private var dismiss

    @State private var details: PlaylistDetails?
    @State private var isLoading = true
    @State private var errorMessage: String?
    @State private var notice: String?
    @State private var coverVersion = 0
    @State private var showCoverPicker = false
    @State private var coverItem: PhotosPickerItem?
    @State private var isUploadingCover = false
    @State private var showAddSongs = false
    @State private var showMembers = false
    @State private var confirmDelete = false
    @State private var confirmLeave = false
    @State private var confirmRemoveCover = false
    @State private var visibilityBusy = false
    @State private var searchText = ""
    @FocusState private var searchFocused: Bool
    @State private var visibleCount = Self.pageSize

    /// A playlist can hold the whole library; render a chunk so the page opens
    /// at once and more rows arrive on request.
    private static let pageSize = 50
    /// Only the first 20 matches are shown while searching, so a large playlist
    /// does not render and filter thousands of rows on every keystroke.
    private static let searchLimit = 20

    private var songs: [Song] {
        details?.songs ?? []
    }

    private var visibleSongs: [Song] {
        Array(displayedSongs.prefix(visibleCount))
    }

    private var displayedSongs: [Song] {
        let query = SongSearch.prepare(searchQuery)
        guard !query.tokens.isEmpty else {
            return songs
        }
        let matches = songs
            .map { (song: $0, score: SongSearch.score(song: $0, query: query)) }
            .filter { $0.score > 0 }
            .sorted { left, right in
                if left.score != right.score { return left.score > right.score }
                return left.song.title.localizedCaseInsensitiveCompare(right.song.title) == .orderedAscending
            }
        return Array(matches.prefix(Self.searchLimit).map { $0.song })
    }

    private var searchQuery: String {
        searchText.trimmingCharacters(in: .whitespacesAndNewlines)
    }

    private var isSearching: Bool {
        !searchQuery.isEmpty
    }

    private var hasCover: Bool {
        details?.hasCover ?? playlist.hasCover
    }

    private var isOwner: Bool {
        (details?.isOwner ?? playlist.isOwner) != false
    }

    private var isPublic: Bool {
        details?.isPublic ?? playlist.isPublic ?? true
    }

    private var subtitle: String {
        var parts: [String] = []
        if playlist.isShared == true {
            parts.append(
                "Shared by \(details?.ownerUsername ?? playlist.ownerUsername ?? "another user")"
            )
        }
        parts.append("\(songs.count) \(songs.count == 1 ? "song" : "songs")")
        if offline.isDownloaded(playlist.id) {
            parts.append("Downloaded")
        }
        if isOwner && !isPublic {
            parts.append("Private")
        }
        return parts.joined(separator: " · ")
    }

    private var downloadTitle: String {
        if let progress = offline.progress, progress.playlistId == playlist.id {
            return "\(progress.done)/\(progress.total)"
        }
        return offline.isDownloaded(playlist.id) ? "Downloaded" : "Download"
    }

    private var downloadIcon: String {
        offline.isDownloaded(playlist.id) ? "checkmark.circle.fill" : "arrow.down.circle"
    }

    var body: some View {
        VStack(spacing: 0) {
            if !isSearching {
                JestyPageHeader(
                    title: playlist.name,
                    subtitle: subtitle,
                    onBack: { dismiss() }
                ) {
                    HStack(spacing: 8) {
                        JestyIconButton(systemName: "plus", help: "Add songs") {
                            showAddSongs = true
                        }
                        if isOwner {
                            JestyIconButton(
                                systemName: isPublic ? "globe" : "lock.fill",
                                help: isPublic ? "Make private" : "Make public"
                            ) {
                                Task { await toggleVisibility() }
                            }
                            .disabled(visibilityBusy)
                            JestyIconButton(systemName: "person.2", help: "People") {
                                showMembers = true
                            }
                            JestyIconButton(systemName: "trash", help: "Delete playlist") {
                                confirmDelete = true
                            }
                        } else {
                            JestyIconButton(
                                systemName: "rectangle.portrait.and.arrow.right",
                                help: "Leave playlist"
                            ) {
                                confirmLeave = true
                            }
                        }
                    }
                }
            }

            if !isLoading && !songs.isEmpty {
                searchBar
            }

            if isSearching {
                Text("Showing up to \(Self.searchLimit) matches. Refine your search.")
                    .font(.caption)
                    .foregroundStyle(Theme.secondary)
                    .padding(.horizontal, 16)
                    .padding(.bottom, 2)
            }

            ScrollView {
                VStack(spacing: 20) {
                    if !isSearching {
                        header
                    }

                    if isLoading {
                        ProgressView()
                            .tint(Theme.accent)
                            .padding(.top, 24)
                    } else if let errorMessage {
                        Text(errorMessage)
                            .font(.footnote)
                            .foregroundStyle(Theme.accent)
                            .multilineTextAlignment(.center)
                    } else if songs.isEmpty {
                        Text("This playlist is empty. Tap + to add songs.")
                            .font(.subheadline)
                            .foregroundStyle(Theme.secondary)
                            .padding(.top, 24)
                    } else if displayedSongs.isEmpty {
                        Text("No songs match “\(searchQuery)”.")
                            .font(.subheadline)
                            .foregroundStyle(Theme.secondary)
                            .padding(.top, 24)
                    } else {
                        songList
                    }

                    if let notice {
                        Text(notice)
                            .font(.footnote)
                            .foregroundStyle(Theme.accent)
                            .multilineTextAlignment(.center)
                    }
                    if let offlineError = offline.errorMessage, offline.progress == nil {
                        Text(offlineError)
                            .font(.footnote)
                            .foregroundStyle(Theme.accent)
                            .multilineTextAlignment(.center)
                    }
                }
                .padding(.horizontal, 16)
                .padding(.top, isSearching ? 2 : 0)
                .padding(.bottom, 24)
            }
            .scrollDismissesKeyboard(.interactively)
            .refreshable {
                await load()
            }
        }
        .background(Theme.background.ignoresSafeArea())
        .toolbar(.hidden, for: .navigationBar)
        .photosPicker(isPresented: $showCoverPicker, selection: $coverItem, matching: .images)
        .onChange(of: coverItem) { _, item in
            guard let item else {
                return
            }
            Task { await uploadCover(item) }
        }
        .onChange(of: searchText) { _, _ in
            visibleCount = Self.pageSize
        }
        .onChange(of: showAddSongs) { _, isShowing in
            if !isShowing {
                Task { await load() }
            }
        }
        .sheet(isPresented: $showAddSongs) {
            AddSongsSheet(playlistId: playlist.id, existingIds: Set(songs.map(\.id)))
                .environmentObject(session)
                .environmentObject(library)
        }
        .sheet(isPresented: $showMembers) {
            PlaylistMembersSheet(playlistId: playlist.id, playlistName: playlist.name)
                .environmentObject(session)
        }
        .alert(
            "Delete \(playlist.name)?",
            isPresented: $confirmDelete
        ) {
            Button("Delete playlist", role: .destructive) {
                Task {
                    if await library.deletePlaylist(playlist, session: session) {
                        offline.removePlaylist(playlist.id)
                        dismiss()
                    }
                }
            }
            Button("Cancel", role: .cancel) {}
        } message: {
            Text("This also removes its downloaded copy from this phone, if there is one.")
        }
        .alert(
            "Remove the playlist cover?",
            isPresented: $confirmRemoveCover
        ) {
            Button("Remove cover", role: .destructive) {
                Task { await removeCover() }
            }
            Button("Cancel", role: .cancel) {}
        } message: {
            Text("The playlist will fall back to the artwork of its first song.")
        }
        .alert(
            "Leave \(playlist.name)?",
            isPresented: $confirmLeave
        ) {
            Button("Leave playlist", role: .destructive) {
                Task {
                    if await library.leavePlaylist(playlist, session: session) {
                        offline.removePlaylist(playlist.id)
                        dismiss()
                    }
                }
            }
            Button("Cancel", role: .cancel) {}
        } message: {
            Text("This also removes its downloaded copy from this phone, if there is one.")
        }
        .task {
            await load()
            // A shared playlist can change on another member's phone while this
            // page stays open; poll it quietly until the view goes away.
            while !Task.isCancelled {
                try? await Task.sleep(for: .seconds(20))
                if Task.isCancelled { break }
                await load()
            }
        }
    }

    private var searchBar: some View {
        HStack(spacing: 10) {
            JestySearchField(
                placeholder: "Search in this playlist",
                text: $searchText,
                isFocused: $searchFocused
            )
            if isSearching {
                Button("Cancel") {
                    searchText = ""
                    searchFocused = false
                }
                .font(.subheadline.weight(.semibold))
                .foregroundStyle(Theme.accent)
                .buttonStyle(.plain)
                .accessibilityLabel("Cancel search")
            }
        }
        .padding(.horizontal, 16)
        .padding(.top, isSearching ? 10 : 2)
        .padding(.bottom, 8)
        .background(Theme.background)
    }

    private var header: some View {
        VStack(spacing: 16) {
            PlaylistArtworkView(
                playlistId: playlist.id,
                hasCover: hasCover,
                size: 190,
                version: coverVersion + Int((details?.updatedAt ?? playlist.updatedAt).timeIntervalSince1970)
            )
            .shadow(color: .black.opacity(0.24), radius: 16, y: 8)
            .padding(.top, 6)

            HStack(spacing: 10) {
                JestyPillButton(
                    title: "Play all",
                    systemImage: "play.fill",
                    disabled: songs.isEmpty,
                    expands: true
                ) {
                    guard let first = songs.first else {
                        return
                    }
                    Task { await player.play(first, in: songs, session: session) }
                }

                JestyPillButton(
                    title: "Shuffle",
                    systemImage: "shuffle",
                    kind: .secondary,
                    disabled: songs.isEmpty,
                    expands: true
                ) {
                    Task { await player.shufflePlay(songs, session: session) }
                }
            }

            // Secondary actions keep fixed slots so the row never jumps sideways
            // when the cover is added or removed.
            HStack(spacing: 10) {
                JestyPillButton(
                    title: downloadTitle,
                    systemImage: downloadIcon,
                    kind: .secondary,
                    busy: offline.isDownloading(playlist.id),
                    disabled: songs.isEmpty || offline.downloadingPlaylistId != nil,
                    iconOnly: true
                ) {
                    offline.clearError()
                    if offline.isDownloaded(playlist.id) {
                        offline.removePlaylist(playlist.id)
                    } else if let details {
                        Task { await offline.download(playlist: details, session: session) }
                    }
                }

                // The server only lets the owner share a playlist, so the button
                // stays off a playlist you were merely invited to.
                if playlist.isOwner ?? true {
                    JestyPillButton(
                        title: "Share",
                        systemImage: "square.and.arrow.up",
                        kind: .secondary,
                        iconOnly: true
                    ) {
                        share.share(.playlist(
                            id: playlist.id,
                            name: playlist.name,
                            cover: songs.first
                        ))
                    }
                }

                JestyPillButton(
                    title: "Change cover",
                    systemImage: "photo",
                    kind: .secondary,
                    busy: isUploadingCover,
                    iconOnly: true
                ) {
                    showCoverPicker = true
                }

                JestyPillButton(
                    title: "Remove cover",
                    systemImage: "trash",
                    kind: .secondary,
                    disabled: !hasCover,
                    iconOnly: true
                ) {
                    confirmRemoveCover = true
                }
                .opacity(hasCover ? 1 : 0)
                .disabled(!hasCover)
                .accessibilityHidden(!hasCover)
            }
        }
    }

    private var songList: some View {
        Group {
            LazyVStack(spacing: 0) {
                ForEach(visibleSongs) { song in
                SongRow(
                    song: song,
                    isCurrent: player.currentSong?.id == song.id,
                    isLiked: library.isLiked(song)
                )
                .contentShape(Rectangle())
                .onTapGesture {
                    Task { await player.play(song, in: songs, session: session) }
                }
                .accessibilityAddTraits(.isButton)
                .songSwipeActions(song)
                .onAppear {
                    // Infinite scroll: the last rendered row pulls the next chunk.
                    if song.id == visibleSongs.last?.id,
                       visibleCount < displayedSongs.count {
                        visibleCount = min(
                            displayedSongs.count,
                            visibleCount + Self.pageSize
                        )
                    }
                }
                .contextMenu {
                    Button {
                        Task { await player.play(song, in: songs, session: session) }
                    } label: {
                        Label("Play", systemImage: "play.fill")
                    }
                    Button {
                        player.playNext(song)
                    } label: {
                        Label("Play next", systemImage: "text.line.first.and.arrowtriangle.forward")
                    }
                    Button {
                        player.addToQueue(song)
                    } label: {
                        Label("Add to queue", systemImage: "text.badge.plus")
                    }
                    Button {
                        similar.open(song, session: session)
                    } label: {
                        Label("Similar songs", systemImage: "sparkles")
                    }
                    Button {
                        Task { await library.toggleLike(song, session: session) }
                    } label: {
                        Label(
                            library.isLiked(song) ? "Remove from liked" : "Like",
                            systemImage: library.isLiked(song) ? "heart.slash" : "heart"
                        )
                    }
                    if !library.playlists.isEmpty {
                        Menu {
                            ForEach(library.playlists) { target in
                                Button(target.name) {
                                    Task {
                                        await library.addToPlaylist(
                                            song,
                                            playlistId: target.id,
                                            session: session
                                        )
                                        await offline.syncPlaylist(target.id, session: session)
                                    }
                                }
                            }
                        } label: {
                            Label("Add to playlist", systemImage: "text.badge.plus")
                        }
                    }
                    Button(role: .destructive) {
                        Task {
                            await library.removeFromPlaylist(
                                playlistId: playlist.id,
                                songId: song.id,
                                session: session
                            )
                            await offline.syncPlaylist(playlist.id, session: session)
                            await load()
                        }
                    } label: {
                        Label("Remove from playlist", systemImage: "minus.circle")
                    }
                }

                Rectangle()
                    .fill(Theme.line)
                    .frame(height: 0.5)
                    .padding(.leading, 60)
            }

        }
    }
}

    private func load() async {
        // A downloaded playlist is already on this device: show its copy now and
        // let the server answer in the background. The page opens at disk speed
        // even on a slow connection, and a playlist that keeps working offline
        // never waits on a request that is going to fail.
        if let saved = offline.playlist(playlist.id) {
            details = saved.details
            errorMessage = nil
        }
        isLoading = details == nil
        do {
            details = try await session.authorized { api, token in
                try await api.playlist(id: playlist.id, token: token)
            }
            errorMessage = nil
        } catch {
            // The downloaded copy is still the playlist: a failed refresh must
            // not replace it with an error.
            if details == nil {
                errorMessage = error.localizedDescription
            }
        }
        isLoading = false
    }

    private func toggleVisibility() async {
        guard !visibilityBusy else {
            return
        }
        visibilityBusy = true
        let next = !isPublic
        if await library.setPlaylistVisibility(playlist, isPublic: next, session: session) {
            await load()
        }
        visibilityBusy = false
    }

    private func uploadCover(_ item: PhotosPickerItem) async {
        isUploadingCover = true
        errorMessage = nil
        notice = nil
        defer {
            isUploadingCover = false
            coverItem = nil
        }
        do {
            guard
                let data = try await item.loadTransferable(type: Data.self),
                let jpeg = ImageUploader.jpeg(from: data)
            else {
                return
            }
            try await session.authorized { api, token in
                try await api.updatePlaylistCover(playlistId: playlist.id, image: jpeg, token: token)
            }
            ArtworkStore.shared.clearPlaylistCover(playlist.id)
            coverVersion += 1
            await load()
            await library.refresh(session: session)
            notice = "Playlist cover updated."
        } catch {
            errorMessage = error.localizedDescription
        }
    }

    private func removeCover() async {
        errorMessage = nil
        notice = nil
        do {
            try await session.authorized { api, token in
                try await api.deletePlaylistCover(playlistId: playlist.id, token: token)
            }
            ArtworkStore.shared.clearPlaylistCover(playlist.id)
            coverVersion += 1
            await load()
            await library.refresh(session: session)
            notice = "Playlist cover removed."
        } catch {
            errorMessage = error.localizedDescription
        }
    }
}

private struct AddSongsSheet: View {
    let playlistId: UUID
    let existingIds: Set<UUID>

    @EnvironmentObject private var session: Session
    @EnvironmentObject private var library: LibraryStore
    @Environment(\.dismiss) private var dismiss

    @State private var search = ""
    @FocusState private var searchFocused: Bool
    @State private var addedIds: Set<UUID> = []
    @State private var busyIds: Set<UUID> = []
    @State private var errorMessage: String?
    @State private var visibleCount = Self.pageSize
    @State private var pagedSongs: [Song] = []
    @State private var pagedTotal = 0
    @State private var pagedHasMore = false
    @State private var pagedPage = 1
    @State private var pagedLoading = false
    @State private var pagedLoaded = false
    @State private var pagedError: String?
    @State private var pagedToken = 0

    private struct PagedKey: Equatable {
        let query: String
        let paged: Bool
        let metaVersion: String
        let version: Int
    }

    private static let pageSize = 50
    /// Searching the sheet shows the first 20 matches only.
    private static let searchLimit = 20

    private var searchQuery: String {
        search.trimmingCharacters(in: .whitespacesAndNewlines)
    }

    private var isSearching: Bool {
        !searchQuery.isEmpty
    }

    private var candidates: [Song] {
        if library.isPaged {
            return pagedSongs.filter { song in
                !existingIds.contains(song.id) || addedIds.contains(song.id)
            }
        }
        let query = SongSearch.prepare(searchQuery)
        let available = library.songs.lazy.filter { song in
            !existingIds.contains(song.id) || addedIds.contains(song.id)
        }
        if query.tokens.isEmpty {
            return Array(available)
        }
        let matches = available
            .map { (song: $0, score: SongSearch.score(song: $0, query: query)) }
            .filter { $0.score > 0 }
            .sorted { left, right in
                if left.score != right.score { return left.score > right.score }
                return left.song.title.localizedCaseInsensitiveCompare(right.song.title) == .orderedAscending
            }
        return Array(matches.prefix(Self.searchLimit).map { $0.song })
    }

    private var visibleCandidates: [Song] {
        if library.isPaged {
            return candidates
        }
        return Array(candidates.prefix(visibleCount))
    }

    var body: some View {
        ZStack {
            Theme.background.ignoresSafeArea()

            VStack(spacing: 0) {
                JestySheetHeader(title: "Add songs", subtitle: "Tap a song to add it") {
                    dismiss()
                }

                HStack(spacing: 10) {
                    JestySearchField(
                        placeholder: "Songs, artists, albums",
                        text: $search,
                        isFocused: $searchFocused
                    )
                    if isSearching {
                        Button("Cancel") {
                            search = ""
                            searchFocused = false
                        }
                        .font(.subheadline.weight(.semibold))
                        .foregroundStyle(Theme.accent)
                        .buttonStyle(.plain)
                        .accessibilityLabel("Cancel search")
                    }
                }
                .padding(.horizontal, 20)
                .padding(.bottom, 8)

                if let errorMessage {
                    Text(errorMessage)
                        .font(.caption)
                        .foregroundStyle(.red)
                        .padding(.horizontal, 20)
                        .padding(.bottom, 4)
                }
                if let pagedError {
                    Text(pagedError)
                        .font(.caption)
                        .foregroundStyle(.red)
                        .padding(.horizontal, 20)
                        .padding(.bottom, 4)
                }

                ScrollView {
                    LazyVStack(spacing: 0) {
                        if library.isPaged && pagedLoading && visibleCandidates.isEmpty {
                            ProgressView()
                                .tint(Theme.accent)
                                .padding(.top, 32)
                        }
                        ForEach(visibleCandidates) { song in
                            Button {
                                add(song)
                            } label: {
                                HStack(spacing: 12) {
                                    ArtworkView(songId: song.id, size: 44)
                                    VStack(alignment: .leading, spacing: 1) {
                                        Text(song.title)
                                            .font(.subheadline.weight(.semibold))
                                            .foregroundStyle(Theme.text)
                                            .lineLimit(1)
                                        Text(song.artist ?? "Unknown artist")
                                            .font(.caption)
                                            .foregroundStyle(Theme.secondary)
                                            .lineLimit(1)
                                    }
                                    Spacer(minLength: 4)
                                    if busyIds.contains(song.id) {
                                        ProgressView().tint(Theme.accent)
                                    } else if addedIds.contains(song.id) {
                                        Image(systemName: "checkmark.circle.fill")
                                            .foregroundStyle(Theme.accent)
                                    } else {
                                        Image(systemName: "plus.circle")
                                            .foregroundStyle(Theme.secondary)
                                    }
                                }
                                .padding(.vertical, 6)
                                .contentShape(Rectangle())
                            }
                            .buttonStyle(.plain)
                            .disabled(busyIds.contains(song.id))
                            .onAppear {
                                // Infinite scroll over the library candidates.
                                if library.isPaged {
                                    if song.id == visibleCandidates.last?.id,
                                       pagedHasMore,
                                       !pagedLoading {
                                        Task { await loadMorePaged() }
                                    }
                                } else if song.id == visibleCandidates.last?.id,
                                   visibleCount < candidates.count {
                                    visibleCount = min(
                                        candidates.count,
                                        visibleCount + Self.pageSize
                                    )
                                }
                            }

                            Rectangle()
                                .fill(Theme.line)
                                .frame(height: 0.5)
                                .padding(.leading, 56)
                        }

                        if library.isPaged {
                            if pagedLoading && !visibleCandidates.isEmpty {
                                ProgressView()
                                    .tint(Theme.accent)
                                    .padding(.vertical, 16)
                            } else if pagedHasMore {
                                Button("Load more songs") {
                                    Task { await loadMorePaged() }
                                }
                                .font(.subheadline.weight(.semibold))
                                .foregroundStyle(Theme.accent)
                                .buttonStyle(.plain)
                                .padding(.vertical, 16)
                            } else if pagedTotal > 0 {
                                Text("Showing all \(pagedTotal) songs")
                                    .font(.caption)
                                    .foregroundStyle(Theme.secondary)
                                    .padding(.vertical, 16)
                            }
                        }
                    }
                    .padding(.horizontal, 20)
                    .padding(.bottom, 24)
                }
                .scrollDismissesKeyboard(.interactively)
            }
        }
        .presentationDragIndicator(.hidden)
        .task(id: PagedKey(
            query: searchQuery,
            paged: library.isPaged,
            metaVersion: library.libraryMeta?.libraryVersion ?? "",
            version: library.songsVersion
        )) {
            pagedToken += 1
            let requestToken = pagedToken
            guard library.isPaged else {
                pagedSongs = []
                pagedTotal = 0
                pagedHasMore = false
                pagedLoaded = false
                pagedError = nil
                pagedLoading = false
                return
            }
            let query = searchQuery
            pagedLoading = true
            pagedError = nil
            defer {
                if requestToken == pagedToken { pagedLoading = false }
            }
            if !query.isEmpty {
                try? await Task.sleep(for: .milliseconds(250))
                guard !Task.isCancelled, requestToken == pagedToken else { return }
            }
            do {
                let result = try await session.authorized { api, token in
                    try await api.songsPage(
                        token: token,
                        page: 1,
                        pageSize: 60,
                        query: query,
                        sort: "title",
                        direction: "asc"
                    )
                }
                guard !Task.isCancelled, requestToken == pagedToken else { return }
                pagedSongs = result.songs
                pagedTotal = result.total
                pagedHasMore = result.hasMore
                pagedPage = result.page
                pagedLoaded = true
            } catch {
                guard requestToken == pagedToken, !(error is CancellationError) else { return }
                pagedError = error.localizedDescription
                pagedSongs = []
                pagedTotal = 0
                pagedHasMore = false
                pagedLoaded = true
            }
        }
        .onChange(of: search) { _, _ in
            visibleCount = Self.pageSize
        }
    }

    private func loadMorePaged() async {
        guard library.isPaged, !pagedLoading, pagedHasMore else { return }
        let requestToken = pagedToken
        pagedLoading = true
        pagedError = nil
        defer {
            if requestToken == pagedToken { pagedLoading = false }
        }
        do {
            let next = try await session.authorized { api, token in
                try await api.songsPage(
                    token: token,
                    page: pagedPage + 1,
                    pageSize: 60,
                    query: searchQuery,
                    sort: "title",
                    direction: "asc"
                )
            }
            guard !Task.isCancelled, requestToken == pagedToken else { return }
            let seen = Set(pagedSongs.map(\.id))
            pagedSongs.append(contentsOf: next.songs.filter { !seen.contains($0.id) })
            pagedTotal = next.total
            pagedHasMore = next.hasMore
            pagedPage = next.page
        } catch {
            guard requestToken == pagedToken, !(error is CancellationError) else { return }
            pagedError = error.localizedDescription
        }
    }

    private func add(_ song: Song) {
        guard !busyIds.contains(song.id), !addedIds.contains(song.id) else {
            return
        }
        busyIds.insert(song.id)
        errorMessage = nil
        Task {
            do {
                try await session.authorized { api, token in
                    try await api.addSongToPlaylist(
                        playlistId: playlistId,
                        songId: song.id,
                        token: token
                    )
                }
                addedIds.insert(song.id)
            } catch {
                errorMessage = error.localizedDescription
            }
            busyIds.remove(song.id)
        }
    }
}

/// Owner-only screen for inviting people to a playlist and removing them.
private struct PlaylistMembersSheet: View {
    let playlistId: UUID
    let playlistName: String

    @EnvironmentObject private var session: Session
    @Environment(\.dismiss) private var dismiss

    @State private var members: [PlaylistMemberInfo] = []
    @State private var username = ""
    @State private var isLoading = true
    @State private var isBusy = false
    @State private var errorMessage: String?
    @State private var notice: String?

    var body: some View {
        ZStack {
            Theme.background.ignoresSafeArea()

            VStack(spacing: 0) {
                JestySheetHeader(title: "People", subtitle: playlistName) {
                    dismiss()
                }

                ScrollView {
                    VStack(alignment: .leading, spacing: 16) {
                        Text("Everyone here can add and remove songs. Only you can manage people.")
                            .font(.caption)
                            .foregroundStyle(Theme.secondary)
                            .fixedSize(horizontal: false, vertical: true)

                        JestyField(
                            label: "Invite by username",
                            placeholder: "username",
                            text: $username,
                            autocapitalization: .never
                        )

                        JestyPillButton(
                            title: "Invite",
                            systemImage: "person.badge.plus",
                            busy: isBusy,
                            disabled: username.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
                        ) {
                            invite()
                        }
                        .frame(maxWidth: .infinity)

                        if let errorMessage {
                            Text(errorMessage)
                                .font(.footnote)
                                .foregroundStyle(.red)
                        }
                        if let notice {
                            Text(notice)
                                .font(.footnote)
                                .foregroundStyle(Theme.accent)
                        }

                        if isLoading {
                            ProgressView()
                                .tint(Theme.accent)
                                .frame(maxWidth: .infinity)
                                .padding(.top, 12)
                        } else {
                            JestySection("In this playlist") {
                                VStack(spacing: 0) {
                                    ForEach(members) { member in
                                        HStack(spacing: 10) {
                                            AvatarView(
                                                userId: member.userId,
                                                hasAvatar: member.hasAvatar,
                                                size: 32
                                            )
                                            VStack(alignment: .leading, spacing: 1) {
                                                Text(member.username)
                                                    .font(.subheadline.weight(.semibold))
                                                    .foregroundStyle(Theme.text)
                                                    .lineLimit(1)
                                                if member.isOwner {
                                                    Text("Owner")
                                                        .font(.caption2)
                                                        .foregroundStyle(Theme.muted)
                                                }
                                            }
                                            Spacer(minLength: 8)
                                            if !member.isOwner {
                                                Button {
                                                    remove(member)
                                                } label: {
                                                    Image(systemName: "person.badge.minus")
                                                        .font(.system(size: 14, weight: .semibold))
                                                        .foregroundStyle(Theme.muted)
                                                        .frame(width: 32, height: 32)
                                                }
                                                .buttonStyle(.plain)
                                                .disabled(isBusy)
                                                .accessibilityLabel("Remove \(member.username)")
                                            }
                                        }
                                        .padding(.vertical, 6)
                                    }
                                }
                            }
                        }
                    }
                    .padding(20)
                }
            }
        }
        .presentationDetents([.medium, .large])
        .presentationDragIndicator(.hidden)
        .task {
            await load()
        }
    }

    private func load() async {
        isLoading = true
        do {
            members = try await session.authorized { api, token in
                try await api.playlistMembers(playlistId: playlistId, token: token)
            }
            errorMessage = nil
        } catch {
            errorMessage = error.localizedDescription
        }
        isLoading = false
    }

    private func invite() {
        let trimmed = username.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty, !isBusy else {
            return
        }
        isBusy = true
        errorMessage = nil
        notice = nil
        Task {
            do {
                try await session.authorized { api, token in
                    try await api.addPlaylistMember(
                        playlistId: playlistId,
                        username: trimmed,
                        token: token
                    )
                }
                username = ""
                notice = "Invited \(trimmed)."
                await load()
            } catch {
                errorMessage = error.localizedDescription
            }
            isBusy = false
        }
    }

    private func remove(_ member: PlaylistMemberInfo) {
        guard !isBusy else {
            return
        }
        isBusy = true
        errorMessage = nil
        notice = nil
        Task {
            do {
                try await session.authorized { api, token in
                    try await api.removePlaylistMember(
                        playlistId: playlistId,
                        memberId: member.userId,
                        token: token
                    )
                }
                members.removeAll { $0.userId == member.userId }
                notice = "Removed \(member.username)."
            } catch {
                errorMessage = error.localizedDescription
            }
            isBusy = false
        }
    }
}
