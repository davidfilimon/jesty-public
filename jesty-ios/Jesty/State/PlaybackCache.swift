import Foundation

/// Rolling on-device cache for the tracks around the one playing. It follows the
/// player's queue, so the Home filters or the Up Next tuner that built that queue
/// decide what is prefetched. Files live in Caches, the window is bounded, and
/// anything outside it is removed on the next move (or after a relaunch).
@MainActor
final class PlaybackCache {
    static let shared = PlaybackCache()

    /// Matches the web player: six ahead, two behind, nine files at most. Only
    /// the count is capped; there is no per-file size limit, so lossless tracks
    /// are prefetched like any other.
    private static let ahead = 6
    private static let behind = 2
    private let maxTracks = 9

    private let root: URL?
    private var files: [UUID: URL] = [:]
    private var generation = 0
    private var task: Task<Void, Never>?

    private init() {
        let directory = FileManager.default
            .urls(for: .cachesDirectory, in: .userDomainMask).first?
            .appendingPathComponent("JestyPlaybackCache", isDirectory: true)
        root = directory
        if let directory {
            try? FileManager.default.createDirectory(
                at: directory,
                withIntermediateDirectories: true
            )
        }
        loadIndex()
    }

    /// The cached file for a song, unless it predates the server's current file
    /// (for example after the audio file was replaced on the server).
    func localURL(for song: Song) -> URL? {
        guard let url = files[song.id], FileManager.default.fileExists(atPath: url.path) else {
            files.removeValue(forKey: song.id)
            return nil
        }

        if modification(of: url) < song.modifiedAt {
            try? FileManager.default.removeItem(at: url)
            files.removeValue(forKey: song.id)
            return nil
        }

        return url
    }

    /// Downloads the window around the playing track and drops everything else.
    /// Changing the Up Next tuner changes the queue, which changes this window.
    func prefetch(
        queue: [QueuedSong],
        index: Int,
        session: Session,
        isRadio: Bool,
        offline: OfflineStore?
    ) {
        cancel()
        guard !isRadio, queue.indices.contains(index) else {
            return
        }

        let expectedGeneration = generation
        let current = queue[index].song
        let window = Self.window(queue: queue, index: index)
        let keep = Set(window.map(\.id) + [current.id])
        evict(keeping: keep)

        task = Task { [weak self] in
            guard let self else { return }
            for song in window {
                if Task.isCancelled || self.generation != expectedGeneration {
                    break
                }
                await self.download(
                    song,
                    session: session,
                    offline: offline,
                    generation: expectedGeneration
                )
            }
            if self.generation == expectedGeneration {
                self.evict(keeping: keep)
            }
        }
    }

    /// Stops the in-flight window without deleting what is already cached.
    func cancel() {
        generation += 1
        task?.cancel()
        task = nil
    }

    /// Removes the whole cache, used when the account changes.
    func clear() {
        cancel()
        files.removeAll()
        guard let root else { return }
        try? FileManager.default.removeItem(at: root)
        try? FileManager.default.createDirectory(at: root, withIntermediateDirectories: true)
    }

    // MARK: - Private

    /// The songs the cache warms around `index`: the next six, then the two
    /// behind. Shared with the artwork prefetch so covers follow the same window.
    static func window(queue: [QueuedSong], index: Int) -> [Song] {
        guard queue.indices.contains(index) else { return [] }
        var songs: [Song] = []
        let firstAhead = index + 1
        let lastAhead = min(queue.count, firstAhead + ahead)
        if firstAhead < lastAhead {
            songs += queue[firstAhead..<lastAhead].map(\.song)
        }

        let firstBehind = max(0, index - behind)
        if firstBehind < index {
            songs += queue[firstBehind..<index].map(\.song)
        }
        return songs
    }

    private func download(
        _ song: Song,
        session: Session,
        offline: OfflineStore?,
        generation: Int
    ) async {
        // An explicit offline copy already covers this track; a downloaded cache
        // copy is not worth the space.
        if localURL(for: song) != nil || offline?.localURL(for: song.id) != nil {
            return
        }

        do {
            let ticket = try await session.authorized { api, token in
                try await api.playbackTicket(songId: song.id, token: token)
            }
            guard !Task.isCancelled, self.generation == generation else {
                return
            }
            guard
                let baseURL = session.api?.baseURL,
                let resolved = URL(string: ticket.streamUrl, relativeTo: baseURL)?.absoluteURL,
                var components = URLComponents(url: resolved, resolvingAgainstBaseURL: true),
                components.host != nil
            else {
                return
            }

            if let token = ticket.ticket, !token.isEmpty {
                var items = components.queryItems ?? []
                items.removeAll { $0.name == "ticket" }
                items.append(URLQueryItem(name: "ticket", value: token))
                components.queryItems = items
            }
            guard let url = components.url, let root else {
                return
            }

            let (temporary, response) = try await URLSession.shared.download(from: url)
            defer { try? FileManager.default.removeItem(at: temporary) }
            guard !Task.isCancelled, self.generation == generation else {
                return
            }
            if let http = response as? HTTPURLResponse,
               !(200..<300).contains(http.statusCode) {
                return
            }

            let target = root.appendingPathComponent(
                "\(song.id.uuidString).\(fileExtension(for: song))"
            )
            if let old = files[song.id], old != target {
                try? FileManager.default.removeItem(at: old)
            }
            try? FileManager.default.removeItem(at: target)
            try FileManager.default.moveItem(at: temporary, to: target)
            files[song.id] = target
        } catch {
            // Prefetch is best effort: the player still streams when it fails.
        }
    }

    private func evict(keeping ids: Set<UUID>) {
        for (id, url) in files where !ids.contains(id) {
            try? FileManager.default.removeItem(at: url)
            files.removeValue(forKey: id)
        }

        guard files.count > maxTracks else {
            return
        }
        let sorted = files.sorted { modification(of: $0.value) < modification(of: $1.value) }
        for (id, url) in sorted.prefix(files.count - maxTracks) {
            try? FileManager.default.removeItem(at: url)
            files.removeValue(forKey: id)
        }
    }

    private func loadIndex() {
        guard let root else { return }
        let urls = (try? FileManager.default.contentsOfDirectory(
            at: root,
            includingPropertiesForKeys: [.contentModificationDateKey]
        )) ?? []

        for url in urls {
            let name = url.deletingPathExtension().lastPathComponent
            guard let id = UUID(uuidString: name) else {
                try? FileManager.default.removeItem(at: url)
                continue
            }

            if let existing = files[id] {
                if modification(of: existing) >= modification(of: url) {
                    try? FileManager.default.removeItem(at: url)
                    continue
                }
                try? FileManager.default.removeItem(at: existing)
            }
            files[id] = url
        }

        if files.count > maxTracks {
            let sorted = files.sorted { modification(of: $0.value) < modification(of: $1.value) }
            for (id, url) in sorted.prefix(files.count - maxTracks) {
                try? FileManager.default.removeItem(at: url)
                files.removeValue(forKey: id)
            }
        }
    }

    private func fileExtension(for song: Song) -> String {
        let cleaned = song.format
            .lowercased()
            .unicodeScalars
            .filter { CharacterSet.alphanumerics.contains($0) }
            .map(String.init)
            .joined()
        return cleaned.isEmpty ? "audio" : String(cleaned.prefix(6))
    }

    private func modification(of url: URL) -> Date {
        (try? url.resourceValues(forKeys: [.contentModificationDateKey])
            .contentModificationDate) ?? .distantPast
    }
}
