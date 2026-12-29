import Foundation

/// One listening party at a time, mirroring the web client. The host publishes
/// its player and applies the songs and transport changes the members ask for;
/// everyone else polls and follows the host's queue and position. Requests are
/// relayed through the host so the shared queue still has a single writer.
@MainActor
final class PartyStore: ObservableObject {
    @Published private(set) var party: PartyState?
    @Published private(set) var busy = false
    @Published var errorMessage: String?
    @Published var notice: String?
    @Published private(set) var resolvedSongs: [UUID: Song] = [:]

    private weak var session: Session?
    private weak var player: PlayerModel?
    private weak var library: LibraryStore?

    private var loopTask: Task<Void, Never>?
    private var leaveTask: Task<Void, Never>?
    private var handledRequests: Set<UUID> = []
    private var handledCommands: Set<UUID> = []
    private var lastPublishAt = Date.distantPast
    private var publishLeadMs = 0.0

    private static let hostPublishInterval: Duration = .seconds(1)
    private static let guestPollInterval: Duration = .milliseconds(500)
    private static let maxLatencyCompensationMs = 1_500.0
    private static let leftPartyKey = "jesty.leftPartyId"

    private func readLeftPartyId() -> String? {
        UserDefaults.standard.string(forKey: Self.leftPartyKey)
    }

    private func writeLeftPartyId(_ partyId: UUID?) {
        if let partyId {
            UserDefaults.standard.set(partyId.uuidString, forKey: Self.leftPartyKey)
        } else {
            UserDefaults.standard.removeObject(forKey: Self.leftPartyKey)
        }
    }

    /// A per-install id used only to decide which client is hosting. It is
    /// deliberately separate from the presence `clientId`, because two clients
    /// signed in to the same account must not both look like the host.
    let clientId: String = {
        let key = "jesty-party-client-id"
        if let existing = UserDefaults.standard.string(forKey: key) {
            return existing
        }
        let generated = UUID().uuidString
        UserDefaults.standard.set(generated, forKey: key)
        return generated
    }()

    var isHost: Bool {
        guard let party, let userId = session?.tokens?.userId else { return false }
        return party.hostUserId == userId && party.hostClientId == clientId
    }

    /// True while this device is a guest that must follow the host's player.
    var isFollowing: Bool {
        party != nil && !isHost
    }

    var isActive: Bool { party != nil }

    func attach(session: Session, player: PlayerModel, library: LibraryStore) {
        self.session = session
        self.player = player
        self.library = library
        Task {
            // Defer party restore slightly so Home and Library own the first handshake.
            try? await Task.sleep(for: .milliseconds(800))
            await restore()
        }
    }

    /// Clears any local state without touching the server, used on sign-out.
    func reset() {
        setParty(nil)
        leaveTask = nil
        resolvedSongs.removeAll()
        errorMessage = nil
        notice = nil
    }

    /// Used by the party sheet to show song titles for requests even when the
    /// library is paged and the tracks are not held in memory.
    func knownSong(_ id: UUID) -> Song? {
        if let resolved = resolvedSongs[id] {
            return resolved
        }
        return library?.songs.first { $0.id == id }
    }

    // MARK: - Lifecycle

    private func restore() async {
        guard let session else { return }
        if let pending = leaveTask { await pending.value }
        do {
            let state = try await session.authorized { api, token in
                try await api.currentParty(token: token)
            }
            guard let state else {
                writeLeftPartyId(nil)
                return
            }
            if readLeftPartyId() == state.id.uuidString { return }
            writeLeftPartyId(nil)
            setParty(state)
            if !isHost {
                await follow(state)
            }
        } catch {
            // Either there is no party or the server predates the endpoint.
        }
    }

    private func setParty(_ state: PartyState?) {
        let changed = party?.id != state?.id
        party = state
        if let state {
            let requestIds = Array(Set(state.requests.map(\.songId)))
            let missing = requestIds.filter { resolvedSongs[$0] == nil }
            if !missing.isEmpty {
                Task { [weak self] in
                    guard let self else { return }
                    _ = await self.resolveSongs(missing)
                }
            }
        }
        guard changed else { return }
        player?.partyMembershipDidChange(isFollowing: isFollowing)

        handledRequests.removeAll()
        handledCommands.removeAll()
        loopTask?.cancel()
        loopTask = nil
        guard state != nil else { return }

        loopTask = Task { [weak self] in
            while !Task.isCancelled {
                guard let self, let id = self.party?.id else { return }
                let delay: Duration
                if self.isHost {
                    await self.publish(id)
                    delay = Self.hostPublishInterval
                } else {
                    await self.poll(id)
                    delay = Self.guestPollInterval
                }
                try? await Task.sleep(for: delay)
            }
        }
    }

    // MARK: - Host

    private func publish(_ id: UUID) async {
        guard isHost, let session, let player else { return }
        let startedAt = Date()
        lastPublishAt = startedAt
        let playing = player.isPlaying && !player.isRadio
        let leadSeconds = playing
            ? min(Self.maxLatencyCompensationMs, publishLeadMs) / 1000
            : 0

        let radioDj = player.partyRadioDjSnapshot
        let snapshot = PartyPlaybackUpdate(
            songId: player.isRadio ? nil : player.currentSong?.id,
            queue: player.isRadio ? [] : player.queue.map(\.song.id),
            queueIndex: player.isRadio ? 0 : player.queueIndex,
            queueName: player.isRadio ? "Radio" : nil,
            positionSeconds: player.clock.position + leadSeconds,
            isPlaying: playing,
            radioDjActive: radioDj != nil,
            radioDj: radioDj
        )

        do {
            let state = try await session.authorized { api, token in
                try await api.updatePartyPlayback(
                    id: id,
                    update: snapshot,
                    clientId: clientId,
                    token: token
                )
            }
            let rttMs = Date().timeIntervalSince(startedAt) * 1000
            if rttMs >= 0 && rttMs < 2_000 {
                let oneWay = min(Self.maxLatencyCompensationMs, rttMs / 2)
                publishLeadMs = publishLeadMs == 0
                    ? oneWay
                    : publishLeadMs * 0.7 + oneWay * 0.3
            }
            guard party?.id == state.id else { return }
            setParty(state)
            await applyRequests(state)
            await applyCommands(state)
        } catch let error as APIError {
            guard party?.id == id else { return }
            // 404 is a party that no longer exists; 400 is the host no longer
            // allowed to publish (for example after the server restarted).
            if case .http(404, _) = error {
                finish("The party ended.")
            } else if case .http(400, _) = error {
                finish("The party ended.")
            }
        } catch {
            // A dropped heartbeat fixes itself on the next tick.
        }
    }

    /// Applies the songs guests asked for, then acknowledges them so they do not
    /// come back on the next poll.
    private func applyRequests(_ state: PartyState) async {
        guard let session, let player else { return }
        let pending = state.requests.filter { !handledRequests.contains($0.id) }
        guard !pending.isEmpty else { return }
        // Mark every request before the first await. A publish can land while one
        // acknowledgement is in flight and would otherwise apply the rest twice.
        for request in pending {
            handledRequests.insert(request.id)
        }

        for request in pending {
            let song = await resolveSong(request.songId)
            if let song, isHost, party?.id == state.id {
                if request.mode == PartySongMode.next.rawValue {
                    player.playNext(song)
                } else {
                    player.addToQueue(song)
                }
            }

            let acknowledged = try? await session.authorized { api, token in
                try await api.acknowledgePartyRequest(
                    id: state.id,
                    requestId: request.id,
                    clientId: clientId,
                    token: token
                )
            }
            if let acknowledged {
                guard party?.id == acknowledged.id else { return }
                setParty(acknowledged)
            }
        }
    }

    // MARK: - Commands

    /// Applies the transport changes members asked for. The host is still the
    /// only writer, so after its next publish everyone is on the same queue.
    private func applyCommands(_ state: PartyState) async {
        guard let session, let player else { return }
        let pending = (state.commands ?? []).filter { !handledCommands.contains($0.id) }
        guard !pending.isEmpty else { return }

        // Mark every command before the first await. Applying one can publish and
        // re-enter this method; the remaining commands must already be handled so
        // a double-skip cannot happen.
        for command in pending {
            handledCommands.insert(command.id)
        }

        for command in pending {
            // Let the player's own change publish right away instead of waiting
            // for the next heartbeat.
            lastPublishAt = .distantPast

            switch command.action {
            case PartyCommandAction.next.rawValue:
                player.next()
            case PartyCommandAction.previous.rawValue:
                player.previous()
            case PartyCommandAction.play.rawValue:
                if !player.isPlaying {
                    player.togglePlayPause()
                }
            case PartyCommandAction.pause.rawValue:
                if player.isPlaying {
                    player.togglePlayPause()
                }
            case PartyCommandAction.seek.rawValue:
                if let position = command.positionSeconds, position.isFinite {
                    player.seek(to: position)
                }
            case PartyCommandAction.playSong.rawValue:
                if let songId = command.songId,
                   let song = await resolveSong(songId) {
                    var queue: [Song] = []
                    for id in command.queue ?? [] {
                        if id == song.id {
                            queue.append(song)
                        } else if let item = await resolveSong(id) {
                            queue.append(item)
                        }
                    }
                    if queue.isEmpty { queue = [song] }
                    var index = command.queueIndex ?? 0
                    if index < 0 || index >= queue.count || queue[index].id != song.id {
                        if let found = queue.firstIndex(where: { $0.id == song.id }) {
                            index = found
                        } else {
                            index = min(max(0, command.queueIndex ?? 0), queue.count)
                            queue.insert(song, at: index)
                        }
                    }
                    if party?.id == state.id {
                        await player.play(song, in: queue, session: session)
                    }
                }
            case PartyCommandAction.queueNext.rawValue:
                if let songId = command.songId,
                   let song = await resolveSong(songId),
                   party?.id == state.id {
                    player.playNext(song)
                }
            case PartyCommandAction.queueEnd.rawValue:
                if let songId = command.songId,
                   let song = await resolveSong(songId),
                   party?.id == state.id {
                    player.addToQueue(song)
                }
            case PartyCommandAction.queueMove.rawValue:
                if let songId = command.songId, let target = command.queueIndex {
                    player.moveQueueItem(songId: songId, to: target)
                }
            default:
                break
            }

            let acknowledged = try? await session.authorized { api, token in
                try await api.acknowledgePartyCommand(
                    id: state.id,
                    commandId: command.id,
                    clientId: clientId,
                    token: token
                )
            }
            if let acknowledged {
                guard party?.id == acknowledged.id else { return }
                setParty(acknowledged)
            }
        }
    }

    /// True while this device is a guest; the player routes transport here.
    func skipNext() async {
        await sendCommand(.next)
    }

    func skipPrevious() async {
        await sendCommand(.previous)
    }

    func setPlaying(_ playing: Bool) async {
        await sendCommand(playing ? .play : .pause)
    }

    func seek(to position: Double) async {
        await sendCommand(.seek, positionSeconds: position)
    }

    func play(song: Song, queue songs: [Song], index: Int) async {
        await sendCommand(
            .playSong,
            songId: song.id,
            queue: songs.map(\.id),
            queueIndex: index
        )
    }

    private func sendCommand(
        _ action: PartyCommandAction,
        songId: UUID? = nil,
        queue: [UUID]? = nil,
        queueIndex: Int? = nil,
        positionSeconds: Double? = nil
    ) async {
        guard let current = party, let session, isFollowing else { return }
        errorMessage = nil

        do {
            let state = try await session.authorized { api, token in
                try await api.sendPartyCommand(
                    id: current.id,
                    command: PartyCommandInput(
                        action: action.rawValue,
                        songId: songId,
                        queue: queue,
                        queueIndex: queueIndex,
                        positionSeconds: positionSeconds
                    ),
                    token: token
                )
            }
            guard party?.id == state.id else { return }
            setParty(state)
        } catch {
            errorMessage = partyErrorMessage(error, fallback: "Could not change the party playback.")
        }
    }

    // MARK: - Guest

    private func poll(_ id: UUID) async {
        guard let session else { return }
        do {
            let startedAt = Date()
            let state = try await session.authorized { api, token in
                try await api.party(id: id, token: token)
            }
            let rttMs = Date().timeIntervalSince(startedAt) * 1000
            guard party?.id == state.id else { return }
            setParty(state)
            await follow(state, networkLagMs: rttMs / 2)
        } catch let error as APIError {
            guard party?.id == id else { return }
            if case .http(404, _) = error {
                finish("The host ended the party.", pausePlayback: true)
            }
        } catch {
            // Retry on the next tick.
        }
    }

    func cachedSong(_ id: UUID, in libraryById: [UUID: Song]? = nil) -> Song? {
        if let known = resolvedSongs[id] {
            return known
        }
        if let known = libraryById?[id] ?? library?.songs.first(where: { $0.id == id }) {
            resolvedSongs[id] = known
            return known
        }
        return nil
    }

    /// A paged library does not hold every song in memory, so party snapshots
    /// (which only carry ids) resolve the missing rows from the server.
    private func resolveSong(_ id: UUID, in libraryById: [UUID: Song]? = nil) async -> Song? {
        if let known = cachedSong(id, in: libraryById) {
            return known
        }
        guard let session else { return nil }
        guard let song = try? await session.authorized({ api, token in
            try await api.song(id: id, token: token)
        }) else {
            return nil
        }
        resolvedSongs[song.id] = song
        return song
    }

    /// Resolves the queue in parallel so a guest on a paged library does not wait
    /// for one round trip per queued song before playback can start.
    private func resolveSongs(
        _ ids: [UUID],
        in libraryById: [UUID: Song]? = nil
    ) async -> [UUID: Song] {
        var result: [UUID: Song] = [:]
        var missing: [UUID] = []
        var seen = Set<UUID>()
        for id in ids where seen.insert(id).inserted {
            if let known = cachedSong(id, in: libraryById) {
                result[id] = known
            } else {
                missing.append(id)
            }
        }
        guard !missing.isEmpty, let session else { return result }
        let fetched = await withTaskGroup(of: (UUID, Song?).self) { group in
            for id in missing {
                group.addTask {
                    let song = try? await session.authorized { api, token in
                        try await api.song(id: id, token: token)
                    }
                    return (id, song)
                }
            }
            var collected: [UUID: Song] = [:]
            for await (id, song) in group {
                if let song { collected[id] = song }
            }
            return collected
        }
        for (id, song) in fetched {
            resolvedSongs[id] = song
        }
        result.merge(fetched) { _, new in new }
        return result
    }

    private func follow(_ state: PartyState, networkLagMs: Double = 0) async {
        guard !isHost, let player else { return }
        // When the snapshot landed. A guest still has to open the stream, so the
        // player adds this elapsed time back when it aligns playback. The server
        // took the snapshot before its response travelled back, so shift the
        // anchor back by the estimated download leg.
        let lagMs = min(Self.maxLatencyCompensationMs, max(0, networkLagMs))
        let receivedAt = Date().addingTimeInterval(-lagMs / 1000)
        guard let songId = state.songId else { return }
        var libraryById: [UUID: Song] = [:]
        if let songs = library?.songs {
            libraryById.reserveCapacity(songs.count)
            for song in songs {
                libraryById[song.id] = song
            }
        }
        let requested = state.queue.isEmpty ? [songId] : state.queue
        let resolved = await resolveSongs(Array(Set([songId] + requested)), in: libraryById)
        guard let song = resolved[songId] else { return }
        guard isFollowing else { return }

        var queue = requested.compactMap { resolved[$0] }
        if queue.isEmpty {
            queue = [song]
        }

        var index = state.queueIndex
        if index < 0 || index >= queue.count || queue[index].id != song.id {
            if let found = queue.firstIndex(where: { $0.id == song.id }) {
                index = found
            } else {
                index = min(max(0, state.queueIndex), queue.count)
                queue.insert(song, at: index)
            }
        }
        guard isFollowing else { return }

        // Awaited so a slow follow cannot overlap with the next poll tick.
        await player.followParty(
            song,
            queue: queue,
            index: index,
            position: state.positionSeconds,
            isPlaying: state.isPlaying,
            radioDj: state.radioDj,
            hostOnlyAudio: state.hostOnlyAudio ?? false,
            receivedAt: receivedAt
        )
    }

    // MARK: - Actions

    func host() async {
        guard let session else { return }
        busy = true
        errorMessage = nil
        notice = nil
        defer { busy = false }
        if let pending = leaveTask { await pending.value }

        do {
            let state = try await session.authorized { api, token in
                try await api.createParty(clientId: clientId, token: token)
            }
            writeLeftPartyId(nil)
            setParty(state)
            if isHost {
                // Share the current player right away instead of waiting for the
                // first heartbeat, so a guest joining now starts on the right track.
                await publish(state.id)
            } else {
                // Another client of this account already hosts; follow it.
                await follow(state)
            }
        } catch {
            errorMessage = partyErrorMessage(error, fallback: "Could not start the party.")
        }
    }

    func join(code: String) async {
        let normalized = code
            .trimmingCharacters(in: .whitespacesAndNewlines)
            .uppercased()
        guard normalized.count >= 4, let session else { return }

        busy = true
        errorMessage = nil
        notice = nil
        defer { busy = false }
        if let pending = leaveTask { await pending.value }

        do {
            let state = try await session.authorized { api, token in
                try await api.joinParty(code: normalized, token: token)
            }
            writeLeftPartyId(nil)
            setParty(state)
            if !isHost {
                await follow(state)
            }
        } catch {
            errorMessage = partyErrorMessage(error, fallback: "Could not join that party.")
        }
    }

    func leave() async {
        guard let current = party, let session else { return }
        errorMessage = nil
        writeLeftPartyId(current.id)

        // Another client of this account is the host. Leaving only stops this
        // device from following; it must not delete the party the host runs.
        let anotherClientHosts =
            current.hostUserId == session.tokens?.userId && current.hostClientId != clientId
        setParty(nil)
        notice = anotherClientHosts
            ? "Stopped following the party."
            : current.hostUserId == session.tokens?.userId
                ? "Party ended."
                : "You left the party."
        if anotherClientHosts { return }

        let task = Task { [session] in
            do {
                try await session.authorized { api, token in
                    try await api.leaveParty(id: current.id, token: token)
                }
            } catch {
                // Leaving is best effort; the local suppression stops restore.
            }
        }
        leaveTask = task
        await task.value
    }

    /// Lets the host keep the audio on this device while guests keep control.
    func setHostOnlyAudio(_ enabled: Bool) async {
        guard let current = party, let session, isHost else { return }
        errorMessage = nil
        do {
            let state = try await session.authorized { api, token in
                try await api.setPartyHostOnlyAudio(
                    id: current.id,
                    enabled: enabled,
                    clientId: clientId,
                    token: token
                )
            }
            guard party?.id == state.id else { return }
            setParty(state)
        } catch {
            errorMessage = partyErrorMessage(
                error,
                fallback: "Could not change where the audio plays."
            )
        }
    }

    /// A guest adds a song to the shared queue through a command the host applies
    /// right away, so it never waits for approval.
    func queueSong(_ song: Song, mode: PartySongMode) async {
        guard let current = party, let session, isFollowing else { return }
        errorMessage = nil
        let action: PartyCommandAction = mode == .next ? .queueNext : .queueEnd

        do {
            let state = try await session.authorized { api, token in
                try await api.sendPartyCommand(
                    id: current.id,
                    command: PartyCommandInput(
                        action: action.rawValue,
                        songId: song.id,
                        queue: nil,
                        queueIndex: nil,
                        positionSeconds: nil
                    ),
                    token: token
                )
            }
            guard party?.id == state.id else { return }
            setParty(state)
            notice = mode == .next
                ? "“\(song.title)” will play next in the party."
                : "Added “\(song.title)” to the party queue."
        } catch {
            errorMessage = partyErrorMessage(
                error,
                fallback: "Could not add that song to the party queue."
            )
        }
    }

    /// A guest moves a queued song; the host applies the new order and publishes
    /// the queue back to everyone.
    func moveQueueItem(songId: UUID, to index: Int) async {
        await sendCommand(.queueMove, songId: songId, queueIndex: index)
    }

    /// Called by the player on a track change, pause or seek so the host pushes
    /// the new state right away instead of waiting for the next heartbeat.
    func playbackChanged() {
        guard isHost else { return }
        let now = Date()
        guard now.timeIntervalSince(lastPublishAt) > 0.5 else { return }
        Task { [weak self] in
            guard let self, let id = self.party?.id else { return }
            await self.publish(id)
        }
    }

    // MARK: - Helpers

    private func finish(_ message: String, pausePlayback: Bool = false) {
        writeLeftPartyId(nil)
        setParty(nil)
        if pausePlayback {
            player?.pauseForPartyEnd()
        }
        notice = message
    }

    private func partyErrorMessage(_ error: Error, fallback: String) -> String {
        if let error = error as? APIError, case .http(404, _) = error {
            return "Listening parties need a newer server version."
        }
        let message = error.localizedDescription
        return message.isEmpty ? fallback : message
    }
}
