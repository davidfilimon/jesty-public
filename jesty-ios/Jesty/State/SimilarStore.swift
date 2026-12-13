import Foundation

/// Drives the "Similar songs" sheet. It lives at the app root so any song menu,
/// on any tab, can open it without threading a binding through every row.
@MainActor
final class SimilarStore: ObservableObject {
    struct Sheet: Identifiable {
        let song: Song
        var id: UUID { song.id }
    }

    @Published var sheet: Sheet?
    @Published private(set) var results: [Recommendation] = []
    @Published private(set) var loading = false
    @Published private(set) var errorMessage: String?

    private var loadTask: Task<Void, Never>?

    func open(_ song: Song, session: Session) {
        sheet = Sheet(song: song)
        results = []
        errorMessage = nil
        loading = true
        loadTask?.cancel()
        loadTask = Task { [weak self] in
            do {
                let songs = try await session.authorized { api, token in
                    try await api.similarSongs(songId: song.id, count: 30, token: token)
                }
                guard !Task.isCancelled else { return }
                self?.results = songs
                self?.loading = false
            } catch {
                guard !Task.isCancelled else { return }
                self?.results = []
                self?.loading = false
                self?.errorMessage = "Could not load similar songs."
            }
        }
    }

    func close() {
        sheet = nil
        loadTask?.cancel()
        loadTask = nil
        loading = false
    }
}
