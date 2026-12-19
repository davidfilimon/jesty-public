import Combine
import Foundation

/// One thing the listener asked to send to a friend. Any screen can start a share
/// without owning a sheet; `MainTabView` presents the picker for whatever is
/// pending, so a menu action works from anywhere.
struct ShareRequest: Identifiable {
    enum Content {
        case song(Song)
        case artist(String)
        case album(name: String, artist: String?, cover: Song?, coverUrl: String?, deezerUrl: String?)
        case playlist(id: UUID, name: String, cover: Song?)
    }

    let id = UUID()
    let content: Content
}

@MainActor
final class ShareCoordinator: ObservableObject {
    @Published var pending: ShareRequest?

    func share(_ content: ShareRequest.Content) {
        pending = ShareRequest(content: content)
    }

    func reset() {
        pending = nil
    }
}
