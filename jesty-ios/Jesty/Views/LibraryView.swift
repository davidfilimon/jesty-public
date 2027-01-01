import SwiftUI

struct LibraryView: View {
    private enum SortField: String, CaseIterable, Identifiable, Hashable {
        case title = "Title"
        case artist = "Artist"
        case album = "Album"
        case added = "Recently added"

        var id: String { rawValue }

        var apiKey: String {
            switch self {
            case .title: return "title"
            case .artist: return "artist"
            case .album: return "album"
            case .added: return "added"
            }
        }
    }

    @EnvironmentObject private var session: Session
    @EnvironmentObject private var library: LibraryStore
    @EnvironmentObject private var player: PlayerModel
    @Environment(\.scenePhase) private var scenePhase

    @State private var search = ""
    @FocusState private var searchFocused: Bool
    @StateObject private var accountSearch = UserSearchModel()
    @State private var selectedAccount: UserSearchResult?
    @State private var selectedArtist: ArtistSearchResult?
    @State private var showLikedOnly = false
    @State private var sortField: SortField = .title
    @State private var sortAscending = true
    @State private var pendingDelete: Song?
    @State private var account: AccountProfile?
    @State private var showProfile = false
    @State private var avatarVersion = 0
    @State private var selectedAlbum: AlbumRecommendation?
    @State private var visibleCount = Self.pageSize
    @State private var displayedSongs: [Song] = []
    @State private var filteredOnce = false
    @State private var pagedSongs: [Song] = []
    @State private var pagedTotal = 0
    @State private var pagedHasMore = false
    @State private var pagedPage = 1
    @State private var pagedLoading = false
    @State private var pagedLoaded = false
    @State private var pagedError: String?
    @State private var pagedReloadNonce = 0
    @State private var pagedToken = 0
    @State private var pagedSearchCache = SearchCache()
    @State private var pagedSearchCacheVersion: String?
    @State private var pagedSearchBase: PagedSearchBase?

    private struct SearchFilterKey: Equatable {
        let query: String
        let likedOnly: Bool
        let sortField: SortField
        let ascending: Bool
        let version: Int
        let likedVersion: Int
        let paged: Bool
        let metaVersion: String
    }

    private struct PagedKey: Equatable {
        let query: String
        let likedOnly: Bool
        let sortField: SortField
        let ascending: Bool
        let paged: Bool
        let metaVersion: String
        let reload: Int
        let likedVersion: Int
    }

    /// The last unified-search answer shown for a paged query; prefix narrowing
    /// filters it while the next request is in flight.
    private struct PagedSearchBase {
        let query: String
        let response: UnifiedSearchResponse
    }

    /// A phone renders only one chunk at a time: a 3000-song library otherwise
    /// builds thousands of rows (and artwork requests) before the first frame.
    private static let pageSize = 50
    /// A search should stay instant even in a huge library; only the first 20
    /// matches are shown and sorted.
    nonisolated private static let searchLimit = 20

    private var isAdmin: Bool {
        session.tokens?.role == "admin"
    }

    private var searchQuery: String {
        search.trimmingCharacters(in: .whitespacesAndNewlines)
    }

    private var isSearching: Bool {
        !searchQuery.isEmpty
    }

    private var collectionSongs: [Song] {
        if library.isPaged {
            return pagedSongs
        }
        return showLikedOnly
            ? library.songs.filter { library.likedSongIds.contains($0.id) }
            : library.songs
    }

    private var activeTotal: Int {
        library.isPaged ? pagedTotal : displayedSongs.count
    }

    private var visibleSongs: [Song] {
        if library.isPaged {
            return pagedSongs
        }
        return Array(displayedSongs.prefix(visibleCount))
    }

    private var hasAccountResults: Bool {
        !accountSearch.results.isEmpty || !accountSearch.artistResults.isEmpty
    }

    /// The library stamp the cached suggestions and paged search answers belong
    /// to; a reload or a library mutation drops both caches.
    private var searchLibraryVersion: String {
        "\(library.libraryMeta?.libraryVersion ?? "")|\(library.songsVersion)"
    }

    /// Paged search answers also depend on the liked set and on a manual
    /// refresh (which bumps `pagedReloadNonce`).
    private var pagedSearchStamp: String {
        "\(searchLibraryVersion)|\(showLikedOnly ? library.likedVersion : 0)|\(pagedReloadNonce)"
    }

    /// Filters and sorts the pre-normalised search index away from the main
    /// thread. The view stores only the result, so a keystroke never re-scans
    /// and re-sorts thousands of songs on the rendering thread.
    nonisolated private static func filterLibrary(
        entries: [SongSearchEntry],
        likedIds: Set<UUID>,
        likedOnly: Bool,
        query: String,
        sortField: SortField,
        ascending: Bool
    ) -> [Song] {
        var matches: [SongSearchEntry] = []
        if query.isEmpty {
            for entry in entries where !likedOnly || likedIds.contains(entry.song.id) {
                matches.append(entry)
            }
        } else {
            let search = SongSearch.prepare(query)
            matches = entries
                .filter { !likedOnly || likedIds.contains($0.song.id) }
                .map { (entry: $0, score: SongSearch.score($0, query: search)) }
                .filter { $0.score > 0 }
                .sorted { left, right in
                    if left.score != right.score { return left.score > right.score }
                    let leftPopularity = left.entry.song.externalPopularity ?? -1
                    let rightPopularity = right.entry.song.externalPopularity ?? -1
                    if leftPopularity != rightPopularity {
                        return leftPopularity > rightPopularity
                    }
                    return left.entry.song.title.localizedCaseInsensitiveCompare(right.entry.song.title) == .orderedAscending
                }
                .prefix(searchLimit)
                .map { $0.entry }
        }

        if query.isEmpty && sortField == .title && ascending {
            // LibraryStore already holds the songs sorted by title.
            return matches.map(\.song)
        }
        if !query.isEmpty {
            return matches.map(\.song)
        }

        matches.sort { left, right in
            let comparison: ComparisonResult
            switch sortField {
            case .title:
                comparison = left.song.title.localizedCaseInsensitiveCompare(right.song.title)
            case .artist:
                comparison = (left.song.artist ?? "").localizedCaseInsensitiveCompare(right.song.artist ?? "")
            case .album:
                comparison = (left.song.album ?? "").localizedCaseInsensitiveCompare(right.song.album ?? "")
            case .added:
                comparison = left.song.indexedAt.compare(right.song.indexedAt)
            }
            let ordered = comparison == .orderedSame
                ? left.song.title.localizedCaseInsensitiveCompare(right.song.title)
                : comparison
            return ascending ? ordered == .orderedAscending : ordered == .orderedDescending
        }
        return matches.map(\.song)
    }

    var body: some View {
        NavigationStack {
            VStack(spacing: 0) {
                if !isSearching {
                    header
                }

                searchBar

                if isSearching {
                    Text("Showing up to \(Self.searchLimit) matches. Refine your search.")
                        .font(.caption)
                        .foregroundStyle(Theme.secondary)
                        .padding(.horizontal, 16)
                        .padding(.bottom, 2)
                }

                if library.isOffline {
                    Text("Offline — showing the last library on this phone. Downloaded playlists still play.")
                        .font(.caption)
                        .foregroundStyle(Theme.secondary)
                        .multilineTextAlignment(.center)
                        .padding(.horizontal, 16)
                        .padding(.bottom, 8)
                }

                if let error = library.actionError {
                    banner(error, color: .red)
                }
                if let error = pagedError {
                    banner(error, color: .red)
                }
                if let notice = library.actionNotice {
                    banner(notice, color: Theme.accent)
                }

                content
            }
            .task(id: SearchFilterKey(
                query: searchQuery,
                likedOnly: showLikedOnly,
                sortField: sortField,
                ascending: sortAscending,
                version: library.songsVersion,
                likedVersion: showLikedOnly ? library.likedVersion : 0,
                paged: library.isPaged,
                metaVersion: library.libraryMeta?.libraryVersion ?? ""
            )) {
                guard !library.isPaged else { return }
                let query = searchQuery
                let entries = library.searchEntries
                let likedIds = library.likedSongIds
                let likedOnly = showLikedOnly
                let field = sortField
                let ascending = sortAscending
                if !query.isEmpty {
                    try? await Task.sleep(for: .milliseconds(70))
                    if Task.isCancelled { return }
                }
                let result = await Task.detached(priority: .userInitiated) {
                    Self.filterLibrary(
                        entries: entries,
                        likedIds: likedIds,
                        likedOnly: likedOnly,
                        query: query,
                        sortField: field,
                        ascending: ascending
                    )
                }.value
                guard !Task.isCancelled else { return }
                displayedSongs = result
                filteredOnce = true
            }
            .task(id: PagedKey(
                query: searchQuery,
                likedOnly: showLikedOnly,
                sortField: sortField,
                ascending: sortAscending,
                paged: library.isPaged,
                metaVersion: library.libraryMeta?.libraryVersion ?? "",
                reload: pagedReloadNonce,
                likedVersion: showLikedOnly ? library.likedVersion : 0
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
                let likedOnly = showLikedOnly
                let field = sortField
                let ascending = sortAscending
                pagedLoading = true
                pagedError = nil
                defer {
                    if requestToken == pagedToken { pagedLoading = false }
                }
                if !query.isEmpty {
                    await searchPaged(
                        query: query,
                        likedOnly: likedOnly,
                        requestToken: requestToken
                    )
                    return
                }
                do {
                    let result = try await session.authorized { api, token in
                        let usePopularity = !query.isEmpty && field == .title && ascending
                        return try await api.songsPage(
                            token: token,
                            page: 1,
                            pageSize: 60,
                            query: query,
                            sort: usePopularity ? "popularity" : field.apiKey,
                            direction: usePopularity ? "desc" : (ascending ? "asc" : "desc"),
                            likedOnly: likedOnly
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
            .background(Theme.background.ignoresSafeArea())
            .toolbar(.hidden, for: .navigationBar)
            .sheet(isPresented: $showProfile) {
                ProfileView {
                    avatarVersion += 1
                    Task { await loadAccount() }
                }
                .environmentObject(session)
            }
            .onChange(of: showProfile) { _, isShowing in
                if !isShowing {
                    Task { await loadAccount() }
                }
            }
            .onChange(of: scenePhase) { _, phase in
                if phase == .active {
                    Task { await loadAccount() }
                }
            }
            .alert(
                "Delete \(pendingDelete?.title ?? "song")?",
                isPresented: Binding(
                    get: { pendingDelete != nil },
                    set: { if !$0 { pendingDelete = nil } }
                )
            ) {
                Button("Delete", role: .destructive) {
                    guard let song = pendingDelete else {
                        return
                    }
                    pendingDelete = nil
                    Task {
                        if await library.deleteSong(song, session: session) {
                            if library.isPaged {
                                pagedSongs.removeAll { $0.id == song.id }
                                pagedTotal = max(0, pagedTotal - 1)
                                await reloadPagedAfterMutation()
                            }
                            if player.currentSong?.id == song.id {
                                player.stop()
                            }
                        }
                    }
                }
                Button("Cancel", role: .cancel) {
                    pendingDelete = nil
                }
            }
            .task {
                await library.loadIfNeeded(session: session)
                await loadAccount()
            }
            .task(id: UserSearchTaskKey(
                query: searchQuery,
                libraryVersion: searchLibraryVersion
            )) {
                await accountSearch.search(
                    query: searchQuery,
                    session: session,
                    fallbackSongs: library.songs,
                    libraryVersion: searchLibraryVersion
                )
            }
            .sheet(item: $selectedAccount) { account in
                PublicProfileSheet(result: account)
                    .environmentObject(session)
            }
            .sheet(item: $selectedArtist) { artist in
                NavigationStack {
                    ArtistView(artist: artist.name)
                }
            }
            .sheet(item: $selectedAlbum) { album in
                AlbumDetailView(album: album)
                    .environmentObject(session)
                    .environmentObject(player)
                    .environmentObject(library)
            }
        }
    }

    private var searchBar: some View {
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
        .padding(.horizontal, 16)
        .padding(.top, isSearching ? 10 : 2)
        .padding(.bottom, 8)
        .background(Theme.background)
    }

    private var header: some View {
        JestyPageHeader(
            title: "Library",
            subtitle: "\(activeTotal) \(activeTotal == 1 ? "song" : "songs")"
        ) {
            HStack(spacing: 8) {
                JestyIconButton(
                    systemName: showLikedOnly ? "heart.fill" : "heart",
                    help: showLikedOnly ? "Show all songs" : "Show liked songs",
                    highlighted: showLikedOnly
                ) {
                    showLikedOnly.toggle()
                }

                sortMenu

                JestyIconButton(systemName: "arrow.clockwise", help: "Refresh") {
                    Task {
                        await library.refresh(session: session)
                        pagedReloadNonce += 1
                    }
                }

                JestyPartyButton()

                Button {
                    showProfile = true
                } label: {
                    AvatarView(
                        userId: session.tokens?.userId ?? UUID(),
                        hasAvatar: account?.hasAvatar ?? true,
                        size: 36
                    )
                    .id(avatarVersion)
                }
                .buttonStyle(.plain)
                .accessibilityLabel("Open profile")
            }
        }
    }

    private var sortMenu: some View {
        Menu {
            Picker("Sort by", selection: $sortField) {
                ForEach(SortField.allCases) { field in
                    Text(field.rawValue).tag(field)
                }
            }
            Button {
                sortAscending.toggle()
            } label: {
                Label(
                    sortAscending ? "Descending" : "Ascending",
                    systemImage: sortAscending ? "arrow.down" : "arrow.up"
                )
            }
        } label: {
            Image(systemName: "arrow.up.arrow.down")
                .font(.system(size: 15, weight: .semibold))
                .foregroundStyle(Theme.text)
                .frame(width: 36, height: 36)
                .background(Circle().fill(Theme.surface))
                .overlay(Circle().stroke(Theme.line, lineWidth: 0.5))
        }
    }

    @ViewBuilder
    private var content: some View {
        if library.isPaged && (!pagedLoaded || (pagedLoading && pagedSongs.isEmpty))
            && !hasAccountResults {
            ProgressView()
                .tint(Theme.accent)
                .frame(maxWidth: .infinity, maxHeight: .infinity)
        } else if library.isPaged && pagedSongs.isEmpty && !hasAccountResults {
            if let error = pagedError {
                EmptyStateView(
                    icon: "wifi.exclamationmark",
                    title: "Could not load your library",
                    message: error
                )
                .frame(maxHeight: .infinity)
            } else {
                EmptyStateView(
                    icon: "music.note",
                    title: showLikedOnly ? "No liked songs yet" : "No matching songs",
                    message: searchQuery.isEmpty
                        ? "Add songs from the Home tab and they will show up here."
                        : "Try another title, artist, album, or folder."
                )
                .frame(maxHeight: .infinity)
            }
        } else if !library.isPaged && library.songs.isEmpty {
            if library.isLoading {
                ProgressView()
                    .tint(Theme.accent)
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else if let error = library.errorMessage {
                EmptyStateView(
                    icon: "wifi.exclamationmark",
                    title: "Could not load your library",
                    message: error
                )
                .frame(maxHeight: .infinity)
            } else {
                EmptyStateView(
                    icon: "music.note",
                    title: "Your library is empty",
                    message: "Add songs from the Home tab and they will show up here."
                )
                .frame(maxHeight: .infinity)
            }
        } else {
            ScrollView {
                LazyVStack(spacing: 0) {
                    if !accountSearch.results.isEmpty {
                        AccountSearchSection(results: accountSearch.results) { account in
                            selectAccount(account)
                        }
                        .padding(.vertical, 8)

                        Rectangle()
                            .fill(Theme.line)
                            .frame(height: 0.5)
                    }

                    if !accountSearch.artistResults.isEmpty {
                        ArtistSearchSection(results: accountSearch.artistResults) { artist in
                            selectArtist(artist)
                        }
                        .padding(.vertical, 8)

                        Rectangle()
                            .fill(Theme.line)
                            .frame(height: 0.5)
                    }

                    if !library.isPaged && !filteredOnce {
                        ProgressView()
                            .tint(Theme.accent)
                            .frame(maxWidth: .infinity)
                            .padding(.top, 40)
                    } else if visibleSongs.isEmpty {
                        if accountSearch.results.isEmpty && accountSearch.artistResults.isEmpty {
                            Text(showLikedOnly ? "No liked songs yet" : "No matching songs")
                                .font(.subheadline)
                                .foregroundStyle(Theme.secondary)
                                .padding(.top, 40)
                        }
                    } else {
                        ForEach(visibleSongs) { song in
                            HStack(spacing: 6) {
                                SongRow(
                                    song: song,
                                    isCurrent: player.currentSong?.id == song.id,
                                    isLiked: library.isLiked(song)
                                )
                                .contentShape(Rectangle())
                                .onTapGesture {
                                    Task {
                                        // Tapping one row starts the collection lazily:
                                        // the next tracks follow the radio tail instead of
                                        // queueing the whole library or every liked song.
                                        await player.play(
                                            song,
                                            in: [song],
                                            session: session,
                                            radioSource: collectionSongs
                                        )
                                    }
                                }
                                .contextMenu {
                                    songMenu(for: song)
                                }
                                .accessibilityAddTraits(.isButton)

                                // A visible menu makes Play next / Add to queue reachable
                                // even when the long-press context menu is unreliable.
                                Menu {
                                    songMenu(for: song)
                                } label: {
                                    Image(systemName: "ellipsis")
                                        .font(.system(size: 16, weight: .semibold))
                                        .foregroundStyle(Theme.secondary)
                                        .frame(width: 34, height: 44)
                                        .contentShape(Rectangle())
                                }
                                .buttonStyle(.plain)
                                .accessibilityLabel("More actions for \(song.title)")
                            }
                            .songSwipeActions(song)
                            .onAppear {
                                // Infinite scroll: reaching the last rendered row adds
                                // the next chunk, so a long library keeps loading as
                                // the listener reaches it.
                                if library.isPaged {
                                    if song.id == pagedSongs.last?.id,
                                       pagedHasMore,
                                       !pagedLoading,
                                       pagedError == nil {
                                        Task {
                                            await loadMorePaged(
                                                query: searchQuery,
                                                likedOnly: showLikedOnly,
                                                field: sortField,
                                                ascending: sortAscending
                                            )
                                        }
                                    }
                                } else if song.id == visibleSongs.last?.id,
                                   visibleCount < displayedSongs.count {
                                    visibleCount = min(
                                        displayedSongs.count,
                                        visibleCount + Self.pageSize
                                    )
                                }
                            }

                            Rectangle()
                                .fill(Theme.line)
                                .frame(height: 0.5)
                                .padding(.leading, 60)
                        }

                        if library.isPaged {
                            if pagedLoading {
                                ProgressView()
                                    .tint(Theme.accent)
                                    .padding(.vertical, 16)
                            } else if pagedHasMore {
                                Button("Load more songs") {
                                    Task {
                                        await loadMorePaged(
                                            query: searchQuery,
                                            likedOnly: showLikedOnly,
                                            field: sortField,
                                            ascending: sortAscending
                                        )
                                    }
                                }
                                .font(.subheadline.weight(.semibold))
                                .foregroundStyle(Theme.accent)
                                .buttonStyle(.plain)
                                .padding(.vertical, 16)
                            } else if pagedTotal > 0 && !isSearching {
                                Text("Showing all \(pagedTotal) songs")
                                    .font(.caption)
                                    .foregroundStyle(Theme.secondary)
                                    .padding(.vertical, 16)
                            }
                        }
                    }
                }
            }
            .padding(.horizontal, 16)
            .padding(.bottom, 24)
            .onChange(of: search) { _, _ in
                visibleCount = Self.pageSize
            }
            .onChange(of: showLikedOnly) { _, _ in
                visibleCount = Self.pageSize
            }
            .onChange(of: library.songs.count) { _, _ in
                visibleCount = Self.pageSize
            }
        }
    }

    private func selectAccount(_ account: UserSearchResult) {
        search = ""
        searchFocused = false
        selectedAccount = account
    }

    private func selectArtist(_ artist: ArtistSearchResult) {
        search = ""
        searchFocused = false
        selectedArtist = artist
    }

    @ViewBuilder
    private func songMenu(for song: Song) -> some View {
        SongContextMenuContent(
            song: song,
            // The menu's Play starts the collection lazily, matching the row
            // tap, instead of queueing the whole library or every liked song.
            queue: [song],
            session: session,
            library: library,
            player: player,
            radioSource: collectionSongs,
            onOpenAlbum: { tapped in
                Task { @MainActor in
                    selectedAlbum = await library.albumRecommendation(
                        for: tapped,
                        session: session
                    )
                }
            },
            onDelete: isAdmin ? { pendingDelete = song } : nil
        )
    }

    private func banner(_ text: String, color: Color) -> some View {
        Text(text)
            .font(.caption)
            .foregroundStyle(color)
            .frame(maxWidth: .infinity, alignment: .leading)
            .padding(.horizontal, 16)
            .padding(.vertical, 4)
    }

    /// Searches a paged library on the server's unified endpoint: 75 ms debounce,
    /// LRU cache, prefix narrowing and stale-while-revalidate, so typing never
    /// blanks or flashes the list.
    private func searchPaged(query: String, likedOnly: Bool, requestToken: Int) async {
        let stamp = pagedSearchStamp
        if stamp != pagedSearchCacheVersion {
            pagedSearchCacheVersion = stamp
            pagedSearchCache.removeAll()
            pagedSearchBase = nil
        }

        let key = SearchCache.key(query: query, likedOnly: likedOnly)
        if let hit = pagedSearchCache.value(for: key) {
            pagedSearchBase = PagedSearchBase(query: query, response: hit)
            applyPagedSearch(hit)
            return
        }

        // Prefix narrowing: filter the last answer locally so the longer query
        // updates the list on the same frame. Nothing to narrow means the rows
        // already on screen stay while the request runs.
        if let base = pagedSearchBase,
           SearchNarrowing.extends(query, from: base.query) {
            let songs = SearchNarrowing.songs(base.response.songs, matching: query)
            if !songs.isEmpty, songs != pagedSongs {
                pagedSongs = songs
                pagedTotal = songs.count
            }
        }

        try? await Task.sleep(for: .milliseconds(75))
        guard !Task.isCancelled, requestToken == pagedToken else { return }
        do {
            let result = try await session.authorized { api, token in
                try await api.searchLibrary(
                    query: query,
                    limit: Self.searchLimit,
                    likedOnly: likedOnly,
                    token: token
                )
            }
            guard !Task.isCancelled, requestToken == pagedToken else { return }
            pagedSearchCache.insert(result, for: key)
            pagedSearchBase = PagedSearchBase(query: query, response: result)
            applyPagedSearch(result)
        } catch {
            guard requestToken == pagedToken, !(error is CancellationError) else { return }
            // Stale-while-revalidate: a failed search keeps the rows already on
            // screen; the error only surfaces when there is nothing to show.
            if pagedSongs.isEmpty {
                pagedError = error.localizedDescription
            }
        }
    }

    /// Shows a ranked search answer. The endpoint returns a single relevance
    /// window, so search results never page: infinite scroll stays off.
    private func applyPagedSearch(_ response: UnifiedSearchResponse) {
        if pagedSongs != response.songs { pagedSongs = response.songs }
        pagedTotal = response.songs.count
        pagedHasMore = false
        pagedPage = 1
        pagedLoaded = true
        pagedError = nil
    }

    private func loadMorePaged(
        query: String,
        likedOnly: Bool,
        field: SortField,
        ascending: Bool
    ) async {
        guard library.isPaged, !pagedLoading, pagedHasMore else { return }
        // Search results are one relevance-ranked window from `/api/search`,
        // so they never append another page.
        guard query.isEmpty else { return }
        let requestToken = pagedToken
        pagedLoading = true
        pagedError = nil
        defer {
            if requestToken == pagedToken { pagedLoading = false }
        }
        do {
            let usePopularity = !query.isEmpty && field == .title && ascending
            let next = try await session.authorized { api, token in
                return try await api.songsPage(
                    token: token,
                    page: pagedPage + 1,
                    pageSize: 60,
                    query: query,
                    sort: usePopularity ? "popularity" : field.apiKey,
                    direction: usePopularity ? "desc" : (ascending ? "asc" : "desc"),
                    likedOnly: likedOnly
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

    /// Refetches every page already on screen after deleting a song, because the
    /// server's page boundaries shift and the next page would otherwise skip a row.
    private func reloadPagedAfterMutation() async {
        guard library.isPaged else { return }
        pagedToken += 1
        let requestToken = pagedToken
        let query = searchQuery
        let likedOnly = showLikedOnly
        let field = sortField
        let ascending = sortAscending
        let pages = max(1, pagedPage)
        pagedLoading = true
        pagedError = nil
        defer {
            if requestToken == pagedToken { pagedLoading = false }
        }
        // Search results are one ranked window: refetch it and drop the cached
        // answer that still contains the deleted song.
        if !query.isEmpty {
            pagedSearchCache.removeAll()
            pagedSearchBase = nil
            do {
                let result = try await session.authorized { api, token in
                    try await api.searchLibrary(
                        query: query,
                        limit: Self.searchLimit,
                        likedOnly: likedOnly,
                        token: token
                    )
                }
                guard !Task.isCancelled, requestToken == pagedToken else { return }
                pagedSearchCache.insert(
                    result,
                    for: SearchCache.key(query: query, likedOnly: likedOnly)
                )
                pagedSearchBase = PagedSearchBase(query: query, response: result)
                applyPagedSearch(result)
            } catch {
                guard requestToken == pagedToken, !(error is CancellationError) else { return }
                if pagedSongs.isEmpty {
                    pagedError = error.localizedDescription
                }
            }
            return
        }
        do {
            var collected: [Song] = []
            var total = 0
            var hasMore = false
            var lastPage = 1
            let usePopularity = !query.isEmpty && field == .title && ascending
            for target in 1...pages {
                let result = try await session.authorized { api, token in
                    try await api.songsPage(
                        token: token,
                        page: target,
                        pageSize: 60,
                        query: query,
                        sort: usePopularity ? "popularity" : field.apiKey,
                        direction: usePopularity ? "desc" : (ascending ? "asc" : "desc"),
                        likedOnly: likedOnly
                    )
                }
                guard !Task.isCancelled, requestToken == pagedToken else { return }
                let seen = Set(collected.map(\.id))
                collected.append(contentsOf: result.songs.filter { !seen.contains($0.id) })
                total = result.total
                hasMore = result.hasMore
                lastPage = result.page
            }
            guard !Task.isCancelled, requestToken == pagedToken else { return }
            pagedSongs = collected
            pagedTotal = total
            pagedHasMore = hasMore
            pagedPage = lastPage
            pagedLoaded = true
        } catch {
            guard requestToken == pagedToken, !(error is CancellationError) else { return }
            pagedError = error.localizedDescription
        }
    }

    private func loadAccount() async {
        guard let userId = session.tokens?.userId else {
            return
        }
        ArtworkStore.shared.clearAvatar(userId)
        account = try? await session.authorized { api, token in
            try await api.accountProfile(token: token)
        }
        avatarVersion += 1
    }
}
