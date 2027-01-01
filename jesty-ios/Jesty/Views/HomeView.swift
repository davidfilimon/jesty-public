import SwiftUI

struct HomeView: View {
    @EnvironmentObject private var session: Session
    @EnvironmentObject private var library: LibraryStore
    @EnvironmentObject private var player: PlayerModel
    @EnvironmentObject private var store: HomeStore
    @EnvironmentObject private var offline: OfflineStore

    @State private var showFilters = false
    @State private var smartPlaylists: [SmartPlaylistSummary] = []
    @State private var selectedAlbum: AlbumRecommendation?
    @State private var openMix: DailyMix?
    @State private var filters = HomeFilters()
    @State private var releases: [ReleaseNotification] = []
    @State private var releasesLoading = false
    @State private var releasesSeen: String?
    @State private var showReleases = false
    @State private var search = ""
    @State private var searchResults: [Song] = []
    @State private var searchLoading = false
    @State private var searchGeneration = 0
    @FocusState private var searchFocused: Bool
    @StateObject private var accountSearch = UserSearchModel()
    @State private var selectedAccount: UserSearchResult?
    @State private var selectedArtist: ArtistSearchResult?

    /// A search shows the first 20 matches; that keeps the list instant on a
    /// large library where filtering every song on each keystroke was slow.
    private static let searchLimit = 20

    private struct SearchTaskKey: Equatable {
        let query: String
        let version: Int
        let paged: Bool
    }

    private var searchQuery: String {
        search.trimmingCharacters(in: .whitespacesAndNewlines)
    }

    /// Song rows for the current query: a paged library gets them from the same
    /// unified search request as accounts and artists, a full library from the
    /// in-memory index.
    private var visibleSearchResults: [Song] {
        library.isPaged ? accountSearch.songResults : searchResults
    }

    private var searchIsLoading: Bool {
        library.isPaged ? accountSearch.isLoading : searchLoading
    }

    /// Whether the caption telling the listener to refine the query is useful:
    /// the paged endpoint reports it directly, the full library only knows that
    /// the local limit was reached.
    private var searchHasMoreResults: Bool {
        library.isPaged ? accountSearch.hasMoreSongs : searchResults.count >= Self.searchLimit
    }

    /// The library stamp the cached suggestions and paged song rows belong to.
    private var searchLibraryVersion: String {
        "\(library.libraryMeta?.libraryVersion ?? "")|\(library.songsVersion)"
    }

    /// The query is only "searching" once it has text. Focusing the empty field
    /// leaves the Home shelves in place; typing pins the field and swaps them
    /// for the results under it.
    private var isSearching: Bool {
        !searchQuery.isEmpty
    }

    /// Downloaded playlists stay visible when the server is unreachable, like
    /// the Playlists tab does.
    private var homePlaylists: [PlaylistSummary] {
        // Prefer the server's metadata for downloaded playlists so a cover added
        // after the download shows up without waiting for the offline sync.
        let serverById = Dictionary(
            uniqueKeysWithValues: library.playlists.map { ($0.id, $0) }
        )
        let downloaded = offline.playlists.map { record in
            serverById[record.id] ?? record.summary
        }
        let downloadedIds = Set(offline.playlists.map(\.id))
        return downloaded + library.playlists.filter { !downloadedIds.contains($0.id) }
    }

    /// Runs the library search off the main thread and keeps only the best
    /// matches. Recomputing and sorting the whole library in `body` (which ran
    /// again for every SwiftUI update while typing) made the Home search lag.
    nonisolated private static func searchSongs(
        entries: [SongSearchEntry],
        query: String,
        limit: Int
    ) -> [Song] {
        let prepared = SongSearch.prepare(query)
        guard !prepared.tokens.isEmpty, limit > 0 else { return [] }
        func comesBefore(
            _ left: SongSearchEntry, _ leftScore: Int,
            _ right: SongSearchEntry, _ rightScore: Int
        ) -> Bool {
            if leftScore != rightScore { return leftScore > rightScore }
            return left.song.title.localizedCaseInsensitiveCompare(right.song.title) == .orderedAscending
        }
        var top: [(entry: SongSearchEntry, score: Int)] = []
        top.reserveCapacity(limit)
        for entry in entries {
            let score = SongSearch.score(entry, query: prepared)
            guard score > 0 else { continue }
            if top.count == limit {
                let last = top[top.count - 1]
                if !comesBefore(entry, score, last.entry, last.score) { continue }
            }
            var low = 0
            var high = top.count
            while low < high {
                let mid = (low + high) / 2
                let current = top[mid]
                if comesBefore(entry, score, current.entry, current.score) {
                    high = mid
                } else {
                    low = mid + 1
                }
            }
            top.insert((entry, score), at: low)
            if top.count > limit { top.removeLast() }
        }
        return top.map(\.entry.song)
    }

    var body: some View {
        NavigationStack {
            VStack(spacing: 0) {
                if !isSearching {
                    JestyPageHeader(title: "Home") {
                        releasesButton
                        JestyIconButton(
                            systemName: "line.3.horizontal.decrease",
                            help: "Filters",
                            highlighted: activeFilterCount > 0
                        ) {
                            showFilters = true
                        }
                        JestyIconButton(systemName: "arrow.clockwise", help: "Refresh") {
                            Task {
                                await store.refresh(session: session)
                                await library.refresh(session: session)
                            }
                        }
                        .disabled(store.isLoading)
                        JestyPartyButton()
                        JestyProfileButton()
                    }
                }

                searchBar

                if isSearching {
                    searchResultsView
                } else {
                    ScrollView {
                        LazyVStack(alignment: .leading, spacing: 22) {
                            if library.isOffline {
                                banner(
                                    "Offline — Home needs the server. Open Playlists to play your downloads.",
                                    color: Theme.secondary
                                )
                            }
                            greeting

                            if let notice = store.notice {
                                banner(notice, color: Theme.accent)
                            }
                            if let error = store.errorMessage {
                                banner(error, color: .red)
                            }

                            content

                            if store.isImporting {
                                HStack(spacing: 10) {
                                    ProgressView().tint(Theme.accent)
                                    Text("Uploading songs…")
                                        .font(.footnote)
                                        .foregroundStyle(Theme.secondary)
                                }
                            }
                        }
                        .padding(.horizontal, 16)
                        .padding(.top, 2)
                        .padding(.bottom, 28)
                    }
                    .refreshable {
                        await store.refresh(session: session)
                        await library.refresh(session: session)
                        await loadSmartPlaylists()
                    }
                }
            }
            .background(Theme.background.ignoresSafeArea())
            .toolbar(.hidden, for: .navigationBar)
            .task {
                async let homeLoad: Void = store.loadIfNeeded(session: session)
                async let releasesLoad: Void = loadReleases()
                async let smartLoad: Void = loadSmartPlaylists()
                _ = await (homeLoad, releasesLoad, smartLoad)
                filters = store.filters
                // A tapped push opens the sheet once Home is on screen.
                if PushRegistration.shared.opensReleasesAfterLaunch {
                    PushRegistration.shared.opensReleasesAfterLaunch = false
                    openReleases()
                }
            }
            .onChange(of: search) { _, value in
                // MainTabView normally loads both stores at launch; this covers
                // a search started during a slow or failed first load.
                if !value.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
                   library.songCount == 0 {
                    Task { await library.loadIfNeeded(session: session) }
                }
            }
            .task(id: UserSearchTaskKey(
                query: searchQuery,
                libraryVersion: searchLibraryVersion,
                likedOnly: false,
                paged: library.isPaged
            )) {
                await accountSearch.search(
                    query: searchQuery,
                    session: session,
                    fallbackSongs: library.songs,
                    libraryVersion: searchLibraryVersion,
                    likedOnly: false,
                    limit: Self.searchLimit,
                    paged: library.isPaged
                )
            }
            .task(id: SearchTaskKey(
                query: searchQuery,
                version: library.songsVersion,
                paged: library.isPaged
            )) {
                let query = searchQuery
                guard !query.isEmpty else {
                    searchGeneration += 1
                    if !searchResults.isEmpty { searchResults = [] }
                    searchLoading = false
                    return
                }
                searchGeneration += 1
                let generation = searchGeneration
                if library.isPaged {
                    // Paged libraries get their song rows from the unified
                    // search model so accounts, artists and songs arrive in a
                    // single request on the server's in-memory index.
                    if !searchResults.isEmpty { searchResults = [] }
                    searchLoading = false
                    return
                }
                searchLoading = true
                defer {
                    if generation == searchGeneration { searchLoading = false }
                }
                let entries = library.searchEntries
                // A fast typist should not trigger a full library scan per key.
                try? await Task.sleep(for: .milliseconds(70))
                guard !Task.isCancelled, generation == searchGeneration else { return }
                let limit = Self.searchLimit
                let found = await Task.detached(priority: .userInitiated) {
                    Self.searchSongs(entries: entries, query: query, limit: limit)
                }.value
                guard !Task.isCancelled, generation == searchGeneration else { return }
                searchResults = found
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
            .sheet(isPresented: $showFilters) {
                filtersSheet
            }
            .sheet(isPresented: $showReleases) {
                ReleasesSheet(releases: releases, loading: releasesLoading) {
                    Task { await loadReleases() }
                }
            }
            .onReceive(NotificationCenter.default.publisher(for: .jestyOpenReleases)) { _ in
                openReleases()
            }
            .sheet(item: $selectedAlbum) { album in
                AlbumDetailView(album: album)
                    .environmentObject(session)
                    .environmentObject(player)
                    .environmentObject(library)
            }
            .sheet(item: $openMix) { mix in
                AlbumDetailView(album: albumFor(mix))
                    .environmentObject(session)
                    .environmentObject(player)
                    .environmentObject(library)
            }
            .navigationDestination(for: PlaylistsRoute.self) { route in
                switch route {
                case .playlist(let playlist):
                    PlaylistDetailView(playlist: playlist)
                case .smart(let smart):
                    SmartPlaylistDetailView(summary: smart)
                }
            }
        }
    }

    private func loadSmartPlaylists() async {
        guard !library.isOffline else {
            smartPlaylists = []
            return
        }
        if let items = try? await session.authorized({ api, token in
            try await api.smartPlaylists(token: token)
        }) {
            smartPlaylists = items.filter { $0.songCount > 0 }
        }
    }

    private var releasesButton: some View {
        ZStack(alignment: .topTrailing) {
            JestyIconButton(systemName: "bell", help: "New releases") {
                openReleases()
            }
            if unreadReleases > 0 {
                Text(unreadReleases > 9 ? "9+" : "\(unreadReleases)")
                    .font(.system(size: 9, weight: .bold))
                    .foregroundStyle(.white)
                    .padding(.horizontal, 3)
                    .frame(minWidth: 14, minHeight: 14)
                    .background(Capsule().fill(Theme.accent))
                    .offset(x: 3, y: -3)
                    .allowsHitTesting(false)
            }
        }
    }

    private var releasesSeenKey: String {
        "jesty.releasesSeen.\(session.tokens?.userId.uuidString ?? "none")"
    }

    private var releasesSeenDate: String {
        releasesSeen ?? UserDefaults.standard.string(forKey: releasesSeenKey) ?? ""
    }

    private var unreadReleases: Int {
        let seen = releasesSeenDate
        return releases.filter { release in
            guard let date = release.releaseDate else { return false }
            return seen.isEmpty || date > seen
        }.count
    }

    private static let dayKey: DateFormatter = {
        let formatter = DateFormatter()
        formatter.locale = Locale(identifier: "en_US_POSIX")
        formatter.dateFormat = "yyyy-MM-dd"
        return formatter
    }()

    private func loadReleases() async {
        releasesLoading = true
        defer { releasesLoading = false }
        if let items = try? await session.authorized { api, token in
            try await api.releaseNotifications(token: token)
        } {
            releases = items
        }
        // The marker is shared by every device, so a badge cleared on the web
        // clears here too. Only move it forward so a load that races the mark
        // in openReleases() cannot bring the badge back.
        if let state = try? await session.authorized({ api, token in
            try await api.releaseSeen(token: token)
        }) {
            let current = releasesSeen
                ?? UserDefaults.standard.string(forKey: releasesSeenKey)
                ?? ""
            let server = state.seenDate ?? ""
            let newest = server > current ? server : current
            if newest.isEmpty {
                releasesSeen = nil
            } else {
                releasesSeen = newest
                UserDefaults.standard.set(newest, forKey: releasesSeenKey)
            }
        }
    }

    private func openReleases() {
        let today = Self.dayKey.string(from: Date())
        releasesSeen = today
        UserDefaults.standard.set(today, forKey: releasesSeenKey)
        showReleases = true
        Task {
            // Mark on the server first, then reload so the fresh marker is read
            // back; the other devices clear their badge on their next load.
            _ = try? await session.authorized { api, token in
                try await api.markReleasesSeen(date: today, token: token)
            }
            await loadReleases()
        }
    }

    private var greeting: some View {
        VStack(alignment: .leading, spacing: 2) {
            Text(timeGreeting)
                .font(.caption.weight(.semibold))
                .foregroundStyle(Theme.muted)
            Text(session.tokens?.username ?? "Welcome")
                .font(.title2.weight(.bold))
                .foregroundStyle(Theme.text)
                .lineLimit(1)
        }
        .padding(.top, 6)
    }

    private var timeGreeting: String {
        let hour = Calendar.current.component(.hour, from: .now)
        switch hour {
        case 5..<12:
            return "Good morning"
        case 12..<18:
            return "Good afternoon"
        default:
            return "Good evening"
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

    /// Results render directly under the pinned field, outside the Home
    /// ScrollView, so the on-screen keyboard cannot cover them.
    private var searchResultsView: some View {
        let songs = visibleSearchResults
        return ScrollView {
            LazyVStack(spacing: 0) {
                if searchIsLoading && songs.isEmpty
                    && accountSearch.results.isEmpty && accountSearch.artistResults.isEmpty {
                    Text("Searching…")
                        .font(.subheadline)
                        .foregroundStyle(Theme.secondary)
                        .padding(.top, 40)
                } else if songs.isEmpty
                    && accountSearch.results.isEmpty && accountSearch.artistResults.isEmpty {
                    Text("No songs, artists or accounts match “\(searchQuery)”.")
                        .font(.subheadline)
                        .foregroundStyle(Theme.secondary)
                        .padding(.top, 40)
                } else {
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

                    if searchHasMoreResults {
                        Text("Showing the first \(Self.searchLimit) matches. Refine your search.")
                            .font(.caption)
                            .foregroundStyle(Theme.secondary)
                            .padding(.horizontal, 16)
                            .padding(.top, 8)
                    }

                    ForEach(songs) { song in
                        HStack(spacing: 6) {
                            SongRow(
                                song: song,
                                isCurrent: player.currentSong?.id == song.id,
                                isLiked: library.isLiked(song)
                            )
                            .contentShape(Rectangle())
                            .onTapGesture {
                                Task {
                                    // Search results behave like the Home shelves: only
                                    // the chosen track is queued so the radio continues
                                    // from it instead of replaying the other matches.
                                    await player.play(song, in: [song], session: session)
                                }
                            }
                            .contextMenu {
                                homeSongMenu(for: song, queue: songs)
                            }
                            .accessibilityAddTraits(.isButton)

                            Menu {
                                homeSongMenu(for: song, queue: songs)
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

                        Rectangle()
                            .fill(Theme.line)
                            .frame(height: 0.5)
                            .padding(.leading, 60)
                    }
                }
            }
            .padding(.horizontal, 16)
            .padding(.bottom, 24)
        }
        .scrollDismissesKeyboard(.interactively)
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

    private var activeFilterCount: Int {
        var count = 0
        if filters.hideRecent { count += 1 }
        if filters.likedArtistsOnly { count += 1 }
        if filters.genre != nil { count += 1 }
        if filters.origin != nil { count += 1 }
        if filters.yearFrom != nil || filters.yearTo != nil { count += 1 }
        if moodEnabled { count += 1 }
        if abs(filters.familiarity - 0.5) > 0.001 { count += 1 }
        return count
    }

    private var familiarityLabel: String {
        if filters.familiarity < 0.45 { return "More discovery" }
        if filters.familiarity > 0.55 { return "More of your habits" }
        return "Balanced"
    }

    private var filtersSheet: some View {
        VStack(spacing: 0) {
            JestySheetHeader(title: "Filters", subtitle: "Tune the mix without changing your taste profile.") {
                showFilters = false
            }

            ScrollView {
                VStack(alignment: .leading, spacing: 20) {
                    JestySection("Discovery") {
                        HStack(spacing: 10) {
                            Text("Discovery")
                                .font(.caption2)
                                .foregroundStyle(Theme.muted)
                            Slider(
                                value: $filters.familiarity,
                                in: 0...1,
                                step: 0.1,
                                onEditingChanged: { editing in
                                    if !editing {
                                        applyFilters()
                                    }
                                }
                            )
                            .tint(Theme.accent)
                            Text("Familiar")
                                .font(.caption2)
                                .foregroundStyle(Theme.muted)
                        }
                        Text(familiarityLabel)
                            .font(.caption2)
                            .foregroundStyle(Theme.muted)
                    }

                    JestySection("Only show") {
                        filterToggle(
                            "Hide recent",
                            isOn: Binding(
                                get: { filters.hideRecent },
                                set: {
                                    filters.hideRecent = $0
                                    applyFilters()
                                }
                            )
                        )
                        filterToggle(
                            "Liked artists",
                            isOn: Binding(
                                get: { filters.likedArtistsOnly },
                                set: {
                                    filters.likedArtistsOnly = $0
                                    applyFilters()
                                }
                            )
                        )
                    }

                    JestySection("Genre") {
                        Menu {
                            Button("Any genre") {
                                filters.genre = nil
                                applyFilters()
                            }
                            ForEach(store.data?.genres ?? [], id: \.self) { genre in
                                Button(genre) {
                                    filters.genre = genre
                                    applyFilters()
                                }
                            }
                        } label: {
                            filterMenuRow(filters.genre ?? "Any genre", isOn: filters.genre != nil)
                        }
                    }

                    JestySection("Origin") {
                        Menu {
                            Button("Any origin") {
                                filters.origin = nil
                                applyFilters()
                            }
                            ForEach(store.data?.origins ?? [], id: \.self) { origin in
                                Button(originLabel(origin)) {
                                    filters.origin = origin
                                    applyFilters()
                                }
                            }
                        } label: {
                            filterMenuRow(
                                filters.origin.map(originLabel) ?? "Any origin",
                                isOn: filters.origin != nil
                            )
                        }
                    }

                    JestySection("Era") {
                        Menu {
                            ForEach(eraOptions) { option in
                                Button(option.label) {
                                    filters.yearFrom = option.from
                                    filters.yearTo = option.to
                                    applyFilters()
                                }
                            }
                        } label: {
                            filterMenuRow(
                                eraLabel,
                                isOn: filters.yearFrom != nil || filters.yearTo != nil
                            )
                        }
                    }

                    JestySection("Mood") {
                        if (store.data?.analyzedSongs ?? 0) > 0 {
                            filterToggle(
                                "Match the audio",
                                isOn: Binding(
                                    get: { moodEnabled },
                                    set: { on in
                                        if on {
                                            filters.energy = 0.5
                                            filters.valence = 0.5
                                        } else {
                                            filters.energy = nil
                                            filters.valence = nil
                                        }
                                        applyFilters()
                                    }
                                )
                            )
                            if moodEnabled {
                                moodSlider(low: "Calm", high: "Intense", value: $filters.energy)
                                moodSlider(low: "Dark", high: "Bright", value: $filters.valence)
                            } else {
                                Text("Matches the energy and brightness of the audio itself.")
                                    .font(.caption2)
                                    .foregroundStyle(Theme.muted)
                            }
                        } else {
                            Text("Analyze audio in Profile to unlock mood.")
                                .font(.caption2)
                                .foregroundStyle(Theme.muted)
                        }
                    }

                    Button {
                        filters = HomeFilters()
                        applyFilters()
                    } label: {
                        Text("Reset all")
                            .font(.subheadline.weight(.semibold))
                            .foregroundStyle(filters == HomeFilters() ? Theme.muted : Theme.accent)
                            .frame(maxWidth: .infinity)
                            .frame(height: 44)
                            .background(
                                RoundedRectangle(cornerRadius: 12, style: .continuous)
                                    .fill(Theme.surface)
                            )
                            .overlay(
                                RoundedRectangle(cornerRadius: 12, style: .continuous)
                                    .stroke(Theme.line, lineWidth: 0.5)
                            )
                    }
                    .buttonStyle(.plain)
                    .disabled(filters == HomeFilters())
                }
                .padding(.horizontal, 20)
                .padding(.top, 6)
                .padding(.bottom, 28)
            }
        }
        .background(Theme.background.ignoresSafeArea())
        .presentationDetents([.medium, .large])
        .presentationDragIndicator(.hidden)
    }

    private func filterToggle(_ title: String, isOn: Binding<Bool>) -> some View {
        Toggle(title, isOn: isOn)
            .tint(Theme.accent)
            .font(.subheadline)
            .foregroundStyle(Theme.text)
    }

    private func originLabel(_ origin: String) -> String {
        if let label = store.data?.originLabels?[origin], !label.isEmpty {
            return label
        }
        return origin.count == 2
            ? origin.uppercased()
            : origin.prefix(1).uppercased() + origin.dropFirst()
    }

    private func filterMenuRow(_ title: String, isOn: Bool) -> some View {
        HStack(spacing: 8) {
            Text(title)
                .font(.subheadline)
                .foregroundStyle(isOn ? Theme.accent : Theme.text)
                .lineLimit(1)
            Spacer(minLength: 4)
            Image(systemName: "chevron.up.chevron.down")
                .font(.system(size: 11, weight: .semibold))
                .foregroundStyle(Theme.muted)
        }
        .padding(.horizontal, 12)
        .frame(height: 42)
        .background(
            RoundedRectangle(cornerRadius: 10, style: .continuous)
                .fill(Theme.surfaceElevated)
        )
        .overlay(
            RoundedRectangle(cornerRadius: 10, style: .continuous)
                .stroke(isOn ? Theme.accent.opacity(0.35) : Theme.line, lineWidth: 0.5)
        )
    }

    private var moodEnabled: Bool {
        filters.energy != nil || filters.valence != nil
    }

    private struct EraOption: Identifiable {
        let id: String
        let label: String
        let from: Int?
        let to: Int?
    }

    private var eraOptions: [EraOption] {
        [
            EraOption(id: "any", label: "Any era", from: nil, to: nil),
            EraOption(id: "2020s", label: "2020s", from: 2020, to: 2029),
            EraOption(id: "2010s", label: "2010s", from: 2010, to: 2019),
            EraOption(id: "2000s", label: "2000s", from: 2000, to: 2009),
            EraOption(id: "1990s", label: "1990s", from: 1990, to: 1999),
            EraOption(id: "1980s", label: "1980s", from: 1980, to: 1989),
            EraOption(id: "1970s", label: "1970s", from: 1970, to: 1979),
            EraOption(id: "older", label: "Older", from: 1900, to: 1969),
        ]
    }

    private var eraLabel: String {
        if filters.yearFrom == nil && filters.yearTo == nil {
            return "Any era"
        }
        if let from = filters.yearFrom,
           let to = filters.yearTo,
           let match = eraOptions.first(where: { $0.from == from && $0.to == to }) {
            return match.label
        }
        return "\(filters.yearFrom ?? 0)–\(filters.yearTo ?? 0)"
    }

    private func moodSlider(
        low: String,
        high: String,
        value: Binding<Double?>
    ) -> some View {
        HStack(spacing: 10) {
            Text(low)
                .font(.caption2)
                .foregroundStyle(Theme.muted)
            Slider(
                value: Binding(
                    get: { value.wrappedValue ?? 0.5 },
                    set: { value.wrappedValue = $0 }
                ),
                in: 0...1,
                step: 0.1,
                onEditingChanged: { editing in
                    if !editing {
                        applyFilters()
                    }
                }
            )
            .tint(Theme.accent)
            Text(high)
                .font(.caption2)
                .foregroundStyle(Theme.muted)
        }
    }

    private func applyFilters() {
        let next = filters
        Task { await store.setFilters(next, session: session) }
    }

    private func albumFor(_ mix: DailyMix) -> AlbumRecommendation {
        AlbumRecommendation(
            album: mix.title,
            artist: mix.subtitle,
            coverSongId: mix.songs.first?.id ?? UUID(),
            reason: "",
            songs: mix.songs
        )
    }

    @ViewBuilder
    private var content: some View {
        if let data = store.data {
            if let mixes = data.dailyMixes, !mixes.isEmpty {
                section(title: "Daily mixes") {
                    ScrollView(.horizontal, showsIndicators: false) {
                        LazyHStack(alignment: .top, spacing: 14) {
                            ForEach(mixes) { mix in
                                Button {
                                    openMix = mix
                                } label: {
                                    VStack(alignment: .leading, spacing: 6) {
                                        if let cover = mix.songs.first {
                                            ArtworkView(songId: cover.id, size: 132)
                                        } else {
                                            RoundedRectangle(cornerRadius: 12, style: .continuous)
                                                .fill(Theme.surfaceElevated)
                                                .frame(width: 132, height: 132)
                                                .overlay(
                                                    Image(systemName: "wand.and.stars")
                                                        .font(.system(size: 30, weight: .semibold))
                                                        .foregroundStyle(Theme.accent)
                                                )
                                        }
                                        Text(mix.title)
                                            .font(.caption.weight(.semibold))
                                            .foregroundStyle(Theme.text)
                                            .lineLimit(2)
                                        Text("\(mix.songs.count) songs · \(mix.subtitle)")
                                            .font(.caption2)
                                            .foregroundStyle(Theme.secondary)
                                            .lineLimit(1)
                                    }
                                    .frame(width: 132, alignment: .leading)
                                }
                                .buttonStyle(.plain)
                                .accessibilityLabel("Open \(mix.title)")
                            }
                        }
                        .padding(.vertical, 2)
                    }
                }
            }

            if !data.recentlyPlayed.isEmpty {
                section(title: "Recently played") {
                    ScrollView(.horizontal, showsIndicators: false) {
                        LazyHStack(alignment: .top, spacing: 14) {
                            ForEach(data.recentlyPlayed) { song in
                                Button {
                                    Task {
                                        // One track only: the radio takes over after it
                                        // instead of replaying the whole shelf.
                                        await player.play(song, in: [song], session: session)
                                    }
                                } label: {
                                    shelfCard(song: song)
                                }
                                .buttonStyle(.plain)
                                .contextMenu {
                                    homeSongMenu(for: song, queue: [song])
                                }
                            }
                        }
                        .padding(.vertical, 2)
                    }
                }
            }

            if !data.recommended.isEmpty {
                section(title: "Recommended for you", action: {
                    Task { await store.refreshPicks(session: session) }
                }) {
                    LazyVStack(spacing: 0) {
                        ForEach(data.recommended) { recommendation in
                            HStack(spacing: 6) {
                                recommendationRow(recommendation)
                                    .contentShape(Rectangle())
                                    .onTapGesture {
                                        Task {
                                            // Only this track is queued: the radio carries
                                            // on with fresh recommendations instead of
                                            // replaying the whole shelf, and the shelf is kept
                                            // out of the mix so the run feels new.
                                            await player.play(
                                                recommendation.song,
                                                in: [recommendation.song],
                                                session: session,
                                                avoiding: data.recommended.map(\.song.id),
                                                reason: recommendation.reason
                                            )
                                        }
                                    }
                                    .accessibilityAddTraits(.isButton)
                                    .contextMenu {
                                        homeSongMenu(
                                            for: recommendation.song,
                                            queue: data.recommended.map(\.song)
                                        )
                                    }

                                Menu {
                                    homeSongMenu(
                                        for: recommendation.song,
                                        queue: data.recommended.map(\.song)
                                    )
                                } label: {
                                    Image(systemName: "ellipsis")
                                        .font(.system(size: 16, weight: .semibold))
                                        .foregroundStyle(Theme.secondary)
                                        .frame(width: 34, height: 44)
                                        .contentShape(Rectangle())
                                }
                                .buttonStyle(.plain)
                                .accessibilityLabel("More actions for \(recommendation.song.title)")
                            }
                            .songSwipeActions(recommendation.song)

                            Rectangle()
                                .fill(Theme.line)
                                .frame(height: 0.5)
                                .padding(.leading, 60)
                        }
                    }
                }
            }

            if let community = data.community, !community.isEmpty {
                section(title: "Listeners like you") {
                    ScrollView(.horizontal, showsIndicators: false) {
                        LazyHStack(alignment: .top, spacing: 14) {
                            ForEach(community) { recommendation in
                                Button {
                                    Task {
                                        // Only this track is queued so the radio continues
                                        // from it, like the personal shelf.
                                        await player.play(
                                            recommendation.song,
                                            in: [recommendation.song],
                                            session: session,
                                            avoiding: community.map(\.song.id),
                                            reason: recommendation.reason
                                        )
                                    }
                                } label: {
                                    shelfCard(
                                        song: recommendation.song,
                                        subtitle: recommendation.reason
                                    )
                                }
                                .buttonStyle(.plain)
                                .contextMenu {
                                    homeSongMenu(
                                        for: recommendation.song,
                                        queue: community.map(\.song)
                                    )
                                }
                            }
                        }
                        .padding(.vertical, 2)
                    }
                }
            }

            if let albums = data.recommendedAlbums, !albums.isEmpty {
                section(title: "Albums for you") {
                    ScrollView(.horizontal, showsIndicators: false) {
                        LazyHStack(alignment: .top, spacing: 14) {
                            ForEach(albums) { album in
                                Button {
                                    selectedAlbum = album
                                } label: {
                                    albumCard(album)
                                }
                                .buttonStyle(.plain)
                            }
                        }
                        .padding(.vertical, 2)
                    }
                }
            }

            if data.recentlyPlayed.isEmpty && data.recommended.isEmpty
                && (data.community?.isEmpty ?? true)
                && (data.dailyMixes?.isEmpty ?? true)
                && homePlaylists.isEmpty && smartPlaylists.isEmpty {
                emptyState
            }
        } else if store.isLoading {
            ProgressView()
                .tint(Theme.accent)
                .frame(maxWidth: .infinity)
                .padding(.top, 40)
        } else if homePlaylists.isEmpty && smartPlaylists.isEmpty {
            emptyState
        }

        // Playlist shelves stay available even when the recommendation call is
        // still loading or failed, since the library already knows them.
        if !homePlaylists.isEmpty {
            section(title: "Your playlists") {
                ScrollView(.horizontal, showsIndicators: false) {
                    LazyHStack(alignment: .top, spacing: 14) {
                        ForEach(homePlaylists) { playlist in
                            NavigationLink(value: PlaylistsRoute.playlist(playlist)) {
                                playlistCard(playlist)
                            }
                            .buttonStyle(.plain)
                        }
                    }
                    .padding(.vertical, 2)
                }
            }
        }

        if !smartPlaylists.isEmpty {
            section(title: "Smart playlists") {
                ScrollView(.horizontal, showsIndicators: false) {
                    LazyHStack(alignment: .top, spacing: 14) {
                        ForEach(smartPlaylists) { smart in
                            NavigationLink(value: PlaylistsRoute.smart(smart)) {
                                smartPlaylistCard(smart)
                            }
                            .buttonStyle(.plain)
                        }
                    }
                    .padding(.vertical, 2)
                }
            }
        }
    }

    private func section<Content: View>(
        title: String,
        action: (() -> Void)? = nil,
        @ViewBuilder content: () -> Content
    ) -> some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack(alignment: .firstTextBaseline) {
                Text(title)
                    .font(.headline)
                    .foregroundStyle(Theme.text)
                Spacer(minLength: 8)
                if let action {
                    Button(action: action) {
                        HStack(spacing: 4) {
                            Image(systemName: "sparkles")
                                .font(.system(size: 11, weight: .semibold))
                            Text("Refresh picks")
                                .font(.caption.weight(.semibold))
                        }
                        .foregroundStyle(Theme.secondary)
                    }
                    .buttonStyle(.plain)
                    .disabled(store.isLoading)
                    .accessibilityLabel("Refresh picks")
                }
            }
            content()
        }
    }

    private func shelfCard(song: Song, subtitle: String? = nil) -> some View {
        VStack(alignment: .leading, spacing: 6) {
            ArtworkView(songId: song.id, size: 132)
            Text(song.title)
                .font(.caption.weight(.semibold))
                .foregroundStyle(Theme.text)
                .lineLimit(1)
            Text(subtitle ?? song.artist ?? "Unknown artist")
                .font(.caption2)
                .foregroundStyle(Theme.secondary)
                .lineLimit(1)
        }
        .frame(width: 132, alignment: .leading)
    }

    private func recommendationRow(_ recommendation: Recommendation) -> some View {
        HStack(spacing: 12) {
            ArtworkView(songId: recommendation.song.id, size: 48)
            VStack(alignment: .leading, spacing: 2) {
                Text(recommendation.song.title)
                    .font(.subheadline.weight(.semibold))
                    .foregroundStyle(
                        player.currentSong?.id == recommendation.song.id
                            ? Theme.accent
                            : Theme.text
                    )
                    .lineLimit(1)
                Text(recommendation.song.artist ?? "Unknown artist")
                    .font(.caption)
                    .foregroundStyle(Theme.secondary)
                    .lineLimit(1)
                Text(recommendation.reason)
                    .font(.caption2)
                    .foregroundStyle(Theme.muted)
                    .lineLimit(1)
            }
            Spacer(minLength: 4)
        }
        .padding(.vertical, 7)
        .contentShape(Rectangle())
    }

    @ViewBuilder
    private func homeSongMenu(for song: Song, queue: [Song]) -> some View {
        SongContextMenuContent(
            song: song,
            queue: queue,
            session: session,
            library: library,
            player: player,
            onOpenAlbum: { tapped in
                Task { @MainActor in
                    // Home may not have loaded the library yet; the album needs its
                    // full track list, which only the library knows.
                    await library.loadIfNeeded(session: session)
                    selectedAlbum = await library.albumRecommendation(
                        for: tapped,
                        session: session
                    )
                }
            },
            onFeedback: { song, kind in
                Task { await store.sendFeedback(song, kind: kind, session: session) }
            }
        )
    }

    private func playlistCard(_ playlist: PlaylistSummary) -> some View {
        VStack(alignment: .leading, spacing: 6) {
            PlaylistArtworkView(
                playlistId: playlist.id,
                hasCover: playlist.hasCover,
                size: 132,
                version: Int(playlist.updatedAt.timeIntervalSince1970)
            )
            Text(playlist.name)
                .font(.caption.weight(.semibold))
                .foregroundStyle(Theme.text)
                .lineLimit(1)
            if playlist.isShared == true {
                Text("Shared by \(playlist.ownerUsername ?? "another user")")
                    .font(.caption2)
                    .foregroundStyle(Theme.accent)
                    .lineLimit(1)
            } else {
                Text("\(playlist.songCount) \(playlist.songCount == 1 ? "song" : "songs")")
                    .font(.caption2)
                    .foregroundStyle(Theme.secondary)
                    .lineLimit(1)
            }
        }
        .frame(width: 132, alignment: .leading)
    }

    private func smartPlaylistCard(_ smart: SmartPlaylistSummary) -> some View {
        VStack(alignment: .leading, spacing: 6) {
            ZStack {
                RoundedRectangle(cornerRadius: 18, style: .continuous)
                    .fill(Theme.surfaceElevated)
                    .frame(width: 132, height: 132)
                Image(systemName: smartPlaylistSymbol(smart.custom == true ? "custom" : smart.id))
                    .font(.system(size: 34, weight: .semibold))
                    .foregroundStyle(Theme.accent)
            }
            Text(smart.name)
                .font(.caption.weight(.semibold))
                .foregroundStyle(Theme.text)
                .lineLimit(1)
            Text("\(smart.songCount) \(smart.songCount == 1 ? "song" : "songs")")
                .font(.caption2)
                .foregroundStyle(Theme.secondary)
                .lineLimit(1)
        }
        .frame(width: 132, alignment: .leading)
    }

    private func albumCard(_ album: AlbumRecommendation) -> some View {
        VStack(alignment: .leading, spacing: 6) {
            ArtworkView(songId: album.coverSongId, size: 132)
            Text(album.album)
                .font(.caption.weight(.semibold))
                .foregroundStyle(Theme.text)
                .lineLimit(1)
            Text(album.artist ?? "Unknown artist")
                .font(.caption2)
                .foregroundStyle(Theme.secondary)
                .lineLimit(1)
            Text("\(album.songs.count) \(album.songs.count == 1 ? "song" : "songs")")
                .font(.caption2)
                .foregroundStyle(Theme.muted)
                .lineLimit(1)
        }
        .frame(width: 132, alignment: .leading)
    }

    private func banner(_ text: String, color: Color) -> some View {
        Text(text)
            .font(.caption)
            .foregroundStyle(color)
            .frame(maxWidth: .infinity, alignment: .leading)
            .padding(10)
            .background(
                RoundedRectangle(cornerRadius: 10, style: .continuous)
                    .fill(color.opacity(0.1))
            )
    }

    private var emptyState: some View {
        VStack(spacing: 8) {
            Image(systemName: "sparkles")
                .font(.system(size: 28))
                .foregroundStyle(Theme.muted)
            Text("Nothing here yet")
                .font(.headline)
                .foregroundStyle(Theme.text)
            Text("Your home screen fills up as you listen.")
                .font(.footnote)
                .foregroundStyle(Theme.secondary)
                .multilineTextAlignment(.center)
        }
        .frame(maxWidth: .infinity)
        .padding(.vertical, 28)
    }
}

/// New albums by the artists this listener plays, from the server's daily check.
private struct ReleasesSheet: View {
    let releases: [ReleaseNotification]
    let loading: Bool
    let onRefresh: () -> Void

    @Environment(\.dismiss) private var dismiss

    var body: some View {
        NavigationStack {
            List {
                Section {
                    if releases.isEmpty {
                        if loading {
                            HStack(spacing: 10) {
                                ProgressView().tint(Theme.accent)
                                Text("Checking for new albums…")
                                    .foregroundStyle(Theme.secondary)
                            }
                        } else {
                            Text("No new albums right now. The server checks once a day.")
                                .foregroundStyle(Theme.muted)
                        }
                    } else {
                        ForEach(releases) { release in
                            row(release)
                        }
                    }
                } header: {
                    Text("Albums from artists you play")
                }
            }
            .scrollContentBackground(.hidden)
            .background(Theme.background)
            .navigationTitle("New releases")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .confirmationAction) {
                    Button("Done") { dismiss() }
                }
            }
            .refreshable { onRefresh() }
        }
    }

    private func row(_ release: ReleaseNotification) -> some View {
        HStack(spacing: 12) {
            cover(release)
            VStack(alignment: .leading, spacing: 2) {
                Text(release.album)
                    .font(.subheadline.weight(.semibold))
                    .foregroundStyle(Theme.text)
                    .lineLimit(1)
                Text(subtitle(release))
                    .font(.caption)
                    .foregroundStyle(Theme.muted)
                    .lineLimit(1)
            }
            Spacer(minLength: 4)
            if let url = validatedWebURL(release.url) {
                Link(destination: url) {
                    Image(systemName: "arrow.up.right.square")
                        .foregroundStyle(Theme.accent)
                }
                .buttonStyle(.plain)
                .accessibilityLabel("Open \(release.album) on Deezer")
            }
        }
        .padding(.vertical, 2)
    }

    @ViewBuilder
    private func cover(_ release: ReleaseNotification) -> some View {
        if let raw = release.coverUrl, let url = URL(string: raw) {
            AsyncImage(url: url) { image in
                image.resizable().scaledToFill()
            } placeholder: {
                RoundedRectangle(cornerRadius: 8, style: .continuous)
                    .fill(Theme.surface)
            }
            .frame(width: 44, height: 44)
            .clipShape(RoundedRectangle(cornerRadius: 8, style: .continuous))
        } else {
            RoundedRectangle(cornerRadius: 8, style: .continuous)
                .fill(Theme.surface)
                .frame(width: 44, height: 44)
                .overlay(
                    Image(systemName: "music.note")
                        .foregroundStyle(Theme.muted)
                )
        }
    }

    private func subtitle(_ release: ReleaseNotification) -> String {
        var parts = [release.artist]
        parts.append(release.recordType.lowercased() == "ep" ? "EP" : "Album")
        if let date = release.releaseDate {
            parts.append(Self.displayDate(date))
        }
        return parts.joined(separator: " · ")
    }

    private static let dayParser: DateFormatter = {
        let formatter = DateFormatter()
        formatter.locale = Locale(identifier: "en_US_POSIX")
        formatter.dateFormat = "yyyy-MM-dd"
        return formatter
    }()

    private static let displayFormatter: DateFormatter = {
        let formatter = DateFormatter()
        formatter.locale = Locale(identifier: "en_GB")
        formatter.dateFormat = "d MMM yyyy"
        return formatter
    }()

    private static func displayDate(_ value: String) -> String {
        guard let date = dayParser.date(from: value) else { return value }
        return displayFormatter.string(from: date)
    }
}
