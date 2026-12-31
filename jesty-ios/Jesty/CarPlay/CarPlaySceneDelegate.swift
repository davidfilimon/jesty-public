import CarPlay
import Combine
import UIKit

/// CarPlay audio app: Library and Playlists tabs driving the same PlayerModel
/// as the phone UI. The system's Now Playing screen is fed by the
/// MPNowPlayingInfoCenter / MPRemoteCommandCenter setup already in PlayerModel.
@MainActor
final class CarPlaySceneDelegate: UIResponder, CPTemplateApplicationSceneDelegate {
    private var interfaceController: CPInterfaceController?
    private let libraryTemplate = CPListTemplate(title: "Library", sections: [])
    private let playlistsTemplate = CPListTemplate(title: "Playlists", sections: [])
    private var cancellables: Set<AnyCancellable> = []
    private var smartPlaylists: [SmartPlaylistSummary] = []
    /// Smart playlists can legitimately be empty; without these flags the
    /// "fetch while empty" path would loop forever on every refresh.
    private var hasLoadedSmartPlaylists = false
    private var isLoadingSmartPlaylists = false
    private var pagedLibrarySongs: [Song] = []
    private var pagedLibraryLoading = false
    private var pagedLibraryLoaded = false
    private var pagedLibraryError: String?
    private var pagedLibraryAccountId: UUID?
    private var pagedLibraryVersion: String?
    private var pagedLibraryToken = 0
    private var activeUserId: UUID?
    private let environment = AppEnvironment.shared

    func templateApplicationScene(
        _ templateApplicationScene: CPTemplateApplicationScene,
        didConnect interfaceController: CPInterfaceController
    ) {
        self.interfaceController = interfaceController
        prepareSharedPlayer()

        libraryTemplate.tabTitle = "Library"
        libraryTemplate.tabImage = UIImage(systemName: "music.note")
        playlistsTemplate.tabTitle = "Playlists"
        playlistsTemplate.tabImage = UIImage(systemName: "music.note.list")

        let tabBar = CPTabBarTemplate(templates: [libraryTemplate, playlistsTemplate])
        interfaceController.setRootTemplate(tabBar, animated: false, completion: nil)
        refreshLibrary()
        refreshPlaylists()
    }

    func templateApplicationScene(
        _ templateApplicationScene: CPTemplateApplicationScene,
        didDisconnectInterfaceController interfaceController: CPInterfaceController
    ) {
        cancellables.removeAll()
        self.interfaceController = nil
    }

    /// The CarPlay scene can launch the process without the phone UI ever
    /// appearing, so make sure the shared player has a session attached and the
    /// library is loading before the first list is built.
    private func prepareSharedPlayer() {
        environment.player.attach(environment.session)
        environment.player.attachOffline(environment.offline)
        environment.player.attachPendingPlays(environment.pendingPlays)
        configureOffline(environment.session.tokens)
        if environment.session.tokens != nil {
            Task {
                await environment.library.loadIfNeeded(session: environment.session)
            }
        }

        // Subscribe even while signed out: the listener can sign in on the
        // phone after CarPlay connected, and the tabs must pick it up.
        environment.session.$tokens
            .receive(on: RunLoop.main)
            .sink { [weak self] tokens in
                Task { @MainActor [weak self] in
                    guard let self else { return }
                    let userId = tokens?.userId
                    if userId != self.activeUserId {
                        self.activeUserId = userId
                        self.smartPlaylists = []
                        self.hasLoadedSmartPlaylists = false
                        self.resetPagedLibrary()
                        // CarPlay can run without the phone UI, so it must keep the
                        // offline and pending-play stores scoped to this account too.
                        self.configureOffline(tokens)
                    }
                    if tokens != nil {
                        Task {
                            await self.environment.library.loadIfNeeded(
                                session: self.environment.session
                            )
                        }
                    }
                    self.refreshLibrary()
                    self.refreshPlaylists()
                }
            }
            .store(in: &cancellables)

        environment.library.$songs
            .receive(on: RunLoop.main)
            .sink { [weak self] _ in
                Task { @MainActor [weak self] in self?.refreshLibrary() }
            }
            .store(in: &cancellables)

        environment.library.$libraryMeta
            .receive(on: RunLoop.main)
            .sink { [weak self] _ in
                Task { @MainActor [weak self] in self?.refreshLibrary() }
            }
            .store(in: &cancellables)

        environment.library.$songsVersion
            .receive(on: RunLoop.main)
            .sink { [weak self] _ in
                Task { @MainActor [weak self] in self?.refreshLibrary() }
            }
            .store(in: &cancellables)

        environment.library.$playlists
            .receive(on: RunLoop.main)
            .sink { [weak self] _ in
                Task { @MainActor [weak self] in self?.refreshPlaylists() }
            }
            .store(in: &cancellables)

        environment.offline.$playlists
            .receive(on: RunLoop.main)
            .sink { [weak self] _ in
                Task { @MainActor [weak self] in self?.refreshPlaylists() }
            }
            .store(in: &cancellables)

        environment.player.$currentSong
            .receive(on: RunLoop.main)
            .sink { [weak self] _ in
                Task { @MainActor [weak self] in self?.refreshLibrary() }
            }
            .store(in: &cancellables)
    }

    private func configureOffline(_ tokens: AuthTokens?) {
        if let tokens {
            let server = environment.session.serverURLString
            environment.offline.activate(accountId: tokens.userId, serverURL: server)
            environment.pendingPlays.activate(accountId: tokens.userId, serverURL: server)
        } else {
            environment.offline.deactivate()
            environment.pendingPlays.deactivate()
        }
    }

    private func resetPagedLibrary() {
        pagedLibraryToken += 1
        pagedLibrarySongs = []
        pagedLibraryLoading = false
        pagedLibraryLoaded = false
        pagedLibraryError = nil
        pagedLibraryAccountId = nil
        pagedLibraryVersion = nil
    }

    private func refreshLibrary() {
        guard let userId = environment.session.tokens?.userId else {
            let item = CPListItem(
                text: "Open Jesty on your iPhone to sign in.",
                detailText: nil
            )
            item.isEnabled = false
            libraryTemplate.updateSections([CPListSection(items: [item])])
            return
        }

        let songs: [Song]
        if environment.library.isPaged {
            let version = "\(environment.library.libraryMeta?.libraryVersion ?? ""):\(environment.library.songsVersion)"
            if pagedLibraryAccountId != userId || pagedLibraryVersion != version {
                resetPagedLibrary()
                pagedLibraryAccountId = userId
                pagedLibraryVersion = version
            }
            if pagedLibrarySongs.isEmpty && !pagedLibraryLoaded {
                Task { await loadPagedLibrarySongs() }
                let item = CPListItem(text: "Loading songs…", detailText: nil)
                item.isEnabled = false
                libraryTemplate.updateSections([CPListSection(items: [item])])
                return
            }
            songs = Array(pagedLibrarySongs.prefix(300))
        } else {
            songs = Array(environment.library.songs.prefix(300))
        }
        guard !songs.isEmpty else {
            let item = CPListItem(
                text: pagedLibraryError == nil
                    ? "No songs in the library yet."
                    : "Could not load songs.",
                detailText: pagedLibraryError
            )
            item.isEnabled = false
            libraryTemplate.updateSections([CPListSection(items: [item])])
            return
        }

        let items = songItems(songs)
        libraryTemplate.updateSections([
            CPListSection(items: items, header: "Songs", sectionIndexTitle: nil)
        ])
    }

    /// Paged libraries keep `library.songs` empty; CarPlay still needs a first
    /// page to fill its Songs tab.
    private func loadPagedLibrarySongs() async {
        guard let userId = environment.session.tokens?.userId else { return }
        if pagedLibraryLoading && pagedLibraryAccountId == userId { return }
        pagedLibraryToken += 1
        let requestToken = pagedLibraryToken
        pagedLibraryLoading = true
        pagedLibraryAccountId = userId
        defer {
            if requestToken == pagedLibraryToken {
                pagedLibraryLoading = false
            }
        }
        var collected: [Song] = []
        var page = 1
        var failure: String?
        while collected.count < 300 && page <= 3 {
            let result = try? await environment.session.authorized { api, token in
                try await api.songsPage(
                    token: token,
                    page: page,
                    pageSize: 200,
                    sort: "title",
                    direction: "asc"
                )
            }
            guard requestToken == pagedLibraryToken,
                  environment.session.tokens?.userId == userId else { return }
            guard let result else {
                if collected.isEmpty { failure = "Could not load songs." }
                break
            }
            if result.songs.isEmpty { break }
            collected.append(contentsOf: result.songs)
            if !result.hasMore { break }
            page += 1
        }
        guard requestToken == pagedLibraryToken,
              environment.session.tokens?.userId == userId else { return }
        pagedLibrarySongs = collected
        pagedLibraryError = failure
        pagedLibraryLoaded = true
        refreshLibrary()
    }

    private func refreshPlaylists() {
        guard environment.session.tokens != nil else {
            playlistsTemplate.updateSections([])
            return
        }

        // Downloaded playlists must stay reachable in the car with no signal.
        let serverById = Dictionary(
            uniqueKeysWithValues: environment.library.playlists.map { ($0.id, $0) }
        )
        let downloadedIds = Set(environment.offline.playlists.map(\.id))
        let playlists = environment.offline.playlists.map { record in
            serverById[record.id] ?? record.summary
        } + environment.library.playlists.filter { !downloadedIds.contains($0.id) }
        let playlistItems = playlists.map { playlist -> CPListItem in
            let item = CPListItem(
                text: playlist.name,
                detailText: "\(playlist.songCount) \(playlist.songCount == 1 ? "song" : "songs")"
            )
            item.handler = { [weak self] _, completion in
                Task { @MainActor [weak self] in
                    await self?.openPlaylist(playlist)
                    completion()
                }
            }
            return item
        }

        let smartItems = smartPlaylists.map { smart -> CPListItem in
            let item = CPListItem(
                text: smart.name,
                detailText: "\(smart.songCount) \(smart.songCount == 1 ? "song" : "songs")"
            )
            item.handler = { [weak self] _, completion in
                Task { @MainActor [weak self] in
                    await self?.openSmartPlaylist(smart)
                    completion()
                }
            }
            return item
        }

        var sections: [CPListSection] = []
        if !smartItems.isEmpty {
            sections.append(CPListSection(items: smartItems, header: "Smart playlists", sectionIndexTitle: nil))
        }
        if !playlistItems.isEmpty {
            sections.append(CPListSection(items: playlistItems, header: "Your playlists", sectionIndexTitle: nil))
        }
        if sections.isEmpty {
            let item = CPListItem(text: "No playlists yet.", detailText: nil)
            item.isEnabled = false
            sections.append(CPListSection(items: [item]))
        }
        playlistsTemplate.updateSections(sections)

        if !hasLoadedSmartPlaylists && !isLoadingSmartPlaylists {
            isLoadingSmartPlaylists = true
            Task { @MainActor [weak self] in
                guard let self else { return }
                defer { self.isLoadingSmartPlaylists = false }
                guard let list = try? await self.environment.session.authorized({ api, token in
                    try await api.smartPlaylists(token: token)
                }) else { return }
                self.smartPlaylists = list
                self.hasLoadedSmartPlaylists = true
                self.refreshPlaylists()
            }
        }
    }

    private func songItems(_ songs: [Song]) -> [CPListItem] {
        let currentId = environment.player.currentSong?.id
        return songs.map { song in
            let item = CPListItem(
                text: song.title,
                detailText: song.artist ?? "Unknown artist"
            )
            item.isPlaying = song.id == currentId
            item.handler = { [weak self] _, completion in
                Task { @MainActor [weak self] in
                    guard let self, self.environment.session.tokens != nil else {
                        completion()
                        return
                    }
                    await self.environment.player.play(
                        song,
                        in: songs,
                        session: self.environment.session
                    )
                    completion()
                }
            }
            return item
        }
    }

    private func openPlaylist(_ playlist: PlaylistSummary) async {
        if let details = try? await environment.session.authorized({ api, token in
            try await api.playlist(id: playlist.id, token: token)
        }) {
            pushSongs(details.songs, title: details.name)
            return
        }
        // No signal in the car: fall back to the copy downloaded on this phone.
        if let local = environment.offline.playlist(playlist.id) {
            pushSongs(local.songs, title: local.name)
            return
        }
        pushSongs([], title: playlist.name)
    }

    private func openSmartPlaylist(_ smart: SmartPlaylistSummary) async {
        guard let details = try? await environment.session.authorized({ api, token in
            try await api.smartPlaylist(id: smart.id, token: token)
        }) else { return }
        pushSongs(details.songs, title: details.name)
    }

    private func pushSongs(_ songs: [Song], title: String) {
        guard let interfaceController else { return }
        let items: [CPListItem]
        if songs.isEmpty {
            let item = CPListItem(text: "No songs here yet.", detailText: nil)
            item.isEnabled = false
            items = [item]
        } else {
            items = songItems(songs)
        }
        let template = CPListTemplate(
            title: title,
            sections: [CPListSection(items: items, header: nil, sectionIndexTitle: nil)]
        )
        interfaceController.pushTemplate(template, animated: true, completion: nil)
    }
}
