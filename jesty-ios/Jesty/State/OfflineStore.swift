import Foundation
import SwiftUI

/// A playlist kept on the phone. Only playlists can be downloaded; the songs are
/// stored in the app's own Library folder, so they never need the server.
struct OfflinePlaylistRecord: Codable, Identifiable {
    let id: UUID
    let name: String
    let updatedAt: Date
    let savedAt: Date
    let hasCover: Bool
    let ownerUsername: String?
    let songs: [Song]

    var summary: PlaylistSummary {
        PlaylistSummary(
            id: id,
            name: name,
            createdAt: savedAt,
            updatedAt: updatedAt,
            songCount: songs.count,
            hasCover: hasCover,
            ownerUsername: ownerUsername,
            isOwner: nil,
            isShared: nil,
            isPublic: nil
        )
    }

    var details: PlaylistDetails {
        PlaylistDetails(
            id: id,
            name: name,
            createdAt: savedAt,
            updatedAt: updatedAt,
            hasCover: hasCover,
            songs: songs,
            ownerUserId: nil,
            ownerUsername: ownerUsername,
            isOwner: nil,
            canEdit: false,
            members: nil,
            isPublic: nil
        )
    }
}

struct OfflineDownloadProgress {
    let playlistId: UUID
    let done: Int
    let total: Int
}

/// Manages the playlists downloaded to this device. Files are named after the
/// song id so a title change cannot break them, and an index in Application
/// Support remembers which songs belong to which playlist.
@MainActor
final class OfflineStore: ObservableObject {
    @Published private(set) var playlists: [OfflinePlaylistRecord] = []
    @Published private(set) var downloadingPlaylistId: UUID?
    @Published private(set) var progress: OfflineDownloadProgress?
    @Published private(set) var errorMessage: String?
    @Published private(set) var usageBytes: Int64 = 0

    private struct StoredIndex: Codable {
        var playlists: [OfflinePlaylistRecord]
        var files: [String: String]
    }

    private let supportRoot: URL
    private var root: URL
    private var indexURL: URL
    /// The account whose downloads are currently loaded, so switching accounts
    /// never exposes another user's offline library.
    private var accountKey: String?
    /// Bumped on every account switch so an in-flight download can tell it is now
    /// writing into the wrong account and stop.
    private var accountGeneration = 0
    private var files: [UUID: URL] = [:]
    private var isSyncing = false
    private var lastSyncAt: Date?
    private var loadTask: Task<Void, Never>?

    private struct LoadedIndex: @unchecked Sendable {
        let playlists: [OfflinePlaylistRecord]
        let files: [UUID: URL]
        let usageBytes: Int64
    }

    init() {
        let support = (try? FileManager.default.url(
            for: .applicationSupportDirectory,
            in: .userDomainMask,
            appropriateFor: nil,
            create: true
        )) ?? URL(fileURLWithPath: NSTemporaryDirectory())
        let base = support.appendingPathComponent("Jesty/Offline", isDirectory: true)
        try? FileManager.default.createDirectory(at: base, withIntermediateDirectories: true)
        supportRoot = base
        root = base
        indexURL = base.appendingPathComponent("index.json")
    }

    /// Points the store at the signed-in account's downloads. Each account and
    /// server gets its own folder so signing out and back in as someone else
    /// cannot list or play the previous user's offline playlists.
    func activate(accountId: UUID, serverURL: String) {
        let key = Self.storageKey(accountId: accountId, serverURL: serverURL)
        guard accountKey != key else { return }

        accountKey = key
        loadTask?.cancel()
        loadTask = nil
        let directory = supportRoot.appendingPathComponent(key, isDirectory: true)
        let newIndexURL = directory.appendingPathComponent("index.json")

        // One-time migration: the first account adopted whatever lived in the
        // pre-namespace folder, so an existing user keeps their downloads.
        if !FileManager.default.fileExists(atPath: newIndexURL.path),
           FileManager.default.fileExists(atPath: supportRoot.appendingPathComponent("index.json").path),
           let items = try? FileManager.default.contentsOfDirectory(
               at: supportRoot,
               includingPropertiesForKeys: nil
           ) {
            try? FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
            for item in items where item.lastPathComponent != key {
                try? FileManager.default.moveItem(
                    at: item,
                    to: directory.appendingPathComponent(item.lastPathComponent)
                )
            }
        }

        try? FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        var resourceURL = directory
        var values = URLResourceValues()
        values.isExcludedFromBackup = true
        try? resourceURL.setResourceValues(values)

        root = directory
        indexURL = newIndexURL
        playlists = []
        files = [:]
        usageBytes = 0
        accountGeneration += 1
        downloadingPlaylistId = nil
        progress = nil
        let generation = accountGeneration
        let rootDirectory = root
        let indexPath = indexURL
        // Reading the index and statting every downloaded file on the main
        // thread froze the first screen on a cold start. Do it off-main and
        // publish when it is ready.
        loadTask = Task { [weak self] in
            let loaded = await Task.detached(priority: .utility) {
                Self.readIndex(root: rootDirectory, indexURL: indexPath)
            }.value
            guard !Task.isCancelled, let self, generation == self.accountGeneration else {
                return
            }
            self.playlists = loaded.playlists
            self.files = loaded.files
            self.usageBytes = loaded.usageBytes
        }
    }

    /// Hides every download without deleting the files, so the same account can
    /// pick them up again after the next sign-in.
    func deactivate() {
        accountGeneration += 1
        loadTask?.cancel()
        loadTask = nil
        downloadingPlaylistId = nil
        progress = nil
        accountKey = nil
        root = supportRoot
        indexURL = supportRoot.appendingPathComponent("index.json")
        playlists = []
        files = [:]
        usageBytes = 0
    }

    // MARK: - Queries

    /// A filesystem-safe folder name for one account on one server, so downloads
    /// and queued listening-log writes never leak between accounts.
    static func storageKey(accountId: UUID, serverURL: String) -> String {
        let host = URL(string: serverURL)?.host ?? "server"
        let rawKey = "\(host)-\(accountId.uuidString)"
        return String(rawKey.map { character in
            character.isLetter || character.isNumber || character == "-" || character == "."
                ? character
                : "_"
        })
    }

    /// Waits for the on-disk index before a cold-start lookup. Playing a
    /// downloaded track right after launch must not see an empty file map.
    func ensureLoaded() async {
        await loadTask?.value
    }

    func isDownloaded(_ playlistId: UUID) -> Bool {
        playlists.contains { $0.id == playlistId }
    }

    func isDownloading(_ playlistId: UUID) -> Bool {
        downloadingPlaylistId == playlistId
    }

    func playlist(_ playlistId: UUID) -> OfflinePlaylistRecord? {
        playlists.first { $0.id == playlistId }
    }

    /// The local file for a song, or nil when it was never downloaded.
    func localURL(for songId: UUID) -> URL? {
        guard let url = files[songId] else {
            return nil
        }
        return FileManager.default.fileExists(atPath: url.path) ? url : nil
    }

    func contains(_ songId: UUID) -> Bool {
        localURL(for: songId) != nil
    }

    // MARK: - Downloading

    func download(playlist: PlaylistDetails, session: Session, preserveSavedAt: Bool = false) async {
        guard downloadingPlaylistId == nil else {
            return
        }
        guard !playlist.songs.isEmpty else {
            errorMessage = "This playlist is empty."
            return
        }
        // The files map may still be loading from disk; without waiting for it
        // a track already downloaded would be fetched again.
        await loadTask?.value
        guard let ownerId = session.tokens?.userId else { return }

        downloadingPlaylistId = playlist.id
        errorMessage = nil
        progress = OfflineDownloadProgress(
            playlistId: playlist.id,
            done: 0,
            total: playlist.songs.count
        )

        var saved: [UUID] = []
        var failure: String?
        let generation = accountGeneration

        for (index, song) in playlist.songs.enumerated() {
            if generation != accountGeneration || session.tokens?.userId != ownerId {
                failure = "The download was cancelled."
                break
            }
            if Task.isCancelled {
                failure = "The download was cancelled."
                break
            }
            // Another downloaded playlist may already keep this track. Skip it so
            // a rollback below cannot delete a file that playlist still needs.
            if localURL(for: song.id) != nil {
                progress = OfflineDownloadProgress(
                    playlistId: playlist.id,
                    done: index + 1,
                    total: playlist.songs.count
                )
                continue
            }
            do {
                try await download(song: song, session: session)
                saved.append(song.id)
            } catch {
                failure = "Could not download “\(song.title)”: \(error.localizedDescription)"
                break
            }
            progress = OfflineDownloadProgress(
                playlistId: playlist.id,
                done: index + 1,
                total: playlist.songs.count
            )
        }

        guard generation == accountGeneration, session.tokens?.userId == ownerId else {
            // The account changed mid-download: leave the partial files to the
            // previous account's folder instead of touching the new one.
            downloadingPlaylistId = nil
            progress = nil
            return
        }

        if let failure {
            for songId in saved {
                removeFile(for: songId)
            }
            errorMessage = failure
        } else {
            let previousRecord = self.playlist(playlist.id)
            playlists.removeAll { $0.id == playlist.id }
            playlists.append(OfflinePlaylistRecord(
                id: playlist.id,
                name: playlist.name,
                updatedAt: playlist.updatedAt,
                savedAt: preserveSavedAt ? (previousRecord?.savedAt ?? Date()) : Date(),
                hasCover: playlist.hasCover,
                ownerUsername: playlist.ownerUsername,
                songs: playlist.songs
            ))
            playlists.sort { $0.savedAt > $1.savedAt }
            // A song removed from the playlist no longer needs its file, unless
            // another download still keeps it.
            if let previousRecord {
                let stillNeeded = Set(playlists.flatMap { $0.songs.map(\.id) })
                for song in previousRecord.songs where !stillNeeded.contains(song.id) {
                    removeFile(for: song.id)
                }
            }
            persist()
        }

        downloadingPlaylistId = nil
        progress = nil
        updateUsage()
    }

    /// Brings every downloaded playlist in step with the server: new songs are
    /// downloaded and removed ones are forgotten. Throttled so returning to the
    /// app does not ask the server about every playlist too often.
    func syncDownloadedPlaylists(
        session: Session,
        minimumInterval: TimeInterval = 60,
        force: Bool = false
    ) async {
        guard !isSyncing, downloadingPlaylistId == nil, session.tokens != nil else { return }
        await loadTask?.value
        if !force, let lastSyncAt, Date().timeIntervalSince(lastSyncAt) < minimumInterval {
            return
        }

        let records = playlists
        guard !records.isEmpty else { return }

        isSyncing = true
        lastSyncAt = Date()
        defer { isSyncing = false }
        let generation = accountGeneration
        let ownerId = session.tokens?.userId

        for record in records {
            if Task.isCancelled || downloadingPlaylistId != nil { break }
            if generation != accountGeneration || session.tokens?.userId != ownerId { break }
            await sync(record: record, session: session)
        }
    }

    /// Pulls in the tracks a playlist gained since it was saved, right away.
    /// Called after adding a song to a playlist kept on this device; the
    /// foreground sync still catches changes made from another device.
    func syncPlaylist(_ playlistId: UUID, session: Session) async {
        guard !isSyncing, downloadingPlaylistId == nil, session.tokens != nil else { return }
        await loadTask?.value
        guard let record = playlist(playlistId) else { return }

        isSyncing = true
        lastSyncAt = Date()
        defer { isSyncing = false }
        await sync(record: record, session: session)
    }

    private func sync(record: OfflinePlaylistRecord, session: Session) async {
        let generation = accountGeneration
        guard let ownerId = session.tokens?.userId else { return }
        let details: PlaylistDetails
        do {
            details = try await session.authorized(for: ownerId) { api, token in
                try await api.playlist(id: record.id, token: token)
            }
        } catch {
            // Removed on the server or unreachable: keep the offline copy.
            return
        }
        guard generation == accountGeneration, session.tokens?.userId == ownerId else { return }
        guard !details.songs.isEmpty else { return }

        let localIds = Set(record.songs.map(\.id))
        let serverIds = Set(details.songs.map(\.id))
        if localIds != serverIds {
            await download(playlist: details, session: session, preserveSavedAt: true)
        } else if details.updatedAt != record.updatedAt {
            updateRecordMetadata(details)
        }
    }

    /// A rename or a new cover changes no songs, so only the stored details move.
    private func updateRecordMetadata(_ details: PlaylistDetails) {
        guard let index = playlists.firstIndex(where: { $0.id == details.id }) else { return }
        let current = playlists[index]
        playlists[index] = OfflinePlaylistRecord(
            id: current.id,
            name: details.name,
            updatedAt: details.updatedAt,
            savedAt: current.savedAt,
            hasCover: details.hasCover,
            ownerUsername: details.ownerUsername,
            songs: current.songs
        )
        persist()
    }

    func removePlaylist(_ playlistId: UUID) {
        guard let record = playlist(playlistId) else {
            return
        }
        playlists.removeAll { $0.id == playlistId }

        let stillNeeded = Set(playlists.flatMap { $0.songs.map(\.id) })
        for song in record.songs where !stillNeeded.contains(song.id) {
            removeFile(for: song.id)
        }
        persist()
        updateUsage()
    }

    func removeAll() {
        for record in playlists {
            for song in record.songs {
                removeFile(for: song.id)
            }
        }
        playlists = []
        files = [:]
        persist()
        updateUsage()
    }

    func clearError() {
        errorMessage = nil
    }

    // MARK: - Private

    private func download(song: Song, session: Session) async throws {
        if localURL(for: song.id) != nil {
            return
        }

        let generation = accountGeneration
        let ownerId = session.tokens?.userId
        let target = fileURL(for: song)

        let ticket = try await session.authorized(for: ownerId) { api, token in
            try await api.playbackTicket(songId: song.id, token: token)
        }
        guard generation == accountGeneration, session.tokens?.userId == ownerId else {
            throw CancellationError()
        }
        guard let baseURL = session.api?.baseURL,
              let resolved = resolvedStreamURL(ticket.streamUrl, base: baseURL),
              var components = URLComponents(url: resolved, resolvingAgainstBaseURL: true),
              components.host != nil else {
            throw OfflineError.invalidStream
        }

        if let token = ticket.ticket, !token.isEmpty {
            var items = components.queryItems ?? []
            items.removeAll { $0.name == "ticket" }
            items.append(URLQueryItem(name: "ticket", value: token))
            components.queryItems = items
        }
        guard let url = components.url else {
            throw OfflineError.invalidStream
        }

        let (temporary, response) = try await URLSession.shared.download(from: url)
        if let http = response as? HTTPURLResponse, !(200..<300).contains(http.statusCode) {
            try? FileManager.default.removeItem(at: temporary)
            throw OfflineError.http(http.statusCode)
        }

        guard generation == accountGeneration, session.tokens?.userId == ownerId else {
            // The account was switched while this file was downloading.
            try? FileManager.default.removeItem(at: temporary)
            throw CancellationError()
        }

        try? FileManager.default.removeItem(at: target)
        try FileManager.default.moveItem(at: temporary, to: target)
        files[song.id] = target
    }

    private func fileURL(for song: Song) -> URL {
        root.appendingPathComponent("\(song.id.uuidString).\(fileExtension(for: song))")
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

    private func removeFile(for songId: UUID) {
        if let url = files.removeValue(forKey: songId) {
            try? FileManager.default.removeItem(at: url)
        }
    }

    private nonisolated static func readIndex(root: URL, indexURL: URL) -> LoadedIndex {
        var loadedPlaylists: [OfflinePlaylistRecord] = []
        var loadedFiles: [UUID: URL] = [:]
        if let data = try? Data(contentsOf: indexURL),
           let index = try? JSONDecoder().decode(StoredIndex.self, from: data) {
            loadedPlaylists = index.playlists
            for (id, name) in index.files {
                guard let songId = UUID(uuidString: id) else { continue }
                let url = root.appendingPathComponent(name)
                if FileManager.default.fileExists(atPath: url.path) {
                    loadedFiles[songId] = url
                }
            }
        }
        var total: Int64 = 0
        for url in loadedFiles.values {
            if let values = try? url.resourceValues(forKeys: [.fileSizeKey]),
               let size = values.fileSize {
                total += Int64(size)
            }
        }
        return LoadedIndex(playlists: loadedPlaylists, files: loadedFiles, usageBytes: total)
    }

    private func persist() {
        let storedFiles = Dictionary(
            uniqueKeysWithValues: files.map { ($0.key.uuidString, $0.value.lastPathComponent) }
        )
        let index = StoredIndex(playlists: playlists, files: storedFiles)
        guard let data = try? JSONEncoder().encode(index) else {
            return
        }
        try? data.write(to: indexURL, options: .atomic)
    }

    private func updateUsage() {
        usageBytes = files.values.reduce(into: Int64(0)) { total, url in
            if let values = try? url.resourceValues(forKeys: [.fileSizeKey]),
               let size = values.fileSize {
                total += Int64(size)
            }
        }
    }
}

enum OfflineError: LocalizedError {
    case invalidStream
    case http(Int)

    var errorDescription: String? {
        switch self {
        case .invalidStream:
            return "The server returned an invalid stream address."
        case .http(let status):
            return "The server answered with status \(status)."
        }
    }
}
