import SwiftUI
import UniformTypeIdentifiers

struct PlaylistsView: View {
    @EnvironmentObject private var session: Session
    @EnvironmentObject private var library: LibraryStore
    @EnvironmentObject private var offline: OfflineStore
    @EnvironmentObject private var home: HomeStore

    @State private var showCreate = false
    @State private var showSmartEditor = false
    @State private var editingSmart: SmartPlaylistSummary?
    @State private var showImporter = false
    @State private var importNotice: String?
    @State private var importError: String?
    @State private var pendingDelete: PlaylistSummary?
    @StateObject private var shared = SharedPlaylistsStore()
    @State private var selectedShared: SharedPlaylistInfo?
    @State private var path: [PlaylistsRoute] = []
    @State private var smartPlaylists: [SmartPlaylistSummary] = []
    @State private var smartError: String?

    /// The file types the importer accepts: the app's own JSON, plain lists,
    /// CSV exports (Exportify and similar) and M3U/M3U8/PLS playlists.
    private static let importTypes: [UTType] = {
        var types: [UTType] = [.json, .plainText, .commaSeparatedText]
        for ext in ["m3u", "m3u8", "pls"] {
            if let type = UTType(filenameExtension: ext) {
                types.append(type)
            }
        }
        return types
    }()

    /// Downloaded playlists are always merged into the server list, so they keep
    /// showing up when the server is down, when it answers with an older or
    /// partial list, or when the list comes from the on-device cache.
    private var visiblePlaylists: [PlaylistSummary] {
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

    var body: some View {
        NavigationStack(path: $path) {
            VStack(spacing: 0) {
                JestyPageHeader(
                    title: "Playlists",
                    subtitle: "\(visiblePlaylists.count) \(visiblePlaylists.count == 1 ? "playlist" : "playlists")"
                ) {
                    JestyIconButton(systemName: "square.and.arrow.down", help: "Import a playlist file") {
                        showImporter = true
                    }
                    JestyIconButton(systemName: "wand.and.stars", help: "New smart playlist") {
                        editingSmart = nil
                        showSmartEditor = true
                    }
                    JestyIconButton(systemName: "plus", help: "New playlist") {
                        showCreate = true
                    }
                    JestyPartyButton()
                    JestyProfileButton()
                }

                content

                if let importNotice {
                    Text(importNotice)
                        .font(.caption)
                        .foregroundStyle(Theme.secondary)
                        .multilineTextAlignment(.center)
                        .padding(.horizontal, 16)
                        .padding(.bottom, 6)
                }

                if let importError {
                    Text(importError)
                        .font(.caption)
                        .foregroundStyle(Theme.accent)
                        .multilineTextAlignment(.center)
                        .padding(.horizontal, 16)
                        .padding(.bottom, 6)
                }

                if library.isOffline {
                    Text("Offline — downloaded playlists still play. Reconnect to refresh the list.")
                        .font(.caption)
                        .foregroundStyle(Theme.secondary)
                        .multilineTextAlignment(.center)
                        .padding(.horizontal, 16)
                        .padding(.bottom, 8)
                }
            }
            .background(Theme.background.ignoresSafeArea())
            .toolbar(.hidden, for: .navigationBar)
            .navigationDestination(for: PlaylistsRoute.self) { route in
                switch route {
                case .playlist(let playlist):
                    PlaylistDetailView(playlist: playlist)
                case .smart(let smart):
                    SmartPlaylistDetailView(summary: smart)
                }
            }
            .sheet(isPresented: $showCreate) {
                CreatePlaylistSheet()
                    .environmentObject(session)
                    .environmentObject(library)
            }
            .sheet(item: $selectedShared) { info in
                SharedPlaylistSheet(store: shared, info: info) { summary in
                    path.append(.playlist(summary))
                }
                .environmentObject(session)
                .environmentObject(library)
            }
            .sheet(isPresented: $showSmartEditor) {
                SmartPlaylistEditorView(initial: editingSmart) { details in
                    showSmartEditor = false
                    editingSmart = nil
                    Task {
                        await loadSmartPlaylists()
                        if let summary = SmartPlaylistSummary(details: details) {
                            path.append(.smart(summary))
                        }
                    }
                } onDeleted: { _ in
                    showSmartEditor = false
                    editingSmart = nil
                    Task { await loadSmartPlaylists() }
                }
                .environmentObject(session)
                .environmentObject(home)
            }
            .task {
                await shared.load(session: session)
                await loadSmartPlaylists()
                // Shared playlists and smart rules can change on another device
                // while this tab stays open, so refresh them quietly.
                while !Task.isCancelled {
                    try? await Task.sleep(for: .seconds(30))
                    if Task.isCancelled { break }
                    await shared.load(session: session)
                    await loadSmartPlaylists()
                }
            }
            .onChange(of: path) { _, newPath in
                guard newPath.isEmpty else { return }
                Task {
                    await shared.load(session: session)
                    await loadSmartPlaylists()
                }
            }
            .onChange(of: session.tokens == nil) { _, signedOut in
                if signedOut {
                    shared.reset()
                }
            }
            .fileImporter(
                isPresented: $showImporter,
                allowedContentTypes: Self.importTypes
            ) { result in
                handleImport(result)
            }
            .alert(
                "Delete \(pendingDelete?.name ?? "playlist")?",
                isPresented: Binding(
                    get: { pendingDelete != nil },
                    set: { if !$0 { pendingDelete = nil } }
                )
            ) {
                Button("Delete", role: .destructive) {
                    guard let playlist = pendingDelete else {
                        return
                    }
                    pendingDelete = nil
                    Task {
                        if await library.deletePlaylist(playlist, session: session) {
                            offline.removePlaylist(playlist.id)
                        }
                    }
                }
                Button("Cancel", role: .cancel) {
                    pendingDelete = nil
                }
            } message: {
                Text("This also removes its downloaded copy from this phone, if there is one.")
            }
        }
    }

    /// Rebuilds a playlist from a portable file, keeping only the songs this
    /// server has so a playlist can travel between servers.
    private func handleImport(_ result: Result<URL, Error>) {
        switch result {
        case .failure:
            importNotice = nil
            importError = "Could not open that file."
        case .success(let url):
            Task { await importPlaylist(from: url) }
        }
    }

    private func importPlaylist(from url: URL) async {
        importNotice = nil
        importError = nil
        let scoped = url.startAccessingSecurityScopedResource()
        defer {
            if scoped { url.stopAccessingSecurityScopedResource() }
        }
        do {
            let data = try Data(contentsOf: url)
            let file = try PlaylistFiles.parse(
                data,
                fallbackName: url.deletingPathExtension().lastPathComponent
            )
            // A paged library does not keep every song in memory; pull the
            // list once for matching when the importer runs.
            var librarySongs = library.songs
            if library.isPaged {
                librarySongs = (try? await session.authorized { api, token in
                    try await api.songs(token: token)
                }) ?? library.songs
            }
            let match = PlaylistFiles.match(file, library: librarySongs)
            guard !match.songs.isEmpty else {
                importError = "No song from “\(file.name)” is in this library."
                return
            }
            let created = try await session.authorized { api, token in
                try await api.createPlaylist(name: file.name, token: token)
            }
            for song in match.songs {
                _ = try await session.authorized { api, token in
                    try await api.addSongToPlaylist(
                        playlistId: created.id,
                        songId: song.id,
                        token: token,
                        allowDuplicate: true
                    )
                }
            }
            await library.refresh(session: session)
            importNotice = match.missing.isEmpty
                ? "Imported “\(file.name)” with \(match.songs.count) songs."
                : "Imported \(match.songs.count) of \(file.songs.count) songs; \(match.missing.count) not in this library."
        } catch {
            importError = error.localizedDescription
        }
    }

    @ViewBuilder
    private var content: some View {
        ScrollView {
            LazyVStack(alignment: .leading, spacing: 0) {
                if !visiblePlaylists.isEmpty {
                    Text("Your playlists")
                        .font(.caption.weight(.semibold))
                        .foregroundStyle(Theme.secondary)
                        .padding(.top, 12)
                        .padding(.bottom, 4)
                    ForEach(visiblePlaylists) { playlist in
                        NavigationLink(value: PlaylistsRoute.playlist(playlist)) {
                            PlaylistRow(
                                playlist: playlist,
                                isDownloaded: offline.isDownloaded(playlist.id)
                            )
                        }
                        .buttonStyle(.plain)
                        .contextMenu {
                            if playlist.isOwner != false {
                                Button(role: .destructive) {
                                    pendingDelete = playlist
                                } label: {
                                    Label("Delete playlist", systemImage: "trash")
                                }
                            }
                        }

                        Rectangle()
                            .fill(Theme.line)
                            .frame(height: 0.5)
                            .padding(.leading, 72)
                    }
                }

                if !smartPlaylists.isEmpty {
                    Text("Smart playlists")
                        .font(.caption.weight(.semibold))
                        .foregroundStyle(Theme.secondary)
                        .padding(.top, 12)
                        .padding(.bottom, 4)
                    ForEach(smartPlaylists) { smart in
                        NavigationLink(value: PlaylistsRoute.smart(smart)) {
                            SmartPlaylistRow(playlist: smart)
                        }
                        .buttonStyle(.plain)
                        .contextMenu {
                            if smart.custom == true {
                                Button {
                                    editingSmart = smart
                                    showSmartEditor = true
                                } label: {
                                    Label("Edit smart playlist", systemImage: "pencil")
                                }
                            }
                        }
                        Rectangle()
                            .fill(Theme.line)
                            .frame(height: 0.5)
                            .padding(.leading, 72)
                    }
                }
                if let smartError {
                    Text(smartError)
                        .font(.caption)
                        .foregroundStyle(Theme.accent)
                }

                if visiblePlaylists.isEmpty && smartPlaylists.isEmpty && shared.visiblePlaylists.isEmpty {
                    EmptyStateView(
                        icon: "music.note.list",
                        title: "No playlists yet",
                        message: "Tap + to create a playlist, then add songs from your library."
                    )
                    .frame(maxWidth: .infinity)
                    .padding(.top, 40)
                }

                SharedPlaylistsSection(store: shared) { info in
                    if info.imported,
                       let localId = info.localPlaylistId,
                       let summary = visiblePlaylists.first(where: { $0.id == localId }) {
                        path.append(.playlist(summary))
                    } else {
                        selectedShared = info
                    }
                }
            }
            .padding(.horizontal, 16)
        }
        .refreshable {
            await library.refresh(session: session)
            await shared.load(session: session)
            await loadSmartPlaylists()
        }
    }

    private func loadSmartPlaylists() async {
        do {
            smartPlaylists = try await session.authorized { api, token in
                try await api.smartPlaylists(token: token)
            }
            smartError = nil
        } catch {
            if error is CancellationError { return }
            smartError = error.localizedDescription
        }
    }
}

enum PlaylistsRoute: Hashable {
    case playlist(PlaylistSummary)
    case smart(SmartPlaylistSummary)
}

struct SmartPlaylistRow: View {
    let playlist: SmartPlaylistSummary

    var body: some View {
        HStack(spacing: 12) {
            ZStack {
                RoundedRectangle(cornerRadius: 10, style: .continuous)
                    .fill(Theme.surface)
                    .frame(width: 56, height: 56)
                Image(systemName: smartPlaylistSymbol(playlist.custom == true ? "custom" : playlist.id))
                    .font(.system(size: 20, weight: .semibold))
                    .foregroundStyle(Theme.accent)
            }
            VStack(alignment: .leading, spacing: 2) {
                Text(playlist.name)
                    .font(.subheadline.weight(.semibold))
                    .foregroundStyle(Theme.text)
                    .lineLimit(1)
                Text("\(playlist.songCount) \(playlist.songCount == 1 ? "song" : "songs")")
                    .font(.caption)
                    .foregroundStyle(Theme.secondary)
                    .lineLimit(1)
            }
            Spacer(minLength: 8)
            Image(systemName: "chevron.right")
                .font(.caption.weight(.semibold))
                .foregroundStyle(Theme.muted)
        }
        .padding(.vertical, 8)
        .contentShape(Rectangle())
    }
}

struct SmartPlaylistDetailView: View {
    let summary: SmartPlaylistSummary

    @EnvironmentObject private var session: Session
    @EnvironmentObject private var library: LibraryStore
    @EnvironmentObject private var player: PlayerModel
    @EnvironmentObject private var home: HomeStore
    @Environment(\.dismiss) private var dismiss

    @State private var details: SmartPlaylistDetails?
    @State private var isLoading = true
    @State private var errorMessage: String?
    @State private var showEditor = false

    private var songs: [Song] {
        details?.songs ?? []
    }

    private var editableSummary: SmartPlaylistSummary {
        if let details, details.custom == true {
            return SmartPlaylistSummary(
                id: details.id,
                name: details.name,
                description: details.description,
                songCount: details.songs.count,
                custom: true,
                rules: details.rules
            )
        }
        return summary
    }

    var body: some View {
        VStack(spacing: 0) {
            JestyPageHeader(
                title: details?.name ?? summary.name,
                subtitle: "\(songs.count) \(songs.count == 1 ? "song" : "songs")",
                onBack: { dismiss() }
            ) {
                if details?.custom == true || summary.custom == true {
                    JestyIconButton(systemName: "pencil", help: "Edit smart playlist") {
                        showEditor = true
                    }
                }
            }
            if let errorMessage {
                Text(errorMessage)
                    .font(.footnote)
                    .foregroundStyle(Theme.accent)
                    .padding(.horizontal, 16)
            }
            if isLoading && details == nil {
                ProgressView()
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else if songs.isEmpty {
                EmptyStateView(
                    icon: "sparkles",
                    title: "Nothing here yet",
                    message: details?.description ?? summary.description
                )
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else {
                ScrollView {
                    LazyVStack(alignment: .leading, spacing: 0) {
                        if let description = details?.description {
                            Text(description)
                                .font(.caption)
                                .foregroundStyle(Theme.secondary)
                                .padding(.bottom, 10)
                        }
                        ForEach(songs) { song in
                            SongRow(
                                song: song,
                                isCurrent: player.currentSong?.id == song.id,
                                isLiked: library.isLiked(song)
                            )
                            .contentShape(Rectangle())
                            .onTapGesture {
                                // Smart playlists are computed over the whole library and
                                // can hold thousands of songs. They walk the loaded list
                                // lazily through the radio tail instead of queueing it all.
                                Task {
                                    await player.play(
                                        song,
                                        in: [song],
                                        session: session,
                                        radioSource: songs
                                    )
                                }
                            }
                            .accessibilityAddTraits(.isButton)
                            .songSwipeActions(song)
                            .contextMenu {
                                SongContextMenuContent(
                                    song: song,
                                    queue: [song],
                                    session: session,
                                    library: library,
                                    player: player,
                                    radioSource: songs
                                )
                            }
                            Rectangle()
                                .fill(Theme.line)
                                .frame(height: 0.5)
                        }
                    }
                    .padding(.horizontal, 16)
                }
                .refreshable {
                    await load()
                }
            }
        }
        .background(Theme.background.ignoresSafeArea())
        .toolbar(.hidden, for: .navigationBar)
        .sheet(isPresented: $showEditor) {
            SmartPlaylistEditorView(initial: editableSummary) { updated in
                details = updated
                showEditor = false
            } onDeleted: { _ in
                showEditor = false
                dismiss()
            }
            .environmentObject(session)
            .environmentObject(home)
        }
        .task {
            await load()
        }
    }

    private func load() async {
        isLoading = true
        do {
            details = try await session.authorized { api, token in
                try await api.smartPlaylist(id: summary.id, token: token)
            }
            errorMessage = nil
        } catch {
            if error is CancellationError { return }
            errorMessage = error.localizedDescription
        }
        isLoading = false
    }
}

struct SmartPlaylistEditorView: View {
    @EnvironmentObject private var session: Session
    @EnvironmentObject private var home: HomeStore
    @Environment(\.dismiss) private var dismiss

    let initial: SmartPlaylistSummary?
    let onSaved: (SmartPlaylistDetails) -> Void
    let onDeleted: (String) -> Void

    @State private var name: String
    @State private var genres: Set<String>
    @State private var origins: Set<String>
    @State private var artists: Set<String>
    @State private var yearFrom: String
    @State private var yearTo: String
    @State private var minRating: Int
    @State private var likedOnly: Bool
    @State private var unplayedOnly: Bool
    @State private var sort: String
    @State private var artistQuery = ""
    @State private var profile: TasteProfile?
    @State private var loadingProfile = true
    @State private var busy = false
    @State private var errorMessage: String?

    private static let sortOptions: [(value: String, label: String)] = [
        ("newest", "Recently added first"),
        ("title", "Title A–Z"),
        ("artist", "Artist A–Z"),
        ("year", "Newest year first"),
        ("rating", "Highest rated first"),
    ]

    init(
        initial: SmartPlaylistSummary?,
        onSaved: @escaping (SmartPlaylistDetails) -> Void,
        onDeleted: @escaping (String) -> Void
    ) {
        self.initial = initial
        self.onSaved = onSaved
        self.onDeleted = onDeleted
        let rules = initial?.rules
        _name = State(initialValue: initial?.name ?? "")
        _genres = State(initialValue: Set(rules?.genres ?? []))
        _origins = State(initialValue: Set(rules?.origins ?? []))
        _artists = State(initialValue: Set(rules?.artists ?? []))
        _yearFrom = State(initialValue: rules?.yearFrom.map(String.init) ?? "")
        _yearTo = State(initialValue: rules?.yearTo.map(String.init) ?? "")
        _minRating = State(initialValue: rules?.minRating ?? 0)
        _likedOnly = State(initialValue: rules?.likedOnly ?? false)
        _unplayedOnly = State(initialValue: rules?.unplayedOnly ?? false)
        _sort = State(initialValue: rules?.sort ?? "newest")
    }

    private var trimmedName: String {
        name.trimmingCharacters(in: .whitespacesAndNewlines)
    }

    private var artistOptions: [TasteArtistFacet] {
        let query = artistQuery.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        let list = profile?.availableArtists ?? []
        let filtered = query.isEmpty ? list : list.filter { $0.name.lowercased().contains(query) }
        return Array(filtered.prefix(120))
    }

    var body: some View {
        ZStack {
            Theme.background.ignoresSafeArea()
            VStack(spacing: 0) {
                JestySheetHeader(
                    title: initial == nil ? "New smart playlist" : "Edit smart playlist"
                ) {
                    if !busy { dismiss() }
                }
                ScrollView {
                    VStack(alignment: .leading, spacing: 16) {
                        Text("Rules are evaluated live, so the playlist updates itself as your library changes.")
                            .font(.caption)
                            .foregroundStyle(Theme.secondary)

                        VStack(alignment: .leading, spacing: 6) {
                            Text("Name").font(.caption.weight(.semibold)).foregroundStyle(Theme.secondary)
                            TextField("For example: Sunday morning", text: $name)
                                .textFieldStyle(.plain)
                                .foregroundStyle(Theme.text)
                                .padding(10)
                                .background(RoundedRectangle(cornerRadius: 8, style: .continuous).fill(Theme.surface))
                        }

                        if loadingProfile {
                            HStack(spacing: 8) {
                                ProgressView().tint(Theme.accent)
                                Text("Loading your library tags…").font(.caption).foregroundStyle(Theme.secondary)
                            }
                        } else if let profile {
                            facetSection("Genres", facets: profile.availableGenres, selection: $genres)
                            facetSection("Languages & scenes", facets: profile.availableOrigins, selection: $origins)

                            VStack(alignment: .leading, spacing: 8) {
                                Text("Artists").font(.caption.weight(.semibold)).foregroundStyle(Theme.secondary)
                                TextField("Search artists", text: $artistQuery)
                                    .textFieldStyle(.plain)
                                    .foregroundStyle(Theme.text)
                                    .padding(10)
                                    .background(RoundedRectangle(cornerRadius: 8, style: .continuous).fill(Theme.surface))
                                if !artists.isEmpty {
                                    Text("\(artists.count) artist\(artists.count == 1 ? "" : "s") selected")
                                        .font(.caption2)
                                        .foregroundStyle(Theme.muted)
                                }
                                LazyVGrid(columns: [GridItem(.adaptive(minimum: 130), spacing: 8)], alignment: .leading, spacing: 8) {
                                    ForEach(artistOptions) { artist in
                                        facetChip(
                                            label: artist.name,
                                            count: artist.songCount,
                                            isOn: artists.contains(artist.name)
                                        ) {
                                            toggle(artist.name, in: $artists)
                                        }
                                    }
                                }
                            }
                        }

                        HStack(spacing: 10) {
                            numberField("From year", text: $yearFrom)
                            numberField("To year", text: $yearTo)
                        }

                        Picker("Minimum rating", selection: $minRating) {
                            Text("Any rating").tag(0)
                            ForEach(1...5, id: \.self) { value in
                                Text(value == 5 ? "5★ only" : "\(value)★ or higher").tag(value)
                            }
                        }
                        .tint(Theme.accent)
                        .foregroundStyle(Theme.text)

                        Picker("Order", selection: $sort) {
                            ForEach(Self.sortOptions, id: \.value) { option in
                                Text(option.label).tag(option.value)
                            }
                        }
                        .tint(Theme.accent)
                        .foregroundStyle(Theme.text)

                        Toggle("Only songs I liked", isOn: $likedOnly)
                            .tint(Theme.accent)
                            .foregroundStyle(Theme.text)
                        Toggle("Only songs I have not played yet", isOn: $unplayedOnly)
                            .tint(Theme.accent)
                            .foregroundStyle(Theme.text)

                        if let errorMessage {
                            Text(errorMessage).font(.footnote).foregroundStyle(Theme.accent)
                        }
                    }
                    .padding(.horizontal, 16)
                    .padding(.bottom, 20)
                }

                HStack(spacing: 10) {
                    if initial?.custom == true {
                        JestyPillButton(title: "Delete", kind: .danger, busy: busy) {
                            remove()
                        }
                    }
                    Spacer(minLength: 0)
                    JestyPillButton(title: "Cancel", kind: .secondary) {
                        if !busy { dismiss() }
                    }
                    JestyPillButton(
                        title: initial == nil ? "Create smart playlist" : "Save changes",
                        busy: busy,
                        disabled: trimmedName.isEmpty
                    ) {
                        save()
                    }
                }
                .padding(.horizontal, 16)
                .padding(.vertical, 10)
                .overlay(alignment: .top) {
                    Rectangle().fill(Theme.line).frame(height: 0.5)
                }
            }
        }
        .task {
            guard profile == nil else { return }
            if let loaded = try? await session.authorized({ api, token in
                try await api.tasteProfile(token: token)
            }) {
                profile = loaded
            }
            loadingProfile = false
        }
    }

    @ViewBuilder
    private func facetSection(
        _ title: String,
        facets: [TasteFacet],
        selection: Binding<Set<String>>
    ) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            Text(title).font(.caption.weight(.semibold)).foregroundStyle(Theme.secondary)
            if facets.isEmpty {
                Text("No tags in the library yet.")
                    .font(.caption2)
                    .foregroundStyle(Theme.muted)
            } else {
                LazyVGrid(columns: [GridItem(.adaptive(minimum: 130), spacing: 8)], alignment: .leading, spacing: 8) {
                    ForEach(facets) { facet in
                        facetChip(
                            label: facet.label,
                            count: facet.songCount,
                            isOn: selection.wrappedValue.contains(facet.id)
                        ) {
                            toggle(facet.id, in: selection)
                        }
                    }
                }
            }
        }
    }

    private func facetChip(
        label: String,
        count: Int,
        isOn: Bool,
        action: @escaping () -> Void
    ) -> some View {
        Button(action: action) {
            HStack(spacing: 6) {
                Image(systemName: isOn ? "checkmark.circle.fill" : "circle")
                    .font(.system(size: 13, weight: .semibold))
                Text(label)
                    .font(.caption.weight(.semibold))
                    .lineLimit(1)
                Spacer(minLength: 2)
                Text("\(count)")
                    .font(.caption2)
                    .foregroundStyle(Theme.muted)
            }
            .foregroundStyle(isOn ? Theme.accent : Theme.text)
            .padding(.horizontal, 10)
            .frame(height: 34)
            .background(RoundedRectangle(cornerRadius: 10, style: .continuous).fill(Theme.surfaceElevated))
            .overlay(
                RoundedRectangle(cornerRadius: 10, style: .continuous)
                    .stroke(isOn ? Theme.accent.opacity(0.5) : Theme.line, lineWidth: 0.5)
            )
        }
        .buttonStyle(.plain)
    }

    private func numberField(_ title: String, text: Binding<String>) -> some View {
        VStack(alignment: .leading, spacing: 6) {
            Text(title).font(.caption.weight(.semibold)).foregroundStyle(Theme.secondary)
            TextField("Any", text: text)
                .keyboardType(.numberPad)
                .textFieldStyle(.plain)
                .foregroundStyle(Theme.text)
                .padding(10)
                .background(RoundedRectangle(cornerRadius: 8, style: .continuous).fill(Theme.surface))
        }
    }

    private func toggle(_ value: String, in selection: Binding<Set<String>>) {
        var next = selection.wrappedValue
        if next.contains(value) {
            next.remove(value)
        } else {
            next.insert(value)
        }
        selection.wrappedValue = next
    }

    private func save() {
        guard !busy, !trimmedName.isEmpty else { return }
        busy = true
        errorMessage = nil
        let rules = SmartPlaylistRules(
            genres: Array(genres),
            origins: Array(origins),
            artists: Array(artists),
            yearFrom: Int(yearFrom.trimmingCharacters(in: .whitespacesAndNewlines)),
            yearTo: Int(yearTo.trimmingCharacters(in: .whitespacesAndNewlines)),
            minRating: minRating == 0 ? nil : minRating,
            likedOnly: likedOnly,
            unplayedOnly: unplayedOnly,
            sort: sort
        )
        Task {
            do {
                let details: SmartPlaylistDetails
                if let initial {
                    details = try await session.authorized { api, token in
                        try await api.updateSmartPlaylist(
                            id: initial.id,
                            name: trimmedName,
                            rules: rules,
                            token: token
                        )
                    }
                } else {
                    details = try await session.authorized { api, token in
                        try await api.createSmartPlaylist(
                            name: trimmedName,
                            rules: rules,
                            token: token
                        )
                    }
                }
                await home.refresh(session: session)
                onSaved(details)
            } catch {
                errorMessage = error.localizedDescription
            }
            busy = false
        }
    }

    private func remove() {
        guard let initial, initial.custom == true, !busy else { return }
        busy = true
        errorMessage = nil
        Task {
            do {
                try await session.authorized { api, token in
                    try await api.deleteSmartPlaylist(id: initial.id, token: token)
                }
                await home.refresh(session: session)
                onDeleted(initial.id)
            } catch {
                errorMessage = error.localizedDescription
            }
            busy = false
        }
    }
}

struct PlaylistRow: View {
    let playlist: PlaylistSummary
    var isDownloaded = false

    var body: some View {
        HStack(spacing: 12) {
            PlaylistArtworkView(
                playlistId: playlist.id,
                hasCover: playlist.hasCover,
                size: 56,
                version: Int(playlist.updatedAt.timeIntervalSince1970)
            )
            VStack(alignment: .leading, spacing: 2) {
                Text(playlist.name)
                    .font(.subheadline.weight(.semibold))
                    .foregroundStyle(Theme.text)
                    .lineLimit(1)
                if playlist.isShared == true {
                    Text("Shared by \(playlist.ownerUsername ?? "another user")")
                        .font(.caption)
                        .foregroundStyle(Theme.accent)
                        .lineLimit(1)
                } else {
                    Text("\(playlist.songCount) \(playlist.songCount == 1 ? "song" : "songs")")
                        .font(.caption)
                        .foregroundStyle(Theme.secondary)
                }
            }
            Spacer(minLength: 8)
            if isDownloaded {
                Image(systemName: "arrow.down.circle.fill")
                    .font(.caption.weight(.semibold))
                    .foregroundStyle(Theme.accent)
                    .accessibilityLabel("Available offline")
            }
            Image(systemName: "chevron.right")
                .font(.caption.weight(.semibold))
                .foregroundStyle(Theme.muted)
        }
        .padding(.vertical, 8)
        .contentShape(Rectangle())
    }
}

private struct CreatePlaylistSheet: View {
    @EnvironmentObject private var session: Session
    @EnvironmentObject private var library: LibraryStore
    @Environment(\.dismiss) private var dismiss

    @State private var name = ""
    @State private var isBusy = false

    var body: some View {
        ZStack {
            Theme.background.ignoresSafeArea()

            VStack(spacing: 0) {
                JestySheetHeader(title: "New playlist") {
                    dismiss()
                }

                VStack(alignment: .leading, spacing: 16) {
                    JestyField(label: "Name", placeholder: "Late night drive", text: $name)

                    if let error = library.actionError {
                        Text(error)
                            .font(.footnote)
                            .foregroundStyle(.red)
                    }

                    JestyPillButton(
                        title: "Create playlist",
                        systemImage: "plus",
                        busy: isBusy,
                        disabled: name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
                    ) {
                        isBusy = true
                        Task {
                            let created = await library.createPlaylist(named: name, session: session)
                            isBusy = false
                            if created {
                                dismiss()
                            }
                        }
                    }
                    .frame(maxWidth: .infinity)

                    Spacer()
                }
                .padding(20)
            }
        }
        .presentationDetents([.medium])
        .presentationDragIndicator(.hidden)
        .onAppear {
            library.actionError = nil
        }
    }
}
