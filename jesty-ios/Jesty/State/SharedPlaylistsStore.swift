import Foundation

/// Playlists offered by the servers this library is synced with. Kept apart from
/// `LibraryStore`: they are not the listener's until they press Add.
@MainActor
final class SharedPlaylistsStore: ObservableObject {
    @Published private(set) var playlists: [SharedPlaylistInfo] = []
    @Published private(set) var details: [UUID: SharedPlaylistDetails] = [:]
    @Published private(set) var loading = false
    @Published private(set) var loadingDetails: UUID?
    @Published var errorMessage: String?
    @Published var notice: String?

    /// Playlists still worth showing in the lists; "Not for me" hides them
    /// until the server offers them again.
    var visiblePlaylists: [SharedPlaylistInfo] {
        playlists.filter { !$0.dismissed }
    }

    var pendingCount: Int {
        visiblePlaylists.filter { !$0.imported }.count
    }

    func load(session: Session) async {
        guard let api = session.api, let token = session.tokens?.accessToken else { return }
        loading = true
        defer { loading = false }
        do {
            playlists = try await api.sharedPlaylists(token: token)
            errorMessage = nil
        } catch {
            errorMessage = error.localizedDescription
        }
    }

    func loadDetails(_ id: UUID, session: Session) async {
        guard let api = session.api, let token = session.tokens?.accessToken else { return }
        loadingDetails = id
        defer { if loadingDetails == id { loadingDetails = nil } }
        do {
            details[id] = try await api.sharedPlaylist(id: id, token: token)
            errorMessage = nil
        } catch {
            errorMessage = error.localizedDescription
        }
    }

    /// Copies the playlist and returns a summary so the caller can open it.
    func add(_ id: UUID, session: Session) async -> PlaylistSummary? {
        guard let api = session.api, let token = session.tokens?.accessToken else { return nil }
        do {
            let result = try await api.importSharedPlaylist(id: id, token: token)
            apply(id, imported: true, localPlaylistId: result.playlistId, dismissed: false)
            notice = "Added \(result.name) to your playlists."
            return PlaylistSummary(
                id: result.playlistId,
                name: result.name,
                createdAt: Date(),
                updatedAt: Date(),
                songCount: result.songCount,
                hasCover: false,
                ownerUsername: nil,
                isOwner: true,
                isShared: false,
                isPublic: true
            )
        } catch {
            errorMessage = error.localizedDescription
            return nil
        }
    }

    func dismiss(_ id: UUID, session: Session) async {
        guard let api = session.api, let token = session.tokens?.accessToken else { return }
        do {
            try await api.dismissSharedPlaylist(id: id, token: token)
            apply(id, imported: current(id)?.imported ?? false, localPlaylistId: current(id)?.localPlaylistId, dismissed: true)
            errorMessage = nil
        } catch {
            errorMessage = error.localizedDescription
        }
    }

    func restore(_ id: UUID, session: Session) async {
        guard let api = session.api, let token = session.tokens?.accessToken else { return }
        do {
            try await api.restoreSharedPlaylist(id: id, token: token)
            apply(id, imported: current(id)?.imported ?? false, localPlaylistId: current(id)?.localPlaylistId, dismissed: false)
            errorMessage = nil
        } catch {
            errorMessage = error.localizedDescription
        }
    }

    private func current(_ id: UUID) -> SharedPlaylistInfo? {
        playlists.first { $0.id == id }
    }

    private func apply(_ id: UUID, imported: Bool, localPlaylistId: UUID?, dismissed: Bool) {
        playlists = playlists.map { item in
            guard item.id == id else { return item }
            return SharedPlaylistInfo(
                id: item.id,
                name: item.name,
                peerName: item.peerName,
                songCount: item.songCount,
                availableSongCount: item.availableSongCount,
                imported: imported,
                localPlaylistId: localPlaylistId ?? item.localPlaylistId,
                dismissed: dismissed
            )
        }

        if let detail = details[id] {
            details[id] = SharedPlaylistDetails(
                id: detail.id,
                name: detail.name,
                peerName: detail.peerName,
                songCount: detail.songCount,
                availableSongCount: detail.availableSongCount,
                imported: imported,
                localPlaylistId: localPlaylistId ?? detail.localPlaylistId,
                dismissed: dismissed,
                songs: detail.songs
            )
        }
    }
}
