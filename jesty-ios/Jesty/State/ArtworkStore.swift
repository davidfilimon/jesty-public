import SwiftUI
import UIKit

/// Carries an immutable `UIImage` into a background closure; UIKit images are
/// safe to read from any thread but are not formally `Sendable`.
private struct UncheckedSendable<Value>: @unchecked Sendable {
    let value: Value
}

/// Disk storage for the artwork caches, kept outside the `@MainActor` store so
/// the JPEG encode and file I/O stay off the main thread. Reads, writes and
/// deletes share one serial queue, so a delete enqueued after a write still
/// removes the file.
private enum ArtworkDisk {
    static let directory: URL? = {
        guard let root = FileManager.default.urls(for: .cachesDirectory, in: .userDomainMask).first
        else {
            return nil
        }
        let directory = root.appendingPathComponent("artwork", isDirectory: true)
        try? FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        return directory
    }()

    static let ioQueue = DispatchQueue(
        label: "com.jesty.artwork.io",
        qos: .userInitiated
    )

    static let decodeQueue: OperationQueue = {
        let queue = OperationQueue()
        queue.name = "com.jesty.artwork.decode"
        queue.qualityOfService = .userInitiated
        // Bound parallel JPEG decompressions so a burst of covers never spawns
        // dozens of threads and starves the main thread on cold launch.
        queue.maxConcurrentOperationCount = 4
        return queue
    }()

    static func url(_ kind: String, _ id: UUID) -> URL? {
        directory?.appendingPathComponent("\(kind)-\(id.uuidString)")
    }

    static func readAsync(_ kind: String, _ id: UUID) async -> UIImage? {
        guard let url = url(kind, id) else {
            return nil
        }
        let data: Data? = await withCheckedContinuation { continuation in
            ioQueue.async {
                continuation.resume(returning: try? Data(contentsOf: url))
            }
        }
        guard let data else {
            return nil
        }
        return await withCheckedContinuation { continuation in
            decodeQueue.addOperation {
                guard let image = UIImage(data: data) else {
                    continuation.resume(returning: nil)
                    return
                }
                // Decompress off the main thread so the first scroll frame never hitches.
                continuation.resume(returning: image.preparingForDisplay() ?? image)
            }
        }
    }

    static func write(_ kind: String, _ id: UUID, image: UIImage) {
        guard let url = url(kind, id) else {
            return
        }
        let source = UncheckedSendable(value: image)
        ioQueue.async {
            guard let data = source.value.jpegData(compressionQuality: 0.8) else {
                return
            }
            try? data.write(to: url, options: .atomic)
        }
    }

    static func remove(_ kind: String, _ id: UUID) {
        guard let url = url(kind, id) else {
            return
        }
        ioQueue.async {
            try? FileManager.default.removeItem(at: url)
        }
    }

    static func clear() {
        guard let directory else {
            return
        }
        ioQueue.async {
            let contents = (try? FileManager.default.contentsOfDirectory(
                at: directory,
                includingPropertiesForKeys: nil
            )) ?? []
            for url in contents {
                try? FileManager.default.removeItem(at: url)
            }
        }
    }
}

@MainActor
final class ArtworkStore: ObservableObject {
    static let shared = ArtworkStore()

    private let songCache = NSCache<NSString, UIImage>()
    private let playlistCache = NSCache<NSString, UIImage>()
    private let avatarCache = NSCache<NSString, UIImage>()
    private let nowPlayingCache = NSCache<NSString, UIImage>()
    private var songTasks: [UUID: Task<UIImage?, Never>] = [:]
    private var fullImageTasks: [UUID: Task<UIImage?, Never>] = [:]
    private var playlistTasks: [UUID: Task<UIImage?, Never>] = [:]
    private var playlistTaskRevision: [UUID: Int] = [:]
    private var avatarTasks: [UUID: Task<UIImage?, Never>] = [:]
    private var prefetchTask: Task<Void, Never>?
    private var avatarFetchedAt: [UUID: Date] = [:]
    private var avatarMissAt: [UUID: Date] = [:]
    private var playlistFetchedAt: [UUID: Date] = [:]
    private var generation = 0
    private let cacheTTL: TimeInterval = 300
    // A user without a photo is normal; avoid re-requesting the 404 on every
    // activity refresh.
    private let avatarMissTTL: TimeInterval = 120

    private init() {
        songCache.countLimit = 200
        playlistCache.countLimit = 60
        avatarCache.countLimit = 80
        // Lock-screen tiles are large; bound how many stay resident.
        nowPlayingCache.countLimit = 6
        nowPlayingCache.totalCostLimit = 24 * 1024 * 1024
    }

    /// Clears every cached image, in-flight fetch and disk entry, used on
    /// sign-out so one account's artwork never leaks into the next one.
    func reset() {
        generation &+= 1
        prefetchTask?.cancel()
        prefetchTask = nil
        songTasks.values.forEach { $0.cancel() }
        fullImageTasks.values.forEach { $0.cancel() }
        playlistTasks.values.forEach { $0.cancel() }
        avatarTasks.values.forEach { $0.cancel() }
        songTasks.removeAll()
        fullImageTasks.removeAll()
        playlistTasks.removeAll()
        playlistTaskRevision.removeAll()
        avatarTasks.removeAll()
        songCache.removeAllObjects()
        playlistCache.removeAllObjects()
        avatarCache.removeAllObjects()
        nowPlayingCache.removeAllObjects()
        avatarFetchedAt.removeAll()
        avatarMissAt.removeAll()
        playlistFetchedAt.removeAll()
        ArtworkDisk.clear()
    }

    /// Loads already-cached thumbnails from disk into memory in parallel without
    /// hitting the network, used to make cold launch instant.
    func warmFromDisk(songIds: [UUID]) async {
        let missing = songIds.filter { cachedSong($0) == nil }
        guard !missing.isEmpty else { return }
        let current = generation
        await withTaskGroup(of: (UUID, UncheckedSendable<UIImage?>).self) { group in
            for id in missing {
                group.addTask {
                    let image = await ArtworkDisk.readAsync("song", id)
                    return (id, UncheckedSendable(value: image))
                }
            }
            for await (id, wrapped) in group {
                guard current == generation else { return }
                if let image = wrapped.value {
                    songCache.setObject(image, forKey: id.uuidString as NSString)
                }
            }
        }
    }

    // Thumbnails are also kept on disk, so a cold start paints covers from the
    // previous run instead of flashing the placeholder while the server answers.
    // Disk reads always happen on ArtworkDisk's queue, never on the main thread.
    private static func readDiskAsync(_ kind: String, _ id: UUID) async -> UIImage? {
        await ArtworkDisk.readAsync(kind, id)
    }

    // The JPEG encode and write happen on ArtworkDisk's serial queue, off the
    // main thread, so the first-screen warm-up cannot stall the UI.
    private static func writeDisk(_ kind: String, _ id: UUID, image: UIImage) {
        ArtworkDisk.write(kind, id, image: image)
    }

    private static func removeDisk(_ kind: String, _ id: UUID) {
        ArtworkDisk.remove(kind, id)
    }

    func cachedSong(_ id: UUID) -> UIImage? {
        songCache.object(forKey: id.uuidString as NSString)
    }

    func cachedSongOnDisk(_ id: UUID) async -> UIImage? {
        if let cached = cachedSong(id) {
            return cached
        }
        let current = generation
        guard let image = await Self.readDiskAsync("song", id) else {
            return nil
        }
        guard current == generation else { return nil }
        songCache.setObject(image, forKey: id.uuidString as NSString)
        return image
    }

    func image(for id: UUID, session: Session) async -> UIImage? {
        if let cached = cachedSong(id) {
            return cached
        }
        if let task = songTasks[id] {
            return await task.value
        }

        let current = generation
        let task = Task<UIImage?, Never> { [weak self] in
            guard let self else { return nil }
            if let disk = await Self.readDiskAsync("song", id) {
                guard current == self.generation else { return nil }
                self.songCache.setObject(disk, forKey: id.uuidString as NSString)
                return disk
            }
            guard current == self.generation else { return nil }
            guard let source = await self.coverImage(for: id, session: session) else {
                return nil
            }
            guard current == self.generation else { return nil }
            guard let image = await Self.thumbnail(from: source) else {
                return nil
            }
            guard current == self.generation else { return nil }
            Self.writeDisk("song", id, image: image)
            return image
        }
        songTasks[id] = task
        let image = await task.value
        guard current == generation else { return nil }
        songTasks[id] = nil
        if let image {
            songCache.setObject(image, forKey: id.uuidString as NSString)
        }
        return image
    }

    /// Warms the covers for tracks that are about to play, so the player bar, the
    /// queue and the lock screen paint the artwork as the music starts instead of
    /// waiting for a request. The first few tracks also get the large lock-screen
    /// crop; the rest only need the small image lists use. A new window replaces
    /// the previous one, so a quick skip does not pile up downloads.
    func prefetch(songs: [Song], session: Session, lockScreenCount: Int = 2) {
        prefetchTask?.cancel()
        guard !songs.isEmpty else {
            prefetchTask = nil
            return
        }
        prefetchTask = Task { [weak self] in
            for (offset, song) in songs.enumerated() {
                guard !Task.isCancelled, let self else { return }
                if offset < lockScreenCount {
                    _ = await self.nowPlayingImage(for: song.id, session: session)
                } else {
                    _ = await self.image(for: song.id, session: session)
                }
            }
        }
    }

    func cachedAvatar(_ id: UUID) -> UIImage? {
        avatarCache.object(forKey: id.uuidString as NSString)
    }

    func cachedAvatarOnDisk(_ id: UUID) async -> UIImage? {
        if let cached = cachedAvatar(id) {
            return cached
        }
        let current = generation
        guard let image = await Self.readDiskAsync("avatar", id) else {
            return nil
        }
        guard current == generation else { return nil }
        // Paint the disk copy straight away, but do not mark it fresh: the caller
        // still revalidates it, otherwise an expired photo would never refresh.
        avatarCache.setObject(image, forKey: id.uuidString as NSString)
        return image
    }

    private func freshAvatar(_ id: UUID) -> UIImage? {
        guard let fetchedAt = avatarFetchedAt[id],
              Date().timeIntervalSince(fetchedAt) < cacheTTL,
              let cached = avatarCache.object(forKey: id.uuidString as NSString) else {
            return nil
        }
        return cached
    }

    func avatar(for id: UUID, session: Session) async -> UIImage? {
        if let fresh = freshAvatar(id) {
            return fresh
        }
        if let missAt = avatarMissAt[id],
           Date().timeIntervalSince(missAt) < avatarMissTTL {
            return nil
        }
        if let task = avatarTasks[id] {
            return await task.value
        }

        let current = generation
        let task = Task<UIImage?, Never> { [weak self] in
            do {
                let data = try await session.authorized { api, token in
                    try await api.avatar(userId: id, token: token)
                }
                let image = await Self.decodeThumbnail(data, size: CGSize(width: 128, height: 128))
                if let image {
                    guard let self, current == self.generation else { return nil }
                    Self.writeDisk("avatar", id, image: image)
                }
                return image
            } catch {
                return nil
            }
        }
        avatarTasks[id] = task
        let image = await task.value
        guard current == generation else { return nil }
        avatarTasks[id] = nil
        if let image {
            avatarCache.setObject(image, forKey: id.uuidString as NSString)
            avatarFetchedAt[id] = Date()
            avatarMissAt[id] = nil
        } else {
            avatarMissAt[id] = Date()
        }
        return image
    }

    func clearAvatar(_ id: UUID) {
        avatarCache.removeObject(forKey: id.uuidString as NSString)
        avatarFetchedAt[id] = nil
        avatarMissAt[id] = nil
        Self.removeDisk("avatar", id)
    }

    func clearAvatars() {
        avatarCache.removeAllObjects()
        avatarFetchedAt.removeAll()
        avatarMissAt.removeAll()
    }

    func cachedPlaylist(_ id: UUID) -> UIImage? {
        playlistCache.object(forKey: id.uuidString as NSString)
    }

    func cachedPlaylistOnDisk(_ id: UUID) async -> UIImage? {
        if let cached = cachedPlaylist(id) {
            return cached
        }
        let current = generation
        guard let image = await Self.readDiskAsync("playlist", id) else {
            return nil
        }
        guard current == generation else { return nil }
        playlistCache.setObject(image, forKey: id.uuidString as NSString)
        return image
    }

    private func freshPlaylist(_ id: UUID) -> UIImage? {
        guard let fetchedAt = playlistFetchedAt[id],
              Date().timeIntervalSince(fetchedAt) < cacheTTL,
              let cached = playlistCache.object(forKey: id.uuidString as NSString) else {
            return nil
        }
        return cached
    }

    func clearPlaylistCover(_ id: UUID) {
        playlistCache.removeObject(forKey: id.uuidString as NSString)
        playlistFetchedAt[id] = nil
        playlistTasks[id]?.cancel()
        playlistTasks[id] = nil
        playlistTaskRevision[id] = nil
        Self.removeDisk("playlist", id)
    }

    /// Square, center-cropped artwork for the lock screen / Dynamic Island,
    /// normalized to 1000×1000 so iOS has a crisp image to scale.
    func nowPlayingImage(for id: UUID, session: Session) async -> UIImage? {
        let key = id.uuidString as NSString
        if let cached = nowPlayingCache.object(forKey: key) {
            return cached
        }
        let current = generation
        guard let source = await coverImage(for: id, session: session) else {
            return nil
        }
        guard current == generation else { return nil }
        let composed = await Self.lockScreenCopy(source)
        guard current == generation else { return nil }
        nowPlayingCache.setObject(composed, forKey: key, cost: Self.byteCost(composed))
        // The full cover also seeds the small cache, so the player bar and the
        // lists paint the coming track without a second request.
        if cachedSong(id) == nil,
           let thumbnail = await Self.thumbnail(from: source) {
            guard current == generation else { return composed }
            Self.writeDisk("song", id, image: thumbnail)
            songCache.setObject(thumbnail, forKey: key)
        }
        return composed
    }

    /// The embedded cover at its original resolution (the thumbnail cache is far
    /// too small for the lock screen). Downloaded once per song and shared by the
    /// thumbnail and the lock-screen crop.
    private func coverImage(for id: UUID, session: Session) async -> UIImage? {
        if let task = fullImageTasks[id] {
            return await task.value
        }
        let current = generation
        let task = Task<UIImage?, Never> { [weak self] in
            do {
                let data = try await session.authorized { api, token in
                    try await api.cover(songId: id, token: token)
                }
                guard let self, current == self.generation else { return nil }
                return await Self.decodeImage(data)
            } catch {
                return nil
            }
        }
        fullImageTasks[id] = task
        let image = await task.value
        guard current == generation else { return nil }
        fullImageTasks[id] = nil
        return image
    }

    func playlistImage(
        for id: UUID,
        session: Session,
        revision: Int = 0,
        forceRefresh: Bool = false
    ) async -> UIImage? {
        if !forceRefresh, let fresh = freshPlaylist(id) {
            return fresh
        }
        if let task = playlistTasks[id], playlistTaskRevision[id] == revision {
            return await task.value
        }
        // A newer cover version supersedes a fetch of the previous one.
        if playlistTaskRevision[id] != revision {
            playlistTasks[id]?.cancel()
            playlistTasks[id] = nil
        }

        let current = generation
        let task = Task<UIImage?, Never> { [weak self] in
            do {
                let data = try await session.authorized { api, token in
                    try await api.playlistCover(
                        playlistId: id,
                        token: token,
                        revision: forceRefresh ? revision : nil
                    )
                }
                guard !Task.isCancelled, current == self?.generation else {
                    return nil
                }
                let image = await Self.decodeThumbnail(data, size: CGSize(width: 512, height: 512))
                guard !Task.isCancelled, current == self?.generation else {
                    return nil
                }
                // Do not let a slow old request overwrite the newer cover on disk.
                if let image, self?.playlistTaskRevision[id] == revision {
                    Self.writeDisk("playlist", id, image: image)
                }
                return image
            } catch {
                return nil
            }
        }
        playlistTasks[id] = task
        playlistTaskRevision[id] = revision
        let image = await task.value
        guard current == generation else { return nil }
        if playlistTaskRevision[id] == revision {
            playlistTasks[id] = nil
            playlistTaskRevision[id] = nil
            if let image {
                playlistCache.setObject(image, forKey: id.uuidString as NSString)
                playlistFetchedAt[id] = Date()
            }
        }
        return image
    }

    // Decoding and redrawing images is CPU work; keep it off the main thread so
    // the UI stays smooth while the library and Home feed fill in.
    private nonisolated static func decodeThumbnail(
        _ data: Data,
        size: CGSize
    ) async -> UIImage? {
        guard let image = UIImage(data: data) else {
            return nil
        }
        return await image.byPreparingThumbnail(ofSize: size) ?? image
    }

    private nonisolated static func thumbnail(from image: UIImage) async -> UIImage? {
        await image.byPreparingThumbnail(ofSize: CGSize(width: 512, height: 512)) ?? image
    }

    private nonisolated static func decodeImage(_ data: Data) async -> UIImage? {
        guard let image = UIImage(data: data) else {
            return nil
        }
        // Touch the CG image so the expensive decode happens here, not on the
        // first frame that draws it.
        _ = image.cgImage
        return image
    }

    private nonisolated static func lockScreenCopy(_ image: UIImage) async -> UIImage {
        image.preparedForLockScreen()
    }

    private static func byteCost(_ image: UIImage) -> Int {
        guard let cgImage = image.cgImage else {
            return 0
        }
        return cgImage.bytesPerRow * cgImage.height
    }
}
