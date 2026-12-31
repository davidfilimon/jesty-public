import Foundation

/// Listening-log writes the server has not accepted yet.
///
/// A downloaded track plays without the server, so a play and the seconds heard
/// can be produced while the phone is offline. Dropping them loses the listening
/// history (and the recommendations built from it), so each failed write waits in
/// this account's folder and is replayed in order once the server answers again.
/// The server counts a play replayed with the same session id once and applies a
/// result only once, so replaying is safe.
@MainActor
final class PendingPlayStore: ObservableObject {
    struct Entry: Codable, Identifiable {
        enum Kind: String, Codable {
            case play
            case listened
        }

        let id: UUID
        let kind: Kind
        let songId: UUID
        let sessionId: UUID
        let listenedSeconds: Int?
        let completed: Bool?
        let skipped: Bool?
        let queuedAt: Date
    }

    /// A long offline stretch must not grow without bound; the oldest go first.
    private static let maxEntries = 500

    private let supportRoot: URL
    private var fileURL: URL
    /// The account whose queue is loaded, so a replay never writes into another
    /// user's file.
    private var accountKey: String?
    private var accountUserId: UUID?
    private var entries: [Entry] = []
    private var pendingAppends: [Entry] = []
    private var isLoaded = true
    private var isFlushing = false
    /// Bumped on every account switch so a replay started for the previous
    /// account cannot write into the new one's file.
    private var accountGeneration = 0
    private var loadTask: Task<Void, Never>?

    private struct LoadedEntries: @unchecked Sendable {
        let entries: [Entry]
    }

    init() {
        let support = (try? FileManager.default.url(
            for: .applicationSupportDirectory,
            in: .userDomainMask,
            appropriateFor: nil,
            create: true
        )) ?? URL(fileURLWithPath: NSTemporaryDirectory())
        let base = support.appendingPathComponent("Jesty/Listening", isDirectory: true)
        try? FileManager.default.createDirectory(at: base, withIntermediateDirectories: true)
        supportRoot = base
        fileURL = base.appendingPathComponent("pending.json")
    }

    /// Points the store at the signed-in account's queue. Each account and server
    /// keeps its own file, like the offline downloads do.
    func activate(accountId: UUID, serverURL: String) {
        let key = OfflineStore.storageKey(accountId: accountId, serverURL: serverURL)
        guard accountKey != key else { return }

        accountKey = key
        accountUserId = accountId
        let directory = supportRoot.appendingPathComponent(key, isDirectory: true)
        try? FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        var resourceURL = directory
        var values = URLResourceValues()
        values.isExcludedFromBackup = true
        try? resourceURL.setResourceValues(values)

        fileURL = directory.appendingPathComponent("pending.json")
        entries = []
        pendingAppends = []
        isLoaded = false
        accountGeneration += 1
        loadTask?.cancel()
        let generation = accountGeneration
        let url = fileURL
        loadTask = Task { [weak self] in
            let loaded = await Task.detached(priority: .utility) {
                Self.readEntries(from: url)
            }.value
            guard !Task.isCancelled, let self, generation == self.accountGeneration else {
                return
            }
            // Entries queued while the index was still reading must not be
            // overwritten by the file contents.
            self.entries = loaded.entries + self.pendingAppends
            self.pendingAppends = []
            self.isLoaded = true
            self.save()
        }
    }

    /// Hides the queue without deleting it, so the same account picks it up after
    /// the next sign-in.
    func deactivate() {
        accountGeneration += 1
        loadTask?.cancel()
        loadTask = nil
        accountKey = nil
        accountUserId = nil
        entries = []
        pendingAppends = []
        isLoaded = true
        fileURL = supportRoot.appendingPathComponent("pending.json")
    }

    var pendingCount: Int {
        entries.count
    }

    var currentGeneration: Int {
        accountGeneration
    }

    /// Keeps a play the server did not accept.
    func queuePlay(songId: UUID, sessionId: UUID, generation: Int? = nil) {
        append(
            Entry(
                id: UUID(),
                kind: .play,
                songId: songId,
                sessionId: sessionId,
                listenedSeconds: nil,
                completed: nil,
                skipped: nil,
                queuedAt: Date()
            ),
            generation: generation
        )
    }

    /// Keeps the result of a play the server did not accept.
    func queueResult(
        songId: UUID,
        sessionId: UUID,
        listenedSeconds: Int,
        completed: Bool,
        generation: Int? = nil
    ) {
        append(
            Entry(
                id: UUID(),
                kind: .listened,
                songId: songId,
                sessionId: sessionId,
                listenedSeconds: listenedSeconds,
                completed: completed,
                skipped: !completed,
                queuedAt: Date()
            ),
            generation: generation
        )
    }

    /// Replays the queue in order. Stops at the first write the server could not
    /// take, so a play is always replayed before its result and the rest wait for
    /// the next attempt.
    func flush(session: Session) async {
        await loadTask?.value
        guard !isFlushing, accountKey != nil, let userId = accountUserId, !entries.isEmpty else { return }
        isFlushing = true
        defer { isFlushing = false }
        let generation = accountGeneration

        while let entry = entries.first, generation == accountGeneration {
            guard session.tokens?.userId == userId else { return }
            do {
                try await session.authorized(for: userId) { api, token in
                    switch entry.kind {
                    case .play:
                        try await api.recordPlay(
                            songId: entry.songId,
                            sessionId: entry.sessionId,
                            token: token
                        )
                    case .listened:
                        try await api.recordListened(
                            songId: entry.songId,
                            sessionId: entry.sessionId,
                            listenedSeconds: entry.listenedSeconds ?? 0,
                            completed: entry.completed ?? false,
                            skipped: entry.skipped ?? false,
                            token: token
                        )
                    }
                }
            } catch {
                // A transport failure, a restarting server (5xx), rate limiting, an
                // expired session or an unrelated cancelled task must not erase the
                // offline history: keep this entry and the rest for the next attempt.
                if Self.isRetryableFailure(error) {
                    return
                }
                remove(entry.id, generation: generation)
                continue
            }
            remove(entry.id, generation: generation)
        }
    }

    /// True when the write should be retried later instead of being discarded.
    nonisolated static func isRetryableFailure(_ error: Error) -> Bool {
        if error is CancellationError {
            return true
        }
        if case APIError.transport(_, _) = error {
            return true
        }
        if case APIError.http(let status, _) = error {
            return status == 401 || status == 408 || status == 429 || (500...599).contains(status)
        }
        return false
    }

    // MARK: - Storage

    private func append(_ entry: Entry, generation: Int?) {
        guard accountKey != nil else { return }
        // The request that failed may belong to the account that just signed
        // out; never append it to whoever is signed in now.
        if let generation, generation != accountGeneration { return }
        if !isLoaded {
            pendingAppends.append(entry)
            return
        }
        entries.append(entry)
        if entries.count > Self.maxEntries {
            entries.removeFirst(entries.count - Self.maxEntries)
        }
        save()
    }

    private func remove(_ id: UUID, generation: Int) {
        guard generation == accountGeneration else { return }
        entries.removeAll { $0.id == id }
        save()
    }

    private nonisolated static func readEntries(from url: URL) -> LoadedEntries {
        guard let data = try? Data(contentsOf: url),
              let stored = try? JSONDecoder().decode([Entry].self, from: data) else {
            return LoadedEntries(entries: [])
        }
        return LoadedEntries(entries: stored)
    }

    private func save() {
        guard accountKey != nil, let data = try? JSONEncoder().encode(entries) else {
            return
        }
        try? data.write(to: fileURL, options: .atomic)
    }
}
