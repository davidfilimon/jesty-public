import Foundation
import UniformTypeIdentifiers

@MainActor
final class HomeStore: ObservableObject {
    @Published private(set) var data: HomeData?
    @Published private(set) var filters = HomeFilters()
    @Published private(set) var isLoading = false
    @Published private(set) var isImporting = false
    @Published private(set) var isScanning = false
    @Published private(set) var errorMessage: String?
    @Published private(set) var notice: String?
    /// Bumped whenever songs may have been added, so the library can reload.
    @Published private(set) var libraryVersion = 0

    private var loadedFor: UUID?
    /// Sent as the Home `refresh` nonce so "Refresh picks" re-rolls the shelf.
    private var refreshNonce: String?

    /// Rebuild the shelves the next time Home appears. A listened track changes
    /// what the recommender learned, so the cached shelf must not survive it.
    func markStale() {
        loadedFor = nil
    }

    func loadIfNeeded(session: Session) async {
        if loadedFor == session.tokens?.userId, data != nil {
            return
        }
        await load(session: session)
    }

    func load(session: Session) async {
        guard session.tokens != nil else {
            return
        }
        if data == nil {
            isLoading = true
        }
        await loadHome(session: session)
        isLoading = false
        loadedFor = session.tokens?.userId
    }

    func refresh(session: Session) async {
        loadedFor = nil
        await load(session: session)
    }

    /// Re-rolls the recommendation shelf now instead of waiting for its window.
    func refreshPicks(session: Session) async {
        refreshNonce = UUID().uuidString
        loadedFor = nil
        await load(session: session)
    }

    func reset() {
        data = nil
        filters = HomeFilters()
        isLoading = false
        isImporting = false
        isScanning = false
        errorMessage = nil
        notice = nil
        loadedFor = nil
        refreshNonce = nil
    }

    func importFiles(_ urls: [URL], session: Session) async -> Bool {
        guard !urls.isEmpty else {
            return false
        }
        isImporting = true
        errorMessage = nil
        notice = nil
        var imported = false
        do {
            let files = try await Task.detached(priority: .userInitiated) {
                try urls.map { url -> ImportedAudioFile in
                    let accessed = url.startAccessingSecurityScopedResource()
                    defer {
                        if accessed {
                            url.stopAccessingSecurityScopedResource()
                        }
                    }
                    let data = try Data(contentsOf: url)
                    return ImportedAudioFile(
                        name: url.lastPathComponent,
                        contentType: Self.contentType(for: url.pathExtension),
                        data: data
                    )
                }
            }.value

            let result = try await session.authorized { api, token in
                try await api.importSongs(files, token: token)
            }
            notice = "Imported \(result.addedCount) new song\(result.addedCount == 1 ? "" : "s")."
            libraryVersion += 1
            await loadHome(session: session)
            imported = true
        } catch {
            errorMessage = error.localizedDescription
        }
        isImporting = false
        return imported
    }

    @discardableResult
    func scan(session: Session) async -> Bool {
        isScanning = true
        errorMessage = nil
        notice = nil
        var scanned = false
        do {
            let result = try await session.authorized { api, token in
                try await api.scanLibrary(token: token)
            }
            notice = "Scan finished: \(result.addedCount) new, \(result.updatedCount) updated."
            libraryVersion += 1
            await loadHome(session: session)
            scanned = true
        } catch {
            errorMessage = error.localizedDescription
        }
        isScanning = false
        return scanned
    }

    /// Applies a Home mix change and refreshes the shelves with it.
    func setFilters(_ next: HomeFilters, session: Session) async {
        guard next != filters else {
            return
        }
        filters = next
        loadedFor = nil
        await load(session: session)
    }

    /// Persists an explicit reaction and updates this shelf right away.
    func sendFeedback(
        _ song: Song,
        kind: RecommendationFeedbackKind,
        session: Session
    ) async {
        errorMessage = nil
        do {
            try await session.authorized { api, token in
                try await api.sendRecommendationFeedback(
                    songId: song.id,
                    kind: kind,
                    token: token
                )
            }
            if kind == .less, let current = data {
                data = HomeData(
                    recommended: current.recommended.filter { $0.song.id != song.id },
                    recentlyPlayed: current.recentlyPlayed,
                    recommendedAlbums: current.recommendedAlbums,
                    community: current.community?.filter { $0.song.id != song.id },
                    genres: current.genres,
                    yearMin: current.yearMin,
                    yearMax: current.yearMax,
                    analyzedSongs: current.analyzedSongs
                )
            }
            notice = kind == .more
                ? "More like this will show up in your next mix."
                : "Got it — less like this."
            // The next Home open should use the updated ranking.
            loadedFor = nil
        } catch {
            errorMessage = error.localizedDescription
        }
    }

    private func loadHome(session: Session) async {
        do {
            let result = try await session.authorized { api, token in
                try await api.home(token: token, filters: filters, refresh: refreshNonce)
            }
            data = result
            errorMessage = nil
        } catch {
            if data == nil {
                errorMessage = error.localizedDescription
            }
        }
    }

    nonisolated private static func contentType(for pathExtension: String) -> String {
        UTType(filenameExtension: pathExtension)?.preferredMIMEType ?? "application/octet-stream"
    }
}
