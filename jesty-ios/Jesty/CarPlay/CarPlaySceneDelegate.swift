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
        guard environment.session.tokens != nil else { return }
        Task {
            await environment.library.loadIfNeeded(session: environment.session)
        }

        environment.session.$tokens
            .receive(on: RunLoop.main)
            .sink { [weak self] tokens in
                Task { @MainActor [weak self] in
                    guard let self else { return }
                    if tokens == nil {
                        self.smartPlaylists = []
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

        environment.library.$playlists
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

    private func refreshLibrary() {
        guard environment.session.tokens != nil else {
            let item = CPListItem(
                text: "Open Jesty on your iPhone to sign in.",
                detailText: nil
            )
            item.isEnabled = false
            libraryTemplate.updateSections([CPListSection(items: [item])])
            return
        }

        let songs = Array(environment.library.songs.prefix(300))
        guard !songs.isEmpty else {
            let item = CPListItem(
                text: "No songs in the library yet.",
                detailText: nil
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

    private func refreshPlaylists() {
        guard environment.session.tokens != nil else {
            playlistsTemplate.updateSections([])
            return
        }

        let playlistItems = environment.library.playlists.map { playlist -> CPListItem in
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

        if smartPlaylists.isEmpty {
            Task { @MainActor [weak self] in
                guard let self else { return }
                guard let list = try? await self.environment.session.authorized({ api, token in
                    try await api.smartPlaylists(token: token)
                }) else { return }
                self.smartPlaylists = list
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
        guard let details = try? await environment.session.authorized({ api, token in
            try await api.playlist(id: playlist.id, token: token)
        }) else { return }
        pushSongs(details.songs, title: playlist.name)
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
