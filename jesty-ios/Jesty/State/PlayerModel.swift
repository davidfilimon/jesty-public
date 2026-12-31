import AVFoundation
import MediaPlayer
import UIKit

struct QueuedSong: Identifiable, Codable, @unchecked Sendable {
    let id: UUID
    let song: Song
    /// The reason the recommender gave this entry, when it came from a shelf or
    /// the radio. Nil for a track the listener chose by hand, which the server
    /// weights more strongly when it learns from the play.
    var reason: String?

    init(_ song: Song, reason: String? = nil) {
        self.id = UUID()
        self.song = song
        self.reason = reason
    }
}

/// The Up Next tuner: one tap reshapes the radio from the track that is playing.
enum UpNextTuner: String, CaseIterable, Identifiable {
    case all
    case similar
    case same
    case familiar
    case discover

    var id: String { rawValue }

    var title: String {
        switch self {
        case .all: return "All"
        case .similar: return "Similar"
        case .same: return "Same type"
        case .familiar: return "Familiar"
        case .discover: return "Discover"
        }
    }
}

/// The last song that was playing, kept in UserDefaults so the player bar is
/// still filled in after the app is closed and reopened.
private struct PersistedPlayerState: Codable, @unchecked Sendable {
    let song: Song
    let position: Double
    let duration: Double
    // The queue fields are optional so a state written before the full queue
    // was saved (only the last song) still decodes and restores as a one-track
    // queue.
    let queue: [QueuedSong]?
    let queueIndex: Int?
    let originalQueue: [QueuedSong]?
    let isShuffleEnabled: Bool?
    let upNextTuner: String?
    let playNextLane: [UUID]?
    let radioTailMode: Bool?
    let radioTailSeed: UUID?
    let radioTailStartedAt: Date?
    let radioTailAvoid: [UUID]?
}

enum RadioDJAudioError: LocalizedError {
    case playbackFailed

    var errorDescription: String? {
        "The Radio DJ clip could not be played."
    }
}

/// Plays a Radio DJ clip WAV with a short fade-in. Shared by the player (over
/// the music) and the profile's voice preview.
@MainActor
final class RadioDJAudioPlayer: NSObject, ObservableObject, AVAudioPlayerDelegate {
    @Published private(set) var isPlaying = false
    private var player: AVAudioPlayer?
    private var onFinish: (() -> Void)?

    /// Previews are user-initiated and may run before playback ever starts, so
    /// make the session audible even when the iPhone mute switch is on.
    static func activatePlaybackSession() {
        let session = AVAudioSession.sharedInstance()
        try? session.setCategory(.playback, mode: .default, options: [])
        try? session.setActive(true)
    }

    func play(
        data: Data,
        volume: Float = 1,
        fadeIn: TimeInterval = 0.06,
        startAt: TimeInterval = 0,
        onFinish: (() -> Void)? = nil
    ) throws {
        stop()
        let player = try AVAudioPlayer(data: data)
        player.delegate = self
        player.volume = 0
        player.prepareToPlay()
        let offset = max(0, startAt)
        if offset > 0 {
            if offset >= player.duration {
                // A party guest joined after the shared clip already ended.
                onFinish?()
                return
            }
            player.currentTime = offset
        }
        guard player.play() else {
            throw RadioDJAudioError.playbackFailed
        }
        player.setVolume(min(1, max(0, volume)), fadeDuration: fadeIn)
        self.player = player
        self.onFinish = onFinish
        isPlaying = true
    }

    func stop() {
        let player = self.player
        self.player = nil
        onFinish = nil
        player?.delegate = nil
        player?.stop()
        if isPlaying {
            isPlaying = false
        }
    }

    nonisolated func audioPlayerDidFinishPlaying(_ player: AVAudioPlayer, successfully flag: Bool) {
        let id = ObjectIdentifier(player)
        Task { @MainActor [weak self] in
            self?.finish(id)
        }
    }

    nonisolated func audioPlayerDecodeErrorDidOccur(_ player: AVAudioPlayer, error: Error?) {
        let id = ObjectIdentifier(player)
        Task { @MainActor [weak self] in
            self?.finish(id)
        }
    }

    private func finish(_ finishedId: ObjectIdentifier) {
        guard let current = player, ObjectIdentifier(current) == finishedId else { return }
        let callback = onFinish
        player = nil
        onFinish = nil
        isPlaying = false
        callback?()
    }
}

@MainActor
final class PlayerModel: ObservableObject {
    @Published private(set) var currentSong: Song?
    @Published private(set) var isPlaying = false
    @Published private(set) var isShuffleEnabled = false
    @Published private(set) var isRadio = false
    @Published private(set) var radioStation: RadioStation?
    @Published private(set) var radioArtwork: UIImage?
    @Published private(set) var queue: [QueuedSong] = []
    @Published private(set) var queueIndex = -1
    @Published private(set) var upNextTuner: UpNextTuner = .all
    @Published private(set) var errorMessage: String?
    /// The script and voice currently being spoken by Radio DJ, for the LIVE pill.
    @Published private(set) var radioDjBanner: String?
    @Published private(set) var radioDjVoiceLabel: String?
    @Published private(set) var isRadioDjSpeaking = false

    let clock = PlaybackClock()

    // Two decks let the next track start while the current one is still fading,
    // which is what makes a real crossfade possible on iOS. Only one deck owns
    // the transport at a time; the other is the standby deck used during a fade.
    private let deckA = AVPlayer()
    private let deckB = AVPlayer()
    private var activeDeck = 0
    private var player: AVPlayer { activeDeck == 0 ? deckA : deckB }
    private var standbyPlayer: AVPlayer { activeDeck == 0 ? deckB : deckA }
    private var originalQueue: [QueuedSong] = []
    /// Songs queued with "Play next", in the order they were picked. A new pick
    /// lands after that lane and before the rest of the queue, so repeated picks
    /// play in the order asked for instead of last-in first-out.
    private var playNextLane: [UUID] = []
    private weak var session: Session?
    /// Set by the tab shell so a downloaded track can play without the server.
    private weak var offline: OfflineStore?
    /// Set by the tab shell so a play heard offline reaches the log later.
    private weak var pendingPlays: PendingPlayStore?
    /// Set by the tab shell: the Home filters follow the listener into the radio.
    private weak var home: HomeStore?
    /// Set by the tab shell when a listening party is active.
    private weak var party: PartyStore?
    private var deckTimeObservers: [Any] = []
    private var endObserver: NSObjectProtocol?
    private var statusObservation: NSKeyValueObservation?
    private var timeControlObservers: [NSKeyValueObservation] = []
    private var presenceTask: Task<Void, Never>?
    private var loadGeneration = 0
    /// Song whose stream already needed a fresh ticket once; a second failure
    /// shows the error instead of retrying in a loop.
    private var streamRecoverySongId: UUID?
    /// True once the item for the current track has actually produced audio. The
    /// now-playing clock must not start before this, or the lock screen runs ahead
    /// of a track that is still being fetched or buffered.
    private var itemStartedPlaying = false
    /// Where the host was when the last party snapshot arrived. A guest may take
    /// a moment to open the stream, so the first tick moves playback onto where
    /// the host actually is instead of the stale published second.
    private var partySyncAnchor: (position: Double, receivedAt: Date)?
    /// True when the host kept the sound on their device; guests still follow
    /// the shared queue and transport but keep their player silent.
    private var partyHostOnlyAudio = false

    /// How many recommendations a queue owned by the radio keeps after the
    /// track playing. Topping the tail up as tracks advance, instead of waiting
    /// for the queue to run dry, means the last known song never triggers a big
    /// recommendation fetch or a burst of fresh audio.
    private static let radioTailLength = 10
    /// A queue owned by the radio: a single track was picked, or a playlist ran
    /// out. Playlists and albums keep their own length until they end.
    private var radioTailMode = false
    /// Home recommendations to keep out of a run that started from that shelf.
    private var radioTailAvoid: [UUID] = []
    /// The track the queue started from (or the last one a playlist ended on).
    /// The server leans toward its genre and toward what this listener usually
    /// plays after it, so a new start changes the recommendations.
    private var radioTailSeed: UUID?
    /// When this station started. The first request can reach the server before
    /// the seed's play row, so the server cannot always tell a new station from
    /// the previous session using only the database.
    private var radioTailStartedAt: Date?
    /// Bumped whenever a new queue replaces the current one, so a recommendation
    /// answer that arrives later cannot append to the wrong queue.
    private var radioTailGeneration = 0
    /// The fill in flight, shared so two callers ask the server only once.
    private var radioTailTask: Task<Int?, Never>?
    /// Liked songs, the library and smart playlists can hold the whole collection.
    /// Those loaded lists feed the radio tail lazily instead of being queued at once.
    private var localRadioSource: [Song] = []
    private var localRadioCursor = 0
    /// The next track's stream URL fetched while the current one is still
    /// playing, so advancing needs no ticket round trip (gapless handoff).
    private var preloadedNext: (songId: UUID, url: URL, gainDb: Double?, expiresAt: Date)?
    /// Base volume for this track after loudness normalisation; crossfade fades
    /// the player down to zero from this level.
    private var baseVolume: Float = 1
    private var audibleBaseVolume: Float { partyHostOnlyAudio ? 0 : baseVolume }
    /// ReplayGain of the active track; a positive value means it is quieter
    /// than the -14 LUFS target because the player cannot boost above volume 1.
    private var currentGainDb: Double?
    private var fadeTask: Task<Void, Never>?

    private final class CrossfadeState {
        let nextIndex: Int
        let nextSong: Song
        let outgoing: AVPlayer
        let incoming: AVPlayer
        let oldItem: AVPlayerItem?
        let newItem: AVPlayerItem
        let targetVolume: Float
        let oldStartVolume: Float
        var promoted = false
        var task: Task<Void, Never>?
        var statusObservation: NSKeyValueObservation?

        init(
            nextIndex: Int,
            nextSong: Song,
            outgoing: AVPlayer,
            incoming: AVPlayer,
            oldItem: AVPlayerItem?,
            newItem: AVPlayerItem,
            targetVolume: Float,
            oldStartVolume: Float
        ) {
            self.nextIndex = nextIndex
            self.nextSong = nextSong
            self.outgoing = outgoing
            self.incoming = incoming
            self.oldItem = oldItem
            self.newItem = newItem
            self.targetVolume = targetVolume
            self.oldStartVolume = oldStartVolume
        }
    }

    private var crossfade: CrossfadeState?
    private var crossfadeTask: Task<Void, Never>?

    // MARK: - Radio DJ

    private struct PreparedRadioDJ {
        let songId: UUID
        let intro: RadioDJIntro
        let audio: Data?

        var clipId: UUID? {
            intro.clipId.flatMap { UUID(uuidString: $0) }
        }
    }

    /// Host: the clip currently spoken, shared in party snapshots so guests can
    /// play the same voice. Guest: the host's clip this device is following.
    private struct HostRadioDJClip {
        let clipId: UUID
        let script: String
        let voiceLabel: String
        let startedAt: Date
    }

    private struct GuestRadioDJClip {
        let clipId: UUID
        let script: String
        let voiceLabel: String
        let positionSeconds: Double
        let receivedAt: Date
    }

    private static let radioDJDuckFactor: Float = 0.18
    private let radioDJClipPlayer = RadioDJAudioPlayer()
    private var radioDJPrepared: PreparedRadioDJ?
    private var hostRadioDJ: HostRadioDJClip?
    private var guestRadioDJ: GuestRadioDJClip?
    private var guestRadioDJKey: UUID?
    private var guestRadioDJTask: Task<Void, Never>?
    private var radioDJTask: Task<Void, Never>?
    private var radioDJRequestSongId: UUID?
    private var radioDJLastFailureAt: Date?
    private var radioDJLastFailureSongId: UUID?
    /// Tracks started since the DJ last spoke. Reset to 0 when the intro
    /// starts, then the track it introduced counts as the first.
    private var songsSinceDj = 0
    /// Manual skips in quick succession; the DJ stays quiet while the listener
    /// hops through tracks. Mirrors the Web and Android guards.
    private var manualSkipStreak = 0
    private var lastManualSkipAt: Date?
    private var manualSkipResetTask: Task<Void, Never>?
    /// Server capability check, loaded once per session so the player does not
    /// keep requesting intros on a server where Radio DJ is disabled.
    private var radioDJServerReady = false
    private var radioDJStatusLoaded = false
    private var radioDJStatusLoading = false
    private var radioDJStatusTask: Task<Void, Never>?
    /// 1 is normal music volume, 0.18 while a DJ clip is ducking the music.
    private var radioDJVolumeScale: Float = 1
    private var radioDJVolumeTask: Task<Void, Never>?

    /// The play the server opened for the current track, and how much of it was
    /// actually heard. Sent back as `listened` when the track ends or is skipped.
    private struct ActivePlay {
        let songId: UUID
        let sessionId: UUID
        var listenedSeconds: Double
        var lastPosition: Double
    }

    private var activePlay: ActivePlay?
    private var playSessionId = UUID()
    private var lastPlayStartedAt: Date?
    /// Set when a play was closed while the app was paused in the background; the
    /// next play press opens a fresh row for the resumed segment.
    private var needsNewPlayOnResume = false
    private var didBecomeActiveOnce = false
    private var terminateObserver: NSObjectProtocol?
    private var interruptionObserver: NSObjectProtocol?
    private var routeObserver: NSObjectProtocol?
    private var activeObserver: NSObjectProtocol?
    private var backgroundObserver: NSObjectProtocol?
    /// True when a call or another app paused playback and it should come back
    /// by itself when the interruption ends.
    private var resumesAfterInterruption = false
    /// When the interruption paused playback. A long interruption is the listener
    /// moving on, so resuming after it would be more surprising than helpful.
    private var interruptionPausedAt: Date?
    private static let interruptionResumeLimit: TimeInterval = 5 * 60

    private static let stateKey = "jesty.player.last-song"
    /// The player state lives in a file next to the offline data: a large queue
    /// would be a multi-megabyte value in UserDefaults. The key above is read as
    /// a fallback for installs upgrading from the single-song state.
    private static let stateURL: URL? = {
        guard let support = try? FileManager.default.url(
            for: .applicationSupportDirectory,
            in: .userDomainMask,
            appropriateFor: nil,
            create: true
        ) else {
            return nil
        }
        let folder = support.appendingPathComponent("Jesty", isDirectory: true)
        try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        excludeFromBackup(folder)
        return folder.appendingPathComponent("player-state.json")
    }()
    // The API uses fractional ISO dates; the cache uses the same strategy on both
    // sides so a Song round-trips through UserDefaults cleanly.
    private static let stateEncoder: JSONEncoder = {
        let encoder = JSONEncoder()
        encoder.dateEncodingStrategy = .iso8601
        return encoder
    }()
    private var lastPersistAt = Date.distantPast
    /// True when the player bar was filled from the cache but the stream has not
    /// been opened yet; the first play fetches a fresh ticket and seeks back.
    private var needsRestorePlayback = false

    /// Equalizer state and the process-wide runtime snapshot shared with the
    /// settings screen and the audio tap.
    private let equalizer: EqualizerStore

    /// Stable per-install id so the server can track this device separately from
    /// other clients signed in to the same account.
    private let clientId: String = {
        let key = "jesty-client-id"
        if let existing = UserDefaults.standard.string(forKey: key) {
            return existing
        }
        let generated = UUID().uuidString
        UserDefaults.standard.set(generated, forKey: key)
        return generated
    }()

    init() {
        // Load the saved equalizer profile and current output before any player
        // item is built, so the processing tap sees the persisted settings from
        // the first frame.
        equalizer = EqualizerStore.shared
        equalizer.refreshOutput()

        // Configure the session off the main thread so synchronous mediaserverd
        // XPC does not stall the first frame on cold launch; activateAudioSession()
        // runs on the same serial queue before playback starts.
        audioSessionQueue.async {
            let audioSession = AVAudioSession.sharedInstance()
            try? audioSession.setCategory(.playback, mode: .default, options: [])
            try? audioSession.setPreferredSampleRate(48_000)
        }

        // Register remote commands asynchronously so MPRemoteCommandCenter XPC
        // does not stall AppEnvironment initialization on cold launch.
        Task { @MainActor [weak self] in
            self?.configureRemoteCommands()
        }
        for deck in [deckA, deckB] {
            deck.automaticallyWaitsToMinimizeStalling = true
            deck.actionAtItemEnd = .pause

            // The lock screen extrapolates the elapsed time from the rate we publish.
            // While a track is still buffering the player is not actually playing, so
            // re-publish when it starts (or stalls) instead of letting the clock run
            // ahead of the audio. Only the active deck owns the published state.
            let controlObserver = deck.observe(\.timeControlStatus, options: [.new]) { [weak self, weak deck] _, _ in
                Task { @MainActor [weak self, weak deck] in
                    guard let self, let deck, deck === self.player else { return }
                    self.updateNowPlayingInfo()
                }
            }
            timeControlObservers.append(controlObserver)

            let timeObserver = deck.addPeriodicTimeObserver(
                forInterval: CMTime(seconds: 0.4, preferredTimescale: 600),
                queue: .main
            ) { [weak self, weak deck] time in
                Task { @MainActor [weak self, weak deck] in
                    guard let self, let deck, deck === self.player else { return }
                    self.handleTick(time)
                }
            }
            deckTimeObservers.append(timeObserver)
        }

        activeObserver = NotificationCenter.default.addObserver(
            forName: UIApplication.didBecomeActiveNotification,
            object: nil,
            queue: .main
        ) { [weak self] _ in
            Task { @MainActor [weak self] in
                guard let self else { return }
                // The first didBecomeActive fires during cold launch before
                // attach() finishes; attach() and MainTabView already handle
                // initial startup without contending on frame one.
                guard self.didBecomeActiveOnce else {
                    self.didBecomeActiveOnce = true
                    return
                }
                self.updateNowPlayingInfo()
                self.sendPresence()
                // Back in the app: send the plays that were heard offline.
                if let session = self.session {
                    await self.pendingPlays?.flush(session: session)
                }
                // A status probe that failed at launch (server asleep, no signal)
                // must not keep the host silent for the whole session.
                if PlaybackPreferences.radioDjEnabled {
                    self.ensureRadioDJStatus()
                }
            }
        }

        // Save the last track while it is still current; iOS may suspend the app
        // right after this notification.
        backgroundObserver = NotificationCenter.default.addObserver(
            forName: UIApplication.didEnterBackgroundNotification,
            object: nil,
            queue: .main
        ) { [weak self] _ in
            Task { @MainActor [weak self] in
                guard let self else { return }
                self.persistState()
                // Leaving the app while paused is the listener walking away, so
                // close the row now; a later suspension cannot leave it open forever.
                if !self.isPlaying, self.activePlay != nil {
                    self.needsNewPlayOnResume = true
                    await self.flushActivePlay()
                }
            }
        }

        // Best effort when iOS terminates the process: give the result request a
        // little background time so the last track is not left open.
        terminateObserver = NotificationCenter.default.addObserver(
            forName: UIApplication.willTerminateNotification,
            object: nil,
            queue: .main
        ) { [weak self] _ in
            Task { @MainActor [weak self] in
                await self?.flushActivePlay()
            }
        }

        // A phone call pauses the audio; without this the stream kept going in the
        // background and the listener came back to a track they never heard.
        // Pass object: nil so init() never touches AVAudioSession.sharedInstance()
        // synchronously on the main thread during cold launch.
        interruptionObserver = NotificationCenter.default.addObserver(
            forName: AVAudioSession.interruptionNotification,
            object: nil,
            queue: .main
        ) { [weak self] notification in
            Task { @MainActor [weak self] in
                self?.handleAudioInterruption(notification)
            }
        }

        // Pulling out headphones or losing a Bluetooth device pauses instead of
        // blasting the track out of the phone speaker.
        routeObserver = NotificationCenter.default.addObserver(
            forName: AVAudioSession.routeChangeNotification,
            object: nil,
            queue: .main
        ) { [weak self] notification in
            Task { @MainActor [weak self] in
                self?.handleRouteChange(notification)
            }
        }

        startPresenceHeartbeat()
    }

    deinit {
        presenceTask?.cancel()
        if let terminateObserver {
            NotificationCenter.default.removeObserver(terminateObserver)
        }
        if let interruptionObserver {
            NotificationCenter.default.removeObserver(interruptionObserver)
        }
        if let routeObserver {
            NotificationCenter.default.removeObserver(routeObserver)
        }
        if let activeObserver {
            NotificationCenter.default.removeObserver(activeObserver)
        }
        if let backgroundObserver {
            NotificationCenter.default.removeObserver(backgroundObserver)
        }
        crossfadeTask?.cancel()
        crossfade?.task?.cancel()
        crossfade?.statusObservation?.invalidate()
        radioDJTask?.cancel()
        guestRadioDJTask?.cancel()
        radioDJStatusTask?.cancel()
        manualSkipResetTask?.cancel()
        radioDJVolumeTask?.cancel()
        for (index, deck) in [deckA, deckB].enumerated() where index < deckTimeObservers.count {
            deck.removeTimeObserver(deckTimeObservers[index])
        }
        for observer in timeControlObservers {
            observer.invalidate()
        }
        if let endObserver {
            NotificationCenter.default.removeObserver(endObserver)
        }
    }

    /// Lets the player report presence (and the current song) for the friends
    /// panel even before anything is playing.
    func attach(_ session: Session) {
        self.session = session
        radioDJStatusTask?.cancel()
        radioDJStatusTask = nil
        radioDJStatusLoading = false
        radioDJStatusLoaded = false
        radioDJServerReady = false
        if PlaybackPreferences.radioDjEnabled {
            ensureRadioDJStatus()
        }
        restorePersistedStateIfNeeded()
        // Let Home and Library finish their initial handshake before sending the
        // first idle presence heartbeat.
        Task { [weak self] in
            try? await Task.sleep(for: .milliseconds(900))
            self?.sendPresence()
        }
    }

    func attachOffline(_ store: OfflineStore) {
        offline = store
    }

    func attachPendingPlays(_ store: PendingPlayStore) {
        pendingPlays = store
    }

    func attachHome(_ store: HomeStore) {
        home = store
    }

    func attachParty(_ store: PartyStore) {
        party = store
    }

    /// Entry point for a listening-party guest. The host owns the queue, so this
    /// bypasses the "host controls the party" guards on the public player API.
    func followParty(
        _ song: Song,
        queue songs: [Song],
        index: Int,
        position: Double,
        isPlaying playing: Bool,
        radioDj: PartyRadioDjInfo? = nil,
        hostOnlyAudio: Bool = false,
        receivedAt: Date = Date()
    ) async {
        // A follow task that was queued just before the listener left the party
        // must not hijack playback afterwards.
        guard party?.isFollowing == true, let session else { return }
        applyPartyHostOnlyAudio(hostOnlyAudio)
        // The host owns the party queue, so a guest never generates its own DJ,
        // but it can still voice the clip the host shared.
        cancelRadioDJPrefetch(clearPrepared: true)
        if guestRadioDJKey == nil {
            stopRadioDJ(restoreMusic: true)
        }
        songsSinceDj = 0
        resetRadioDJSkipStreak()
        // The host owns the party queue, so a guest never grows it with radio.
        abandonRadioTail()
        radioTailMode = false
        radioTailAvoid = []
        let entries = songs.map { QueuedSong($0) }
        let clamped = max(0, min(index, max(entries.count - 1, 0)))
        let songChanged = currentSong?.id != song.id || needsRestorePlayback
        let queueChanged = songs.map(\.id) != queue.map(\.song.id)

        if songChanged || queueChanged {
            isShuffleEnabled = false
            originalQueue = entries
            queue = entries
            queueIndex = clamped
            playNextLane = []
        } else if queueIndex != clamped {
            queueIndex = clamped
        }
        if queueChanged, !songChanged {
            persistState()
        }

        if songChanged {
            setGuestRadioDJInfo(radioDj, receivedAt: receivedAt)
            await start(
                song,
                session: session,
                resumeAt: position,
                autoplay: playing,
                partyAnchor: playing && position.isFinite ? (position, receivedAt) : nil
            )
            syncGuestRadioDJ()
            return
        }
        setGuestRadioDJInfo(radioDj, receivedAt: receivedAt)

        // The host's queue can change without a track change (a skip the guest
        // follows into the same song); keep the prefetched window in step.
        schedulePrefetch()

        // Same track: compare against where the host is *now*, not the second it
        // published, or a slow poll leaves the two streams drifting apart.
        let elapsed = playing ? max(0, Date().timeIntervalSince(receivedAt)) : 0
        let expected = position.isFinite ? position + elapsed : clock.position
        if abs(clock.position - expected) > 0.35 {
            seekLocally(to: expected)
        }
        applyFollowPlayState(playing)
        syncGuestRadioDJ()
    }

    /// Stops following the host's Radio DJ clip when the party membership ends.
    func partyMembershipDidChange(isFollowing: Bool) {
        guard !isFollowing else { return }
        let wasMuted = partyHostOnlyAudio
        clearGuestRadioDJ(restoreMusic: true)
        applyPartyHostOnlyAudio(false)
        // Leaving a host-only (silent) party must not suddenly turn the host's
        // stream up on this device.
        if wasMuted {
            pauseForPartyEnd()
        }
    }

    /// Pauses the stream without clearing the queue, used when a party guest's
    /// host ends the session while this device was following its playback.
    func pauseForPartyEnd() {
        guard isPlaying else { return }
        pauseForAnotherDevice()
    }

    /// Keeps a party guest's player running for sync while silencing its output
    /// when the host chose to play audio only on the host device.
    private func applyPartyHostOnlyAudio(_ muted: Bool) {
        guard partyHostOnlyAudio != muted else { return }
        partyHostOnlyAudio = muted
        if muted {
            clearGuestRadioDJ(restoreMusic: true)
        }
        fadeTask?.cancel()
        if crossfade == nil {
            player.volume = audibleBaseVolume * radioDJVolumeScale
        }
    }

    /// Mirrors the host's play/pause without running the presence "another
    /// device started playing" rule, which must not fight a party guest.
    private func applyFollowPlayState(_ playing: Bool) {
        guard !isRadio, currentSong != nil, playing != isPlaying else { return }
        if playing {
            isPlaying = true
            Task { @MainActor [weak self] in
                guard let self else { return }
                await self.activateAudioSessionAndWait()
                if self.isPlaying {
                    self.player.play()
                }
            }
        } else {
            cancelCrossfade()
            player.pause()
            stopRadioDJ(restoreMusic: true)
            isPlaying = false
            partySyncAnchor = nil
        }
        updateNowPlayingInfo()
        sendPresence()
    }

    func play(
        _ song: Song,
        in songs: [Song],
        session: Session,
        avoiding avoidIds: [UUID] = [],
        reason: String? = nil,
        radioSource: [Song]? = nil
    ) async {
        if let party, party.isFollowing {
            let index = songs.firstIndex { $0.id == song.id } ?? 0
            await party.play(song: song, queue: songs, index: index)
            return
        }
        self.session = session
        // Starting music by hand supersedes any pending automatic resume.
        clearInterruptionResume()
        resetRadioDJSkipStreak()
        // Only a single-track start hands the queue to the radio. A playlist or
        // an album keeps the tracks the listener chose; the radio takes over at
        // its end. `avoidIds` keeps the Home shelf a pick came from out of the run.
        abandonRadioTail()
        radioTailMode = songs.count <= 1
        playNextLane = []
        // A queue the radio owns has no order for the listener to shuffle.
        if radioTailMode {
            isShuffleEnabled = false
        }
        if radioTailMode, let radioSource, !radioSource.isEmpty {
            let sourceIndex = radioSource.firstIndex { $0.id == song.id } ?? -1
            localRadioSource = radioSource
            localRadioCursor = sourceIndex >= 0 ? sourceIndex + 1 : 0
        } else {
            localRadioSource = []
            localRadioCursor = 0
        }
        radioTailSeed = radioTailMode ? song.id : nil
        radioTailStartedAt = radioTailMode ? Date() : nil
        radioTailAvoid = radioTailMode ? avoidIds : []
        upNextTuner = .all
        var entries = songs.map { QueuedSong($0) }
        if let reason, let index = entries.firstIndex(where: { $0.song.id == song.id }) {
            entries[index].reason = reason
        }
        originalQueue = entries
        if isShuffleEnabled {
            let chosen = entries.first { $0.song.id == song.id } ?? QueuedSong(song)
            queue = [chosen] + entries.filter { $0.id != chosen.id }.shuffled()
            queueIndex = 0
        } else {
            queue = entries
            queueIndex = entries.firstIndex { $0.song.id == song.id } ?? 0
        }
        await start(song, session: session)
        await topUpRadioTail()
    }

    /// Starts a queue in a random order (the shuffle button on library/playlist).
    func shufflePlay(_ songs: [Song], session: Session) async {
        guard party?.isFollowing != true, !songs.isEmpty else {
            return
        }
        self.session = session
        clearInterruptionResume()
        resetRadioDJSkipStreak()
        isShuffleEnabled = true
        abandonRadioTail()
        radioTailMode = false
        playNextLane = []
        radioTailAvoid = []
        upNextTuner = .all
        originalQueue = songs.map { QueuedSong($0) }
        queue = originalQueue.shuffled()
        queueIndex = 0
        await start(queue[0].song, session: session)
    }

    /// Shuffle only makes sense for a queue the listener chose (a playlist or an
    /// album). A single song and a Home recommendation hand the queue to the
    /// radio, whose picks already have their own order.
    var canShuffle: Bool {
        currentSong != nil
            && !isRadio
            && !radioTailMode
            && queue.count > 1
            && party?.isFollowing != true
    }

    func toggleShuffle() {
        guard canShuffle else {
            return
        }
        cancelCrossfade()
        isShuffleEnabled.toggle()
        guard let current = currentSong else {
            return
        }
        if isShuffleEnabled {
            if originalQueue.isEmpty {
                originalQueue = queue
            }
            let currentEntry = queue.indices.contains(queueIndex) ? queue[queueIndex] : nil
            let rest = queue.filter { $0.id != currentEntry?.id }
            queue = (currentEntry.map { [$0] } ?? []) + rest.shuffled()
            queueIndex = 0
        } else {
            let restored = originalQueue.isEmpty ? queue : originalQueue
            let currentEntry = queue.indices.contains(queueIndex) ? queue[queueIndex] : nil
            queue = restored
            if let currentEntry, let index = restored.firstIndex(where: { $0.id == currentEntry.id }) {
                queueIndex = index
            } else if let index = restored.firstIndex(where: { $0.song.id == current.id }) {
                queueIndex = index
            } else {
                queueIndex = 0
            }
        }
        // Unshuffling can drop the recommendations the radio had appended.
        playNextLane = []
        persistState()
        if radioTailMode {
            Task { await topUpRadioTail() }
        }
    }

    func playQueueIndex(_ index: Int) async {
        guard queue.indices.contains(index), let session else {
            return
        }
        if let party, party.isFollowing {
            await party.play(song: queue[index].song, queue: queue.map(\.song), index: index)
            return
        }
        queueIndex = index
        await start(queue[index].song, session: session)
        await topUpRadioTail()
    }

    /// Up Next tuner: keeps everything up to the playing track and replaces only
    /// the radio tail, so one tap reshapes what follows without restarting the
    /// song. Tuning a playlist or an album hands its tail to the radio.
    func tuneUpNext(_ tuner: UpNextTuner) async {
        guard !isRadio, party?.isFollowing != true else {
            return
        }
        upNextTuner = tuner
        guard currentSong != nil, queue.indices.contains(queueIndex) else {
            return
        }

        cancelCrossfade()
        abandonRadioTail()
        let stationStartedAt = radioTailMode ? radioTailStartedAt : nil
        radioTailMode = true
        playNextLane = []
        isShuffleEnabled = false
        radioTailSeed = currentSong?.id
        radioTailStartedAt = stationStartedAt ?? Date()
        queue = Array(queue.prefix(queueIndex + 1))
        queueIndex = queue.count - 1
        if !isShuffleEnabled {
            originalQueue = queue
        }
        await topUpRadioTail()
        schedulePrefetch()
        persistState()
    }

    /// Moves a queued entry to a final index. The playing entry stays selected
    /// and the listener's order becomes the shuffle baseline.
    func moveQueueItem(from source: Int, to targetIndex: Int) {
        guard queue.indices.contains(source) else {
            return
        }
        let target = max(0, min(targetIndex, queue.count - 1))
        guard source != target else {
            return
        }
        // A guest moves the shared queue through the host, which then publishes
        // the new order back to everyone.
        if party?.isFollowing == true {
            let song = queue[source].song
            Task { await party?.moveQueueItem(songId: song.id, to: target) }
            return
        }
        moveQueuedEntry(from: source, to: target)
    }

    /// Moves a queued song to a final index. The host uses this when it applies a
    /// guest's move, and the entry playing stays selected.
    func moveQueueItem(songId: UUID, to targetIndex: Int) {
        guard
            party?.isFollowing != true,
            !queue.isEmpty,
            let source = queue.firstIndex(where: { $0.song.id == songId })
        else {
            return
        }
        let target = max(0, min(targetIndex, queue.count - 1))
        guard source != target else {
            return
        }
        moveQueuedEntry(from: source, to: target)
    }

    private func moveQueuedEntry(from source: Int, to target: Int) {
        let currentEntryId = queue.indices.contains(queueIndex) ? queue[queueIndex].id : nil
        var reordered = queue
        let item = reordered.remove(at: source)
        reordered.insert(item, at: min(target, reordered.count))
        guard reordered.map(\.id) != queue.map(\.id) else {
            return
        }
        cancelCrossfade()
        queue = reordered
        if let currentEntryId, let newIndex = reordered.firstIndex(where: { $0.id == currentEntryId }) {
            queueIndex = newIndex
        }
        // The listener's order replaces the old play-next lane and becomes the
        // baseline toggling shuffle off should restore.
        playNextLane = []
        if !isShuffleEnabled {
            originalQueue = reordered
        }
        schedulePrefetch()
        party?.playbackChanged()
        persistState()
    }

    /// Drops one queued track; the radio tops its tail back up by itself.
    func removeFromQueue(_ index: Int) {
        guard
            party?.isFollowing != true,
            queue.indices.contains(index),
            index != queueIndex
        else {
            return
        }
        cancelCrossfade()
        queue.remove(at: index)
        if index < queueIndex {
            queueIndex -= 1
        }
        if !isShuffleEnabled {
            originalQueue = queue
        }
        schedulePrefetch()
        persistState()
    }

    /// Swaps one queued track for a fresh recommendation at the same position.
    func replaceInQueue(_ index: Int) async {
        guard
            party?.isFollowing != true,
            !isRadio,
            queue.indices.contains(index),
            index != queueIndex,
            let session
        else {
            return
        }
        let target = queue[index]
        let known = queue.map(\.song.id)
        let seed = radioTailSeed ?? currentSong?.id
        let items: [Recommendation]
        do {
            items = try await session.authorized { api, token in
                try await api.recommendations(
                    exclude: Array(known.suffix(200)) + radioTailAvoid,
                    count: 5,
                    seedSongId: seed,
                    filters: radioRecommendationFilters(),
                    stationStartedAt: radioTailStartedAt,
                    token: token
                )
            }
        } catch {
            // Keep the queue as it is when the radio cannot answer.
            return
        }
        guard let replacement = items.first(where: { !known.contains($0.song.id) }) else {
            return
        }
        // The queue may have advanced while the request was in flight; only the
        // same entry, still at the same position, is replaced.
        guard queue.indices.contains(index), queue[index].id == target.id else {
            return
        }
        // Avoid both sides of the swap: the old entry leaves the queue, so without
        // this, replacing the same slot again would bounce between the same two
        // songs. The list is capped like the request's exclusion list.
        for id in [target.song.id, replacement.song.id] where !radioTailAvoid.contains(id) {
            radioTailAvoid.append(id)
        }
        if radioTailAvoid.count > 200 {
            radioTailAvoid.removeFirst(radioTailAvoid.count - 200)
        }
        cancelCrossfade()
        queue[index] = QueuedSong(replacement.song, reason: replacement.reason)
        if !isShuffleEnabled {
            originalQueue = queue
        }
        schedulePrefetch()
        persistState()
    }

    /// Starts a live internet radio station. Nothing is persisted and there is no
    /// queue: the stream plays directly in the shared player bar.
    func playRadio(_ station: RadioStation, session: Session) async {
        guard party?.isFollowing != true else {
            return
        }
        // Starting radio ends whatever song was playing in the listening log.
        finishActivePlay()
        self.session = session
        stopRadioDJ(restoreMusic: false)
        cancelRadioDJPrefetch(clearPrepared: true)
        songsSinceDj = 0
        resetRadioDJSkipStreak()
        loadGeneration += 1
        let generation = loadGeneration
        PlaybackCache.shared.cancel()
        abandonRadioTail()
        radioTailMode = false
        radioTailAvoid = []
        upNextTuner = .all
        isShuffleEnabled = false
        queue = []
        queueIndex = -1
        originalQueue = []
        playNextLane = []
        isRadio = true
        fadeTask?.cancel()
        cancelCrossfade()
        preloadedNext = nil
        baseVolume = 1
        currentGainDb = nil
        player.volume = partyHostOnlyAudio ? 0 : 1
        radioStation = station
        radioArtwork = nil
        currentSong = station.playerSong
        itemStartedPlaying = false
        clearPersistedState()
        clock.position = 0
        clock.duration = 0
        errorMessage = nil
        isPlaying = true
        await activateAudioSessionAndWait()
        updateNowPlayingInfo()
        sendPresence()

        guard let url = URL(string: station.streamUrl),
              let streamScheme = url.scheme?.lowercased(),
              streamScheme == "http" || streamScheme == "https",
              url.host != nil else {
            isPlaying = false
            errorMessage = "This station has an invalid stream address."
            return
        }

        let item = await makePlayerItem(url: url)
        guard generation == loadGeneration, isRadio, radioStation?.id == station.id else {
            return
        }
        player.replaceCurrentItem(with: item)
        player.play()
        observeStatus(of: item)
        loadRadioArtwork(station)
    }

    func togglePlayPause() {
        // A manual transport action overrides the automatic resume after a call.
        clearInterruptionResume()

        // A guest's play/pause is a command the host applies, so everyone stays
        // on the same transport.
        if let party, party.isFollowing {
            Task { await party.setPlaying(!isPlaying) }
            return
        }

        // The player bar was restored from the cache, but no stream is open yet:
        // the first play fetches a ticket and seeks back to the saved position.
        if needsRestorePlayback, let song = currentSong, let session {
            needsRestorePlayback = false
            errorMessage = nil
            let resume = clock.position
            // The listener pressed play, so the resumed segment is a real play.
            Task {
                await start(song, session: session, resumeAt: resume, recordPlay: true)
                await topUpRadioTail()
            }
            return
        }

        if isPlaying {
            fadeTask?.cancel()
            cancelCrossfade()
            // A fade-in cancelled mid-way (or a crossfade) can leave the deck at
            // volume 0; restore the audible level before pausing so Play resumes it.
            player.volume = audibleBaseVolume * radioDJVolumeScale
            player.pause()
            stopRadioDJ(restoreMusic: true)
            isPlaying = false
            // Pausing from the lock screen or another app means the listener left,
            // so close the play now and open a fresh one when they come back.
            if UIApplication.shared.applicationState != .active, activePlay != nil {
                needsNewPlayOnResume = true
                Task { await flushActivePlay() }
            }
        } else {
            errorMessage = nil
            isPlaying = true
            Task { @MainActor [weak self] in
                guard let self else { return }
                await self.activateAudioSessionAndWait()
                // A pause pressed while the session activated must win.
                if self.isPlaying {
                    self.player.play()
                }
            }
            if needsNewPlayOnResume, let song = currentSong {
                needsNewPlayOnResume = false
                beginActivePlay(for: song, at: clock.position)
            }
        }
        updateNowPlayingInfo()
        sendPresence()
        persistState()
        party?.playbackChanged()
    }

    /// A call or another app took the audio. Music pauses at once and, when the
    /// system says the interruption is over, the same track resumes where it was —
    /// unless the pause lasted longer than five minutes, in which case it stays
    /// paused so the listener does not get music out of nowhere.
    private func handleAudioInterruption(_ notification: Notification) {
        guard let info = notification.userInfo else { return }
        let rawType = (info[AVAudioSessionInterruptionTypeKey] as? NSNumber)?.uintValue ?? 0
        guard let type = AVAudioSession.InterruptionType(rawValue: rawType) else { return }

        switch type {
        case .began:
            // A call while paused must not start playback when it ends.
            guard isPlaying else {
                clearInterruptionResume()
                return
            }
            resumesAfterInterruption = true
            interruptionPausedAt = Date()
            fadeTask?.cancel()
            cancelCrossfade()
            player.volume = audibleBaseVolume * radioDJVolumeScale
            player.pause()
            stopRadioDJ(restoreMusic: true)
            isPlaying = false
            updateNowPlayingInfo()
            sendPresence()
            persistState()
            party?.playbackChanged()
        case .ended:
            guard resumesAfterInterruption else { return }
            resumesAfterInterruption = false
            let pausedAt = interruptionPausedAt
            interruptionPausedAt = nil
            // Past the limit, leave it paused: the listener has moved on.
            guard
                let pausedAt,
                Date().timeIntervalSince(pausedAt) < Self.interruptionResumeLimit
            else {
                return
            }
            let rawOptions = (info[AVAudioSessionInterruptionOptionKey] as? NSNumber)?.uintValue ?? 0
            let options = AVAudioSession.InterruptionOptions(rawValue: rawOptions)
            guard options.contains(.shouldResume) else { return }
            resumeAfterInterruption()
        @unknown default:
            break
        }
    }

    /// A fresh playback decision supersedes the pending automatic resume.
    private func clearInterruptionResume() {
        resumesAfterInterruption = false
        interruptionPausedAt = nil
    }

    /// Pauses when the route that was playing disappears (headphones unplugged,
    /// Bluetooth disconnected) so the audio does not jump to the speaker.
    private func handleRouteChange(_ notification: Notification) {
        guard
            let info = notification.userInfo,
            let rawReason = (info[AVAudioSessionRouteChangeReasonKey] as? NSNumber)?.uintValue,
            let reason = AVAudioSession.RouteChangeReason(rawValue: rawReason),
            reason == .oldDeviceUnavailable,
            isPlaying
        else {
            return
        }

        resumesAfterInterruption = false
        interruptionPausedAt = nil
        fadeTask?.cancel()
        cancelCrossfade()
        player.volume = audibleBaseVolume * radioDJVolumeScale
        player.pause()
        stopRadioDJ(restoreMusic: true)
        isPlaying = false
        updateNowPlayingInfo()
        sendPresence()
        persistState()
        party?.playbackChanged()
    }

    private func resumeAfterInterruption() {
        guard currentSong != nil else { return }
        // A party guest follows the host. If the host paused during the call, a
        // local play here would fight the next poll, so let the shared state win.
        guard party?.isFollowing != true else { return }

        if needsRestorePlayback, let song = currentSong, let session {
            needsRestorePlayback = false
            errorMessage = nil
            let resume = clock.position
            Task {
                await start(song, session: session, resumeAt: resume, recordPlay: true)
                await topUpRadioTail()
            }
            return
        }

        errorMessage = nil
        isPlaying = true
        Task { @MainActor [weak self] in
            guard let self else { return }
            await self.activateAudioSessionAndWait()
            if self.isPlaying {
                self.player.volume = self.audibleBaseVolume * self.radioDJVolumeScale
                self.player.play()
            }
        }
        if needsNewPlayOnResume, let song = currentSong {
            needsNewPlayOnResume = false
            beginActivePlay(for: song, at: clock.position)
        }
        updateNowPlayingInfo()
        sendPresence()
        persistState()
        party?.playbackChanged()
    }

    func next(auto: Bool = false) {
        guard !isRadio else {
            return
        }
        if let party, party.isFollowing {
            Task { await party.skipNext() }
            return
        }
        Task { await advance(by: 1, manual: !auto) }
    }

    /// Puts the song right after the one playing. If it is already in the queue
    /// it is moved instead of added again.
    func playNext(_ song: Song) {
        if let party, party.isFollowing {
            Task { await party.queueSong(song, mode: .next) }
            return
        }
        enqueue(song, atEnd: false)
    }

    /// Appends the song to the queue. An existing entry is moved to the end.
    func addToQueue(_ song: Song) {
        if let party, party.isFollowing {
            Task { await party.queueSong(song, mode: .end) }
            return
        }
        enqueue(song, atEnd: true)
    }

    private func enqueue(_ song: Song, atEnd: Bool) {
        guard let session else {
            return
        }

        guard !queue.isEmpty, queue.indices.contains(queueIndex) else {
            Task { await play(song, in: [song], session: session) }
            return
        }

        if queue[queueIndex].song.id == song.id {
            return
        }

        cancelCrossfade()
        var updated = queue
        let removedBefore = updated[..<queueIndex].filter { $0.song.id == song.id }.count
        updated.removeAll { $0.song.id == song.id }
        let currentIndex = queueIndex - removedBefore
        let entry = QueuedSong(song)
        if atEnd {
            updated.append(entry)
            // A track moved to the end is no longer part of the play-next lane.
            playNextLane.removeAll { $0 == song.id }
        } else {
            // Keep the picked songs in the order they were added: the new track
            // goes after the existing play-next lane and ahead of the playlist.
            let after = Array(updated.dropFirst(currentIndex + 1))
            let lane = playNextLane.filter { id in
                id != song.id && after.contains { $0.song.id == id }
            }
            let laneIds = Set(lane)
            var queuedNext = 0
            while queuedNext < after.count, laneIds.contains(after[queuedNext].song.id) {
                queuedNext += 1
            }
            updated.insert(entry, at: min(updated.count, currentIndex + 1 + queuedNext))
            playNextLane = lane + [song.id]
        }

        queue = updated
        queueIndex = currentIndex
        if !isShuffleEnabled {
            originalQueue = updated
        }
        schedulePrefetch()
        party?.playbackChanged()
        persistState()
    }

    func previous() {
        guard !isRadio else {
            return
        }
        if let party, party.isFollowing {
            Task { await party.skipPrevious() }
            return
        }
        // Past five seconds Previous restarts the track; a press in its first
        // five seconds steps to the previous one.
        if clock.position > 5 {
            seek(to: 0)
        } else {
            Task { await advance(by: -1, manual: true) }
        }
    }

    func seek(to seconds: Double) {
        guard !isRadio else {
            return
        }
        if let party, party.isFollowing {
            Task { await party.seek(to: seconds) }
            return
        }
        seekLocally(to: seconds)
    }

    private func seekLocally(to seconds: Double) {
        let limit = clock.duration > 0 ? clock.duration : seconds
        let clamped = max(0, min(seconds, limit))
        stopRadioDJ(restoreMusic: true)
        if needsRestorePlayback {
            // The restored track has no player item yet; remember the position so
            // the first play starts there.
            clock.position = clamped
            updateNowPlayingInfo()
            persistState()
            return
        }
        cancelCrossfade()
        player.seek(to: CMTime(seconds: clamped, preferredTimescale: 600))
        clock.position = clamped
        fadeTask?.cancel()
        if radioDJVolumeTask == nil {
            player.volume = audibleBaseVolume
        }
        updateNowPlayingInfo()
        party?.playbackChanged()
    }

    func stop() {
        fadeTask?.cancel()
        cancelCrossfade()
        stopRadioDJ(restoreMusic: false)
        cancelRadioDJPrefetch(clearPrepared: true)
        songsSinceDj = 0
        resetRadioDJSkipStreak()
        preloadedNext = nil
        clearInterruptionResume()
        partySyncAnchor = nil
        finishActivePlay()
        PlaybackCache.shared.cancel()
        player.pause()
        player.replaceCurrentItem(with: nil)
        currentSong = nil
        isPlaying = false
        isRadio = false
        radioStation = nil
        radioArtwork = nil
        clock.position = 0
        clock.duration = 0
        queue = []
        queueIndex = -1
        originalQueue = []
        playNextLane = []
        isShuffleEnabled = false
        errorMessage = nil
        needsRestorePlayback = false
        abandonRadioTail()
        radioTailMode = false
        radioTailAvoid = []
        MPNowPlayingInfoCenter.default().nowPlayingInfo = nil
        deactivateAudioSession()
        clearPersistedState()
        sendPresence()
    }

    private func advance(by offset: Int, manual: Bool = false) async {
        // The outgoing track is over, whether it ended or the listener skipped it.
        finishActivePlay()
        stopRadioDJ(restoreMusic: true)
        guard let session, !queue.isEmpty else {
            return
        }
        let nextIndex = queueIndex + offset
        guard queue.indices.contains(nextIndex) else {
            if offset > 0 {
                // The end of the queue is where the radio takes over. The tail
                // normally keeps this from happening; a playlist still needs the
                // first recommendation played here.
                let generation = radioTailGeneration
                radioTailMode = true
                isShuffleEnabled = false
                // The playlist ended: the radio continues from the last track heard.
                radioTailSeed = currentSong?.id
                radioTailStartedAt = Date()
                radioTailAvoid = []
                let firstRadioIndex = await topUpRadioTail()
                // A new play replaced this queue while the radio was answering;
                // that play owns playback now, so it must not be paused here.
                guard generation == radioTailGeneration else {
                    return
                }
                guard let firstRadioIndex, queue.indices.contains(firstRadioIndex) else {
                    player.pause()
                    isPlaying = false
                    sendPresence()
                    return
                }
                queueIndex = firstRadioIndex
                await start(queue[firstRadioIndex].song, session: session, manualSkip: manual)
                // The first recommended track is now the current one, which leaves
                // nine ahead; asking again tops the tail back up to ten.
                await topUpRadioTail()
            }
            return
        }
        queueIndex = nextIndex
        await start(queue[nextIndex].song, session: session, manualSkip: manual)
        await topUpRadioTail()
    }

    /// Cancels whatever fill the old queue had in flight and frees the slot for
    /// the new one. Without this the next top-up would wait on an answer that
    /// belongs to the queue the listener just left and come back empty.
    private func abandonRadioTail() {
        radioTailGeneration += 1
        radioTailTask?.cancel()
        radioTailTask = nil
        radioTailSeed = nil
        radioTailStartedAt = nil
        localRadioSource = []
        localRadioCursor = 0
    }

    private func takeLocalRadioSongs(count: Int) -> [Song] {
        guard !localRadioSource.isEmpty, count > 0 else { return [] }
        var known = Set(queue.map(\.song.id))
        var picked: [Song] = []
        while localRadioCursor < localRadioSource.count && picked.count < count {
            let song = localRadioSource[localRadioCursor]
            localRadioCursor += 1
            guard known.insert(song.id).inserted else { continue }
            picked.append(song)
        }
        if localRadioCursor >= localRadioSource.count {
            localRadioSource = []
            localRadioCursor = 0
        }
        return picked
    }

    /// Keeps `radioTailLength` recommendations queued after the song playing.
    /// The count asked for is exactly the number missing, so the queue grows a
    /// step at a time. Returns the index of the first appended track, or nil
    /// when nothing was added.
    @discardableResult
    private func topUpRadioTail() async -> Int? {
        // A fill may still be running from this queue or one that was just
        // replaced. Wait it out, then look again: its answer can have been
        // dropped, and a second skip during the request leaves the tail short.
        while let inFlight = radioTailTask {
            _ = await inFlight.value
        }

        guard
            radioTailMode,
            !isRadio,
            party?.isFollowing != true,
            let session,
            queue.indices.contains(queueIndex)
        else {
            return nil
        }
        let remaining = queue.count - 1 - queueIndex
        guard remaining < Self.radioTailLength else {
            return nil
        }

        let generation = radioTailGeneration
        let task = Task { [weak self] () -> Int? in
            guard let self else { return nil }
            let startIndex = await self.fetchRadioTail(
                session: session,
                count: Self.radioTailLength - remaining,
                avoid: self.radioTailAvoid,
                generation: generation
            )
            // Free the slot before the value is handed back, so the next caller
            // can start a fresh fill. A newer queue already replaced this task,
            // so it must not clear the slot in that case.
            if generation == self.radioTailGeneration {
                self.radioTailTask = nil
            }
            return startIndex
        }
        radioTailTask = task
        let startIndex = await task.value
        schedulePrefetch()
        persistState()
        return startIndex
    }

    /// Asks the server for tracks that are not queued yet and appends them.
    /// The answer is dropped when a new queue started while it was in flight.
    private func fetchRadioTail(
        session: Session,
        count: Int,
        avoid: [UUID],
        generation: Int
    ) async -> Int? {
        let localStart = queue.count
        var remaining = max(0, count)
        // First pull from the loaded collection source (Liked songs, library or
        // a smart playlist); the server only fills the slots it cannot cover.
        let local = takeLocalRadioSongs(count: remaining)
        if !local.isEmpty {
            radioTailSeed = local.last?.id ?? radioTailSeed
            queue.append(contentsOf: local.map { QueuedSong($0) })
            remaining -= local.count
        }
        if remaining <= 0 {
            return localStart
        }
        let queued = queue.map(\.song.id)
        let seedSongId = radioTailSeed
        let filters = radioRecommendationFilters()
        let items: [Recommendation]
        do {
            if upNextTuner == .similar, let seedSongId {
                // The Similar tuner orders the tail by how close each track's
                // measured sound is to the seed. The endpoint has no exclusion
                // list, so ask for the top of the ranking and drop what is
                // already queued below.
                items = try await session.authorized { api, token in
                    try await api.similarSongs(
                        songId: seedSongId,
                        count: max(1, min(50, remaining)),
                        token: token,
                        exclude: Array(queued.suffix(200)) + avoid
                    )
                }
            } else {
                items = try await session.authorized { api, token in
                    try await api.recommendations(
                        exclude: Array(queued.suffix(200)) + avoid,
                        count: max(1, min(50, remaining)),
                        seedSongId: seedSongId,
                        filters: filters,
                        stationStartedAt: radioTailStartedAt,
                        token: token
                    )
                }
            }
        } catch {
            // The radio is unreachable: local songs keep playing when present.
            return local.isEmpty ? nil : localStart
        }

        guard
            generation == radioTailGeneration,
            !isRadio,
            party?.isFollowing != true
        else {
            return nil
        }
        // The queue may have changed while the request was in flight.
        let known = Set(queue.map(\.song.id) + avoid)
        // Never queue more than the requested tail, even if a server returns extra.
        let fresh = items
            .filter { !known.contains($0.song.id) }
            .prefix(remaining)
            .map { QueuedSong($0.song, reason: $0.reason) }
        if fresh.isEmpty {
            return local.isEmpty ? nil : localStart
        }
        let serverStart = queue.count
        queue.append(contentsOf: fresh)
        return local.isEmpty ? serverStart : localStart
    }

    /// The Home filters with the tuner's knobs applied. A play or shuffle resets
    /// the tuner, so only a queue the listener tuned carries these overrides.
    private func radioRecommendationFilters() -> RadioRecommendationFilters? {
        // A tuner tap must still send its knobs before HomeStore has been attached
        // or loaded, so a missing store falls back to the defaults instead of nil.
        var filters = home?.filters ?? HomeFilters()
        switch upNextTuner {
        case .all, .similar, .same:
            break
        case .familiar:
            filters.familiarity = 1
        case .discover:
            filters.familiarity = 0
        }
        return RadioRecommendationFilters(home: filters, sameType: upNextTuner == .same)
    }

    private func loadRadioArtwork(_ station: RadioStation) {
        guard let raw = station.favicon, let url = URL(string: raw) else {
            return
        }
        let stationId = station.id
        Task { [weak self] in
            guard
                let (data, _) = try? await URLSession.shared.data(from: url),
                let image = UIImage(data: data)
            else {
                return
            }
            guard let self, self.radioStation?.id == stationId else {
                return
            }
            self.radioArtwork = image
            self.updateNowPlayingInfo(artwork: image)
        }
    }

    private let audioSessionQueue = DispatchQueue(
        label: "com.jesty.ios.audio-session",
        qos: .userInitiated
    )

    /// AVAudioSession.setActive talks to mediaserverd synchronously, so the work
    /// runs on a serial queue; the caller waits until the session is active
    /// before calling play(), otherwise a stream right after an interruption or
    /// alarm can be rejected by iOS.
    private func activateAudioSessionAndWait() async {
        await withCheckedContinuation { (continuation: CheckedContinuation<Void, Never>) in
            audioSessionQueue.async {
                let audioSession = AVAudioSession.sharedInstance()
                try? audioSession.setCategory(.playback, mode: .default, options: [])
                try? audioSession.setPreferredSampleRate(48_000)
                try? audioSession.setActive(true)
                Task { @MainActor in
                    EqualizerStore.shared.refreshOutput()
                }
                continuation.resume()
            }
        }
    }

    private func deactivateAudioSession() {
        audioSessionQueue.async {
            try? AVAudioSession.sharedInstance().setActive(
                false,
                options: .notifyOthersOnDeactivation
            )
        }
    }

    /// Creates an item and attaches the equalizer tap to its real audio tracks.
    /// The mix is built after the asset reports its tracks so the input
    /// parameters carry the track's ID instead of kCMPersistentTrackID_Invalid.
    private func makePlayerItem(url: URL) async -> AVPlayerItem {
        let item = AVPlayerItem(url: url)
        if let mix = await EqualizerAudioMix.make(for: item) {
            item.audioMix = mix
        }
        return item
    }

    private func start(
        _ song: Song,
        session: Session,
        resumeAt: Double = 0,
        recordPlay: Bool = true,
        autoplay: Bool = true,
        partyAnchor: (position: Double, receivedAt: Date)? = nil,
        manualSkip: Bool = false
    ) async {
        // A new track ends the previous play in the listening log first.
        finishActivePlay()
        stopRadioDJ(restoreMusic: false)
        cancelRadioDJPrefetch(clearPrepared: false)
        if let prepared = radioDJPrepared, prepared.songId != song.id {
            radioDJPrepared = nil
        }
        // Tapping a track should feel instant: switch the UI first and only then
        // fetch the playback ticket. A generation counter makes sure a slower
        // response for an older track can't override the newer one.
        loadGeneration += 1
        let generation = loadGeneration
        fadeTask?.cancel()
        cancelCrossfade()

        self.session = session
        await activateAudioSessionAndWait()
        isRadio = false
        schedulePrefetch()
        radioStation = nil
        radioArtwork = nil
        needsRestorePlayback = false
        currentSong = song
        itemStartedPlaying = false
        partySyncAnchor = partyAnchor
        clock.position = max(0, resumeAt)
        clock.duration = Double(song.durationSeconds ?? 0)
        errorMessage = nil
        isPlaying = autoplay
        persistState()
        updateNowPlayingInfo()
        sendPresence()
        party?.playbackChanged()

        // A downloaded track never needs the server, so it also starts when the
        // phone has no connection at all. Wait for the cold-start index first.
        await offline?.ensureLoaded()
        if let localURL = offline?.localURL(for: song.id)
            ?? PlaybackCache.shared.localURL(for: song) {
            let item = await makePlayerItem(url: localURL)
            guard generation == loadGeneration else {
                return
            }
            player.replaceCurrentItem(with: item)
            streamRecoverySongId = nil
            await activateAudioSessionAndWait()
            isPlaying = autoplay
            if autoplay {
                player.play()
            }
            if resumeAt > 0.5 {
                await player.seek(to: CMTime(seconds: resumeAt, preferredTimescale: 600))
                guard generation == loadGeneration else {
                    return
                }
                clock.position = resumeAt
            }
            observeEnd(of: item)
            observeStatus(of: item)
            updateNowPlayingInfo()
            beginVolume(gainDb: nil)
            handleRadioDJForTrackStart(songId: song.id, manualSkip: manualSkip)
            preloadNextTrack(after: song, session: session, generation: generation)
            if recordPlay {
                beginActivePlay(for: song, at: resumeAt)
            }
            return
        }

        do {
            let stream: (url: URL, gainDb: Double?)
            if let preloaded = preloadedNext,
               preloaded.songId == song.id,
               preloaded.expiresAt > Date().addingTimeInterval(15) {
                preloadedNext = nil
                stream = (preloaded.url, preloaded.gainDb)
            } else {
                let ticket = try await session.authorized { api, token in
                    try await api.playbackTicket(songId: song.id, token: token)
                }
                guard generation == loadGeneration else {
                    return
                }

                // `streamUrl` comes back as a server-relative path. Resolve it against
                // the API base URL and keep the absolute form, otherwise AVPlayer gets
                // a host-less URL when the components are rebuilt.
                guard
                    let baseURL = session.api?.baseURL,
                    let resolved = resolvedStreamURL(ticket.streamUrl, base: baseURL),
                    var components = URLComponents(url: resolved, resolvingAgainstBaseURL: true),
                    components.host != nil
                else {
                    errorMessage = "The server returned an invalid stream address."
                    isPlaying = false
                    return
                }

                if let token = ticket.ticket, !token.isEmpty {
                    var items = components.queryItems ?? []
                    items.removeAll { $0.name == "ticket" }
                    items.append(URLQueryItem(name: "ticket", value: token))
                    components.queryItems = items
                }
                guard let url = components.url else {
                    errorMessage = "The server returned an invalid stream address."
                    isPlaying = false
                    return
                }

                guard generation == loadGeneration else {
                    return
                }
                stream = (url, ticket.gainDb)
            }

            let item = await makePlayerItem(url: stream.url)
            guard generation == loadGeneration else {
                return
            }
            player.replaceCurrentItem(with: item)
            streamRecoverySongId = nil
            await activateAudioSessionAndWait()
            // A pause pressed while the ticket was loading must win over autoplay.
            let shouldPlay = autoplay && isPlaying
            isPlaying = shouldPlay
            if shouldPlay {
                player.play()
            }
            if resumeAt > 0.5 {
                await player.seek(to: CMTime(seconds: resumeAt, preferredTimescale: 600))
                guard generation == loadGeneration else {
                    return
                }
                clock.position = resumeAt
            }
            observeEnd(of: item)
            observeStatus(of: item)
            updateNowPlayingInfo()
            beginVolume(gainDb: stream.gainDb)
            handleRadioDJForTrackStart(songId: song.id, manualSkip: manualSkip)
            preloadNextTrack(after: song, session: session, generation: generation)

            if recordPlay {
                beginActivePlay(for: song, at: resumeAt)
            }
        } catch {
            guard generation == loadGeneration else {
                return
            }
            isPlaying = false
            errorMessage = error.localizedDescription
            updateNowPlayingInfo()
        }
    }

    /// Sets the normalised volume for a newly started track. With crossfade on
    /// it starts silent and ramps up instead of popping in at full level.
    private func beginVolume(gainDb: Double?) {
        fadeTask?.cancel()
        currentGainDb = gainDb
        let normalised = PlaybackPreferences.volume(for: gainDb)
        baseVolume = normalised
        // Radio DJ ducking scales the normalised level instead of replacing it.
        let target = audibleBaseVolume * radioDJVolumeScale
        if PlaybackPreferences.crossfadeSeconds > 0, isPlaying {
            player.volume = 0
            fadePlayerVolume(to: target, over: min(0.5, PlaybackPreferences.crossfadeSeconds * 0.25))
        } else {
            player.volume = target
        }
    }

    private func fadePlayerVolume(to target: Float, over duration: Double) {
        fadeTask?.cancel()
        let start = player.volume
        let totalSteps = max(1, Int(duration * 20))
        let stepDuration = max(0.01, duration / Double(totalSteps))
        fadeTask = Task { @MainActor [weak self] in
            for step in 1...totalSteps {
                if Task.isCancelled { return }
                let progress = Float(step) / Float(totalSteps)
                self?.player.volume = start + (target - start) * progress
                try? await Task.sleep(for: .seconds(stepDuration))
            }
        }
    }

    /// Starts a crossfade when the current track is in its final window and there
    /// is a queued track after it. The ticket/preload may need a moment, so the
    /// work runs in a task guarded by the load generation.
    private func startCrossfadeIfPossible(session: Session, maxDuration: Double) {
        guard crossfade == nil, crossfadeTask == nil else { return }
        let nextIndex = queueIndex + 1
        guard queue.indices.contains(nextIndex) else { return }
        let nextSong = queue[nextIndex].song
        let generation = loadGeneration
        crossfadeTask = Task { @MainActor [weak self, weak session] in
            guard let self, let session else { return }
            let stream = await self.resolveCrossfadeStream(
                nextSong,
                session: session,
                generation: generation
            )
            guard let stream else {
                self.crossfadeTask = nil
                return
            }
            guard
                !Task.isCancelled,
                generation == self.loadGeneration,
                self.crossfade == nil,
                self.isPlaying,
                !self.isRadio,
                self.party?.isFollowing != true,
                self.queue.indices.contains(nextIndex),
                self.queueIndex + 1 == nextIndex,
                self.queue[nextIndex].song.id == nextSong.id
            else {
                self.crossfadeTask = nil
                return
            }
            let item = await self.makePlayerItem(url: stream.url)
            guard
                !Task.isCancelled,
                generation == self.loadGeneration,
                self.crossfade == nil,
                self.isPlaying,
                !self.isRadio,
                self.party?.isFollowing != true,
                self.queue.indices.contains(nextIndex),
                self.queueIndex + 1 == nextIndex,
                self.queue[nextIndex].song.id == nextSong.id
            else {
                self.crossfadeTask = nil
                return
            }
            let remaining = self.clock.duration > 0
                ? self.clock.duration - self.clock.position
                : maxDuration
            let duration = max(0.25, min(maxDuration, remaining > 0.1 ? remaining : maxDuration))
            self.crossfadeTask = nil
            self.beginCrossfade(
                nextIndex: nextIndex,
                nextSong: nextSong,
                stream: stream,
                item: item,
                duration: duration
            )
        }
    }

    private func resolveCrossfadeStream(
        _ song: Song,
        session: Session,
        generation: Int
    ) async -> (url: URL, gainDb: Double?)? {
        if let localURL = offline?.localURL(for: song.id)
            ?? PlaybackCache.shared.localURL(for: song) {
            return (localURL, nil)
        }
        if let preloaded = preloadedNext,
           preloaded.songId == song.id,
           preloaded.expiresAt > Date().addingTimeInterval(15) {
            preloadedNext = nil
            return (preloaded.url, preloaded.gainDb)
        }
        guard let ticket = try? await session.authorized({ api, token in
            try await api.playbackTicket(songId: song.id, token: token)
        }) else { return nil }
        guard generation == loadGeneration else { return nil }
        guard
            let baseURL = session.api?.baseURL,
            let resolved = resolvedStreamURL(ticket.streamUrl, base: baseURL),
            var components = URLComponents(url: resolved, resolvingAgainstBaseURL: true),
            components.host != nil
        else { return nil }
        if let token = ticket.ticket, !token.isEmpty {
            var items = components.queryItems ?? []
            items.removeAll { $0.name == "ticket" }
            items.append(URLQueryItem(name: "ticket", value: token))
            components.queryItems = items
        }
        guard let url = components.url else { return nil }
        return (url, ticket.gainDb)
    }

    private func beginCrossfade(
        nextIndex: Int,
        nextSong: Song,
        stream: (url: URL, gainDb: Double?),
        item newItem: AVPlayerItem,
        duration: Double
    ) {
        let outgoing = player
        let incoming = standbyPlayer
        currentGainDb = stream.gainDb
        let targetVolume = PlaybackPreferences.volume(for: stream.gainDb)
        let oldStart = max(outgoing.volume, 0.0001)
        incoming.volume = 0
        incoming.replaceCurrentItem(with: newItem)
        incoming.play()
        let state = CrossfadeState(
            nextIndex: nextIndex,
            nextSong: nextSong,
            outgoing: outgoing,
            incoming: incoming,
            oldItem: outgoing.currentItem,
            newItem: newItem,
            targetVolume: targetVolume,
            oldStartVolume: oldStart
        )
        state.statusObservation = newItem.observe(\.status, options: [.new]) { [weak self] observed, _ in
            guard observed.status == .failed else { return }
            Task { @MainActor [weak self] in
                self?.abortCrossfade(failedItem: observed)
            }
        }
        crossfade = state
        // Switch the queue/UI to the incoming track as soon as the overlap
        // starts. The outgoing deck keeps fading underneath, so the last few
        // seconds belong to the next song and a skip moves past it instead of
        // replaying it from the start.
        guard promoteCrossfade(state) else {
            next(auto: true)
            return
        }
        let steps = max(1, Int(duration * 20))
        let stepDuration = duration / Double(steps)
        state.task = Task { @MainActor [weak self] in
            guard let self else { return }
            for step in 1...steps {
                if Task.isCancelled { return }
                guard self.crossfade === state, self.player === incoming else { return }
                let progress = Float(step) / Float(steps)
                let angle = progress * .pi / 2
                let duck = self.radioDJVolumeScale
                outgoing.volume = oldStart * cos(angle) * duck
                incoming.volume = targetVolume * sin(angle) * duck
                try? await Task.sleep(for: .seconds(stepDuration))
            }
            guard !Task.isCancelled, self.crossfade === state else { return }
            self.completeCrossfade(state)
        }
    }

    /// Makes the incoming deck the active track while its audio is already
    /// fading in over the outgoing deck. The outgoing deck stays alive until
    /// the fade finishes so the overlap remains audible.
    @discardableResult
    private func promoteCrossfade(_ state: CrossfadeState) -> Bool {
        guard crossfade === state, !state.promoted else { return state.promoted }
        let incoming = state.incoming
        guard incoming.currentItem === state.newItem, state.newItem.status != .failed else {
            state.task?.cancel()
            state.statusObservation?.invalidate()
            crossfade = nil
            resetStandbyDeck()
            if player.currentItem === state.oldItem {
                player.volume = audibleBaseVolume * radioDJVolumeScale
            }
            return false
        }
        let position = incoming.currentTime().seconds
        activeDeck = activeDeck == 0 ? 1 : 0
        // `player` is the incoming deck now; the outgoing deck keeps playing
        // as the standby deck until the fade completes.
        player.volume = min(max(incoming.volume, 0), state.targetVolume)
        baseVolume = state.targetVolume
        fadeTask?.cancel()
        finishActivePlay()
        queueIndex = state.nextIndex
        currentSong = state.nextSong
        loadGeneration += 1
        let generation = loadGeneration
        preloadedNext = nil
        itemStartedPlaying = player.timeControlStatus == .playing
        isPlaying = true
        clock.position = position.isFinite ? max(0, position) : 0
        clock.duration = Double(state.nextSong.durationSeconds ?? 0)
        if let item = player.currentItem {
            let itemDuration = item.duration.seconds
            if itemDuration.isFinite, itemDuration > 0 {
                clock.duration = itemDuration
            }
            observeEnd(of: item)
            observeStatus(of: item)
        }
        updateNowPlayingInfo()
        sendPresence()
        party?.playbackChanged()
        persistState()
        schedulePrefetch()
        if let session {
            preloadNextTrack(after: state.nextSong, session: session, generation: generation)
        }
        beginActivePlay(for: state.nextSong, at: clock.position)
        handleRadioDJForTrackStart(songId: state.nextSong.id)
        state.promoted = true
        Task { [weak self] in
            await self?.topUpRadioTail()
        }
        return true
    }

    /// Stops the old deck after the overlap finishes; the active state already
    /// belongs to the incoming track.
    private func completeCrossfade(_ state: CrossfadeState) {
        guard crossfade === state else { return }
        crossfade = nil
        state.task?.cancel()
        state.task = nil
        state.statusObservation?.invalidate()
        let outgoing = state.outgoing
        outgoing.pause()
        outgoing.replaceCurrentItem(with: nil)
        outgoing.volume = 0
        if player.currentItem === state.newItem {
            baseVolume = state.targetVolume
            player.volume = audibleBaseVolume * radioDJVolumeScale
        }
    }

    private func abortCrossfade(failedItem: AVPlayerItem) {
        guard let state = crossfade, state.newItem === failedItem else { return }
        state.task?.cancel()
        state.statusObservation?.invalidate()
        crossfade = nil
        let failedActive = state.promoted && player.currentItem === state.newItem
        resetStandbyDeck()
        if failedActive {
            next(auto: true)
        } else if player.currentItem === state.oldItem {
            player.volume = audibleBaseVolume * radioDJVolumeScale
        }
    }

    private func resetStandbyDeck() {
        standbyPlayer.pause()
        standbyPlayer.replaceCurrentItem(with: nil)
        standbyPlayer.volume = 0
    }

    private func cancelCrossfade() {
        crossfadeTask?.cancel()
        crossfadeTask = nil
        if let state = crossfade {
            state.task?.cancel()
            state.statusObservation?.invalidate()
            crossfade = nil
            if state.promoted {
                if player.currentItem === state.newItem {
                    player.volume = audibleBaseVolume * radioDJVolumeScale
                }
            } else if player.currentItem === state.oldItem {
                player.volume = audibleBaseVolume * radioDJVolumeScale
            }
        }
        resetStandbyDeck()
    }

    /// Fetches the next queued track's stream URL in the background. The ticket
    /// stays valid for 30 minutes, so the next transition can start without
    /// waiting on the server. It is also kept for loudness gain.
    private func preloadNextTrack(after song: Song, session: Session, generation: Int) {
        let nextIndex = queueIndex + 1
        guard queue.indices.contains(nextIndex), generation == loadGeneration else {
            return
        }
        let nextSong = queue[nextIndex].song
        if let preloaded = preloadedNext,
           preloaded.songId == nextSong.id,
           preloaded.expiresAt > Date().addingTimeInterval(15) { return }
        if offline?.localURL(for: nextSong.id) != nil
            || PlaybackCache.shared.localURL(for: nextSong) != nil {
            preloadedNext = nil
            return
        }
        Task { @MainActor [weak self, weak session] in
            guard let self, let session else { return }
            guard let ticket = try? await session.authorized({ api, token in
                try await api.playbackTicket(songId: nextSong.id, token: token)
            }) else { return }
            guard
                generation == self.loadGeneration,
                self.queue.indices.contains(nextIndex),
                self.queue[nextIndex].song.id == nextSong.id,
                let baseURL = session.api?.baseURL,
                let resolved = resolvedStreamURL(ticket.streamUrl, base: baseURL),
                var components = URLComponents(url: resolved, resolvingAgainstBaseURL: true),
                components.host != nil
            else { return }
            if let token = ticket.ticket, !token.isEmpty {
                var items = components.queryItems ?? []
                items.removeAll { $0.name == "ticket" }
                items.append(URLQueryItem(name: "ticket", value: token))
                components.queryItems = items
            }
            guard let url = components.url else { return }
            self.preloadedNext = (nextSong.id, url, ticket.gainDb, ticket.expiresAt)
        }
    }

    /// Opens a new listening-log row for a track that is starting (or resuming).
    private func beginActivePlay(for song: Song, at position: Double) {
        // A play feeds the recommender, so Home must rebuild its shelves next time
        // it appears instead of showing the set from before this listen.
        home?.markStale()
        // Carries the recommender's reason when this entry came from a shelf or
        // the radio, so the server can weigh a hand-picked play more strongly.
        let entry = queue.indices.contains(queueIndex) ? queue[queueIndex] : nil
        let recommendationReason = entry?.song.id == song.id ? entry?.reason : nil
        let playSession = currentPlaySession()
        let pendingGeneration = pendingPlays?.currentGeneration
        activePlay = ActivePlay(
            songId: song.id,
            sessionId: playSession,
            listenedSeconds: 0,
            lastPosition: position
        )
        Task { [weak self, weak session] in
            guard let self, let session else { return }
            do {
                try await session.authorized { api, token in
                    try await api.recordPlay(
                        songId: song.id,
                        sessionId: playSession,
                        recommendationReason: recommendationReason,
                        token: token
                    )
                }
                // The server is answering again: drain anything kept from an
                // offline stretch, oldest first.
                await self.pendingPlays?.flush(session: session)
            } catch {
                // A downloaded track plays without the server, so a play heard
                // offline is kept on the phone instead of being dropped.
                if PendingPlayStore.isRetryableFailure(error) {
                    self.pendingPlays?.queuePlay(
                        songId: song.id,
                        sessionId: playSession,
                        generation: pendingGeneration
                    )
                }
            }
        }
    }

    /// Closes the open listening-log row in the background (track change, skip).
    private func finishActivePlay() {
        guard let play = takeActivePlay() else {
            return
        }
        let listened = listenedSeconds(for: play)
        Task { [weak self] in
            await self?.sendResult(play, listened: listened)
        }
    }

    /// Awaits the request, so sign-out and termination can close the row first.
    func flushActivePlay() async {
        guard let play = takeActivePlay() else {
            return
        }
        let listened = listenedSeconds(for: play)
        let app = UIApplication.shared
        var backgroundTask = UIBackgroundTaskIdentifier.invalid
        if app.applicationState != .active {
            // Give iOS a chance to finish the request before it suspends us, and
            // end the task ourselves if the system deadline fires.
            backgroundTask = app.beginBackgroundTask(withName: "jesty-play-result") {
                if backgroundTask != .invalid {
                    app.endBackgroundTask(backgroundTask)
                    backgroundTask = .invalid
                }
            }
        }
        await sendResult(play, listened: listened)
        if backgroundTask != .invalid {
            app.endBackgroundTask(backgroundTask)
        }
    }

    /// The server recomputes completed/skipped from the duration when it knows it;
    /// these flags are the fallback for tracks without a duration.
    private func sendResult(_ play: ActivePlay, listened: Int) async {
        guard let session else {
            return
        }
        let completed = listened >= 30
        let pendingGeneration = pendingPlays?.currentGeneration
        do {
            try await session.authorized { api, token in
                try await api.recordListened(
                    songId: play.songId,
                    sessionId: play.sessionId,
                    listenedSeconds: listened,
                    completed: completed,
                    skipped: !completed,
                    token: token
                )
            }
            // The server is answering again: drain anything kept from an
            // offline stretch, oldest first.
            await pendingPlays?.flush(session: session)
        } catch {
            // Keep the result so the listen still counts once the server answers.
            if PendingPlayStore.isRetryableFailure(error) {
                pendingPlays?.queueResult(
                    songId: play.songId,
                    sessionId: play.sessionId,
                    listenedSeconds: listened,
                    completed: completed,
                    generation: pendingGeneration
                )
            }
        }
    }

    private func takeActivePlay() -> ActivePlay? {
        let play = activePlay
        activePlay = nil
        return play
    }

    private func listenedSeconds(for play: ActivePlay) -> Int {
        max(0, Int(play.listenedSeconds.rounded()))
    }

    /// Rotates the session after a 30-minute gap, matching the web and the
    /// server's session definition, so one sitting groups its plays.
    private func currentPlaySession() -> UUID {
        let now = Date()
        if let last = lastPlayStartedAt, now.timeIntervalSince(last) > 30 * 60 {
            playSessionId = UUID()
        }
        lastPlayStartedAt = now
        return playSessionId
    }

    private func handleTick(_ time: CMTime) {
        // Nothing loaded (e.g. signed out on the login screen): skip the whole
        // tick so the periodic observer costs no main-thread work.
        guard player.currentItem != nil || isPlaying || isRadio else { return }

        let seconds = time.seconds
        if seconds.isFinite, clock.position != seconds {
            clock.position = seconds
        }
        // The first tick after the audio really starts is when the lock screen may
        // begin counting. Publishing it later than this would leave the OS clock
        // frozen for a whole second on a short buffer.
        if isPlaying, !itemStartedPlaying, player.timeControlStatus == .playing {
            itemStartedPlaying = true
            applyPartySyncAnchor()
            updateNowPlayingInfo()
        }
        // Track the seconds actually heard; a seek makes a large jump, which is
        // deliberately not counted.
        if isPlaying, !isRadio, seconds.isFinite, var play = activePlay {
            let delta = seconds - play.lastPosition
            if delta > 0, delta <= 2 {
                play.listenedSeconds += delta
            }
            play.lastPosition = seconds
            activePlay = play
        }
        if let itemDuration = player.currentItem?.duration.seconds,
           itemDuration.isFinite,
           itemDuration > 0 {
            clock.duration = itemDuration
        }
        // Crossfade: start the next queued track on the standby deck before this
        // one ends and ramp both volumes together. Unlike the previous fade-out /
        // fade-in handoff this actually overlaps the two tracks.
        if isPlaying, !isRadio, clock.duration > 0, seconds.isFinite {
            let crossfadeSeconds = PlaybackPreferences.crossfadeSeconds
            let remaining = clock.duration - seconds
            if crossfadeSeconds > 0,
               remaining > 0.15,
               remaining <= crossfadeSeconds,
               crossfade == nil,
               crossfadeTask == nil,
               party?.isFollowing != true,
               let session {
                startCrossfadeIfPossible(session: session, maxDuration: min(remaining, crossfadeSeconds))
            }
        }
        // Radio DJ: prefetch the next track's intro near the end of this one and
        // drop the feature cleanly when the listener turns it off in settings.
        syncRadioDJEnabledState()
        if isPlaying, !isRadio, seconds.isFinite {
            maybePrefetchRadioDJ()
        }
        // Keep the cache fresh without writing to UserDefaults every tick.
        if isPlaying, !isRadio, Date().timeIntervalSince(lastPersistAt) > 5 {
            persistState()
        }
    }

    /// The first tick after a followed track really starts is the right moment
    /// to align with the host: the stream is open, so the elapsed load time can
    /// be added to the snapshot position instead of starting behind the party.
    private func applyPartySyncAnchor() {
        guard let anchor = partySyncAnchor else { return }
        partySyncAnchor = nil
        guard isPlaying, anchor.position.isFinite else { return }
        let expected = anchor.position + max(0, Date().timeIntervalSince(anchor.receivedAt))
        if abs(clock.position - expected) > 0.35 {
            seekLocally(to: expected)
        }
    }

    // MARK: - Radio DJ

    /// The host's current Radio DJ clip, published in the party snapshot so
    /// every guest with Radio DJ enabled hears the same voice.
    var partyRadioDjSnapshot: PartyRadioDjUpdate? {
        guard let clip = hostRadioDJ, isRadioDjSpeaking else { return nil }
        return PartyRadioDjUpdate(
            clipId: clip.clipId,
            script: clip.script,
            voiceLabel: clip.voiceLabel,
            positionSeconds: max(0, Date().timeIntervalSince(clip.startedAt))
        )
    }

    /// Called by the profile when the enable toggle or frequency changes, so the
    /// host reacts immediately instead of waiting for the next playback tick.
    func radioDjPreferencesDidChange() {
        syncRadioDJEnabledState()
    }

    /// Stops the current spoken intro and brings the music back up. Used by the
    /// LIVE pill in the now-playing screen.
    func muteRadioDJ() {
        stopRadioDJ(restoreMusic: true)
    }

    private func syncRadioDJEnabledState() {
        guard !PlaybackPreferences.radioDjEnabled else { return }
        if guestRadioDJ != nil || guestRadioDJKey != nil || guestRadioDJTask != nil {
            clearGuestRadioDJ(restoreMusic: true)
        }
        if isRadioDjSpeaking || radioDJPrepared != nil || radioDJTask != nil {
            cancelRadioDJPrefetch(clearPrepared: true)
            stopRadioDJ(restoreMusic: true)
        }
    }

    private func cancelRadioDJPrefetch(clearPrepared: Bool) {
        radioDJTask?.cancel()
        radioDJTask = nil
        radioDJRequestSongId = nil
        if clearPrepared {
            radioDJPrepared = nil
        }
    }

    /// Called by the profile once it has fresh status, so a probe that failed
    /// earlier cannot leave the player permanently silent.
    func applyRadioDJStatus(_ status: RadioDJStatus?) {
        guard let status else { return }
        radioDJStatusLoaded = true
        radioDJServerReady = status.isAvailable
    }

    private func ensureRadioDJStatus() {
        guard !radioDJStatusLoaded, !radioDJStatusLoading else { return }
        guard let session, session.tokens != nil else { return }
        radioDJStatusLoading = true
        radioDJStatusTask = Task { @MainActor [weak self, weak session] in
            guard let self, let session else { return }
            defer {
                self.radioDJStatusLoading = false
                self.radioDJStatusTask = nil
            }
            do {
                let status = try await session.authorized { api, token in
                    try await api.radioDjStatus(token: token)
                }
                guard !Task.isCancelled else { return }
                self.applyRadioDJStatus(status)
                if !self.radioDJServerReady,
                   PlaybackPreferences.radioDjEnabled,
                   !status.enabled || !status.ttsConfigured {
                    PlaybackPreferences.radioDjEnabled = false
                    self.radioDjPreferencesDidChange()
                }
            } catch {
                guard !Task.isCancelled else { return }
                // A failed probe leaves the status unloaded so the next foreground
                // or track change retries instead of silencing the host forever.
                self.radioDJServerReady = false
            }
        }
    }

    private func resetRadioDJSkipStreak() {
        manualSkipStreak = 0
        lastManualSkipAt = nil
        manualSkipResetTask?.cancel()
        manualSkipResetTask = nil
    }

    private func recordRadioDJTrackStart(manual: Bool) {
        guard manual else {
            manualSkipStreak = 0
            manualSkipResetTask?.cancel()
            manualSkipResetTask = nil
            return
        }
        let now = Date()
        if let lastManualSkipAt, now.timeIntervalSince(lastManualSkipAt) <= 120 {
            manualSkipStreak += 1
        } else {
            manualSkipStreak = 1
        }
        lastManualSkipAt = now
        manualSkipResetTask?.cancel()
        manualSkipResetTask = Task { @MainActor [weak self] in
            try? await Task.sleep(for: .seconds(5))
            guard !Task.isCancelled else { return }
            self?.manualSkipStreak = 0
        }
    }

    /// Fetches the intro for the next queued track once the cadence says it is
    /// due and the current track is close enough to its end.
    private func maybePrefetchRadioDJ() {
        guard PlaybackPreferences.radioDjEnabled else { return }
        guard !isRadio, !needsRestorePlayback, isPlaying, currentSong != nil else { return }
        guard party?.isFollowing != true else { return }
        guard let session, session.tokens != nil else { return }
        ensureRadioDJStatus()
        guard radioDJServerReady else { return }
        // Do not burn TTS requests while the listener is skipping through tracks,
        // but let the host come back once the listener settles on one track.
        if manualSkipStreak >= 3 {
            if let lastManualSkipAt, Date().timeIntervalSince(lastManualSkipAt) < 6 {
                return
            }
            manualSkipStreak = 0
        }
        let nextIndex = queueIndex + 1
        guard queue.indices.contains(nextIndex) else { return }
        let nextSong = queue[nextIndex].song
        if let prepared = radioDJPrepared {
            if prepared.songId == nextSong.id {
                return
            }
            radioDJPrepared = nil
        }
        guard songsSinceDj >= PlaybackPreferences.radioDjEverySongs else { return }
        if let requestSongId = radioDJRequestSongId, radioDJTask != nil {
            if requestSongId == nextSong.id { return }
            cancelRadioDJPrefetch(clearPrepared: false)
        }
        // A failure stays quiet but is retried after a short pause.
        if radioDJLastFailureSongId == nextSong.id,
           let failedAt = radioDJLastFailureAt,
           Date().timeIntervalSince(failedAt) < 15 {
            return
        }
        let duration = clock.duration
        if duration > 67 {
            let remaining = duration - clock.position
            guard clock.position >= 12, remaining <= 55, remaining > 0.15 else { return }
        }
        let previousSongId = currentSong?.id
        let localHour = Calendar.current.component(.hour, from: Date())
        let generation = loadGeneration
        radioDJRequestSongId = nextSong.id
        radioDJTask = Task { @MainActor [weak self, weak session] in
            guard let self, let session else { return }
            defer {
                if self.radioDJRequestSongId == nextSong.id {
                    self.radioDJTask = nil
                    self.radioDJRequestSongId = nil
                }
            }
            do {
                let intro = try await session.authorized { api, token in
                    try await api.radioDjIntro(
                        nextSongId: nextSong.id,
                        previousSongId: previousSongId,
                        localHour: localHour,
                        token: token
                    )
                }
                guard !Task.isCancelled,
                      generation == self.loadGeneration,
                      PlaybackPreferences.radioDjEnabled,
                      self.queue.indices.contains(nextIndex),
                      self.queueIndex + 1 == nextIndex,
                      self.queue[nextIndex].song.id == nextSong.id,
                      self.currentSong?.id != nextSong.id
                else { return }
                var audio: Data?
                if intro.hasAudio, let audioUrl = intro.audioUrl, !audioUrl.isEmpty {
                    do {
                        audio = try await session.authorized { api, token in
                            try await api.radioDjClipData(audioUrl: audioUrl, token: token)
                        }
                    } catch {
                        if Task.isCancelled { return }
                        guard generation == self.loadGeneration else { return }
                        self.radioDJLastFailureAt = Date()
                        self.radioDJLastFailureSongId = nextSong.id
                        return
                    }
                }
                guard !Task.isCancelled,
                      generation == self.loadGeneration,
                      PlaybackPreferences.radioDjEnabled,
                      self.queue.indices.contains(nextIndex),
                      self.queueIndex + 1 == nextIndex,
                      self.queue[nextIndex].song.id == nextSong.id
                else { return }
                self.radioDJPrepared = PreparedRadioDJ(
                    songId: nextSong.id,
                    intro: intro,
                    audio: audio
                )
                self.radioDJLastFailureAt = nil
                self.radioDJLastFailureSongId = nil
            } catch {
                if Task.isCancelled { return }
                guard generation == self.loadGeneration else { return }
                self.radioDJLastFailureAt = Date()
                self.radioDJLastFailureSongId = nextSong.id
            }
        }
    }

    /// Counts the newly started track and speaks the prepared intro when it
    /// belongs to this track. Missing or unplayable clips never block playback.
    private func handleRadioDJForTrackStart(songId: UUID, manualSkip: Bool = false) {
        stopRadioDJ(restoreMusic: false)
        let prepared = radioDJPrepared
        radioDJPrepared = nil
        guard party?.isFollowing != true, !isRadio else {
            resetRadioDJSkipStreak()
            return
        }
        recordRadioDJTrackStart(manual: manualSkip)
        songsSinceDj += 1
        if manualSkip && manualSkipStreak >= 3 {
            cancelRadioDJPrefetch(clearPrepared: true)
            return
        }
        guard isPlaying, PlaybackPreferences.radioDjEnabled, radioDJServerReady else { return }
        guard let prepared, prepared.songId == songId else { return }
        guard let audio = prepared.audio, !audio.isEmpty else { return }
        let script = prepared.intro.script.trimmingCharacters(in: .whitespacesAndNewlines)
        radioDjBanner = script.isEmpty ? nil : script
        radioDjVoiceLabel = prepared.intro.voiceLabel
        isRadioDjSpeaking = true
        setRadioDJDucked(true)
        do {
            try radioDJClipPlayer.play(data: audio, volume: radioDJHostVolume()) { [weak self] in
                self?.finishRadioDJClip()
            }
            // Reset the cadence; the track this intro just introduced is the
            // first song of the new run.
            songsSinceDj = 1
            hostRadioDJ = prepared.clipId.map {
                HostRadioDJClip(
                    clipId: $0,
                    script: script,
                    voiceLabel: prepared.intro.voiceLabel ?? "",
                    startedAt: Date()
                )
            }
        } catch {
            // A clip that cannot be decoded simply restores the music.
            finishRadioDJClip()
        }
    }

    private func finishRadioDJClip() {
        hostRadioDJ = nil
        guard isRadioDjSpeaking || radioDjBanner != nil || radioDjVoiceLabel != nil else { return }
        isRadioDjSpeaking = false
        radioDjBanner = nil
        radioDjVoiceLabel = nil
        setRadioDJDucked(false)
    }

    /// Stores the host's latest shared clip and, for a guest with Radio DJ
    /// enabled, starts it at the host's current position.
    private func setGuestRadioDJInfo(_ info: PartyRadioDjInfo?, receivedAt: Date) {
        guard party?.isFollowing == true,
              PlaybackPreferences.radioDjEnabled,
              !partyHostOnlyAudio,
              let info
        else {
            clearGuestRadioDJ(restoreMusic: true)
            return
        }
        guestRadioDJ = GuestRadioDJClip(
            clipId: info.clipId,
            script: info.script,
            voiceLabel: info.voiceLabel,
            positionSeconds: info.positionSeconds,
            receivedAt: receivedAt
        )
    }

    private func syncGuestRadioDJ() {
        guard party?.isFollowing == true, !partyHostOnlyAudio else { return }
        guard PlaybackPreferences.radioDjEnabled, let current = guestRadioDJ else {
            clearGuestRadioDJ(restoreMusic: true)
            return
        }
        if guestRadioDJKey == current.clipId { return }
        guard let session else {
            clearGuestRadioDJ(restoreMusic: true)
            return
        }
        let clipId = current.clipId
        guestRadioDJTask?.cancel()
        stopRadioDJ(restoreMusic: true)
        guestRadioDJKey = clipId
        let script = current.script.trimmingCharacters(in: .whitespacesAndNewlines)
        let banner = script.isEmpty ? nil : current.script
        let voiceLabel = current.voiceLabel
        let startAt = max(0, current.positionSeconds + Date().timeIntervalSince(current.receivedAt))
        guestRadioDJTask = Task { @MainActor [weak self, weak session] in
            guard let self, let session else { return }
            let data: Data
            do {
                data = try await session.authorized { api, token in
                    try await api.radioDjClipData(
                        audioUrl: "/api/radio-dj/clips/\(clipId.uuidString)",
                        token: token
                    )
                }
            } catch {
                guard !Task.isCancelled, self.guestRadioDJKey == clipId else { return }
                self.guestRadioDJTask = nil
                self.guestRadioDJKey = nil
                return
            }
            guard !Task.isCancelled,
                  self.party?.isFollowing == true,
                  PlaybackPreferences.radioDjEnabled,
                  self.guestRadioDJKey == clipId
            else { return }
            self.guestRadioDJTask = nil
            guard !data.isEmpty else {
                self.finishGuestRadioDJClip(clipId)
                return
            }
            self.radioDjBanner = banner
            self.radioDjVoiceLabel = voiceLabel
            self.isRadioDjSpeaking = true
            self.setRadioDJDucked(true)
            do {
                try self.radioDJClipPlayer.play(
                    data: data,
                    volume: self.radioDJHostVolume(),
                    startAt: startAt
                ) { [weak self] in
                    self?.finishGuestRadioDJClip(clipId)
                }
            } catch {
                self.finishGuestRadioDJClip(clipId)
            }
        }
    }

    private func finishGuestRadioDJClip(_ clipId: UUID) {
        guard guestRadioDJKey == clipId else { return }
        guard isRadioDjSpeaking || radioDjBanner != nil || radioDjVoiceLabel != nil else { return }
        isRadioDjSpeaking = false
        radioDjBanner = nil
        radioDjVoiceLabel = nil
        setRadioDJDucked(false)
    }

    private func clearGuestRadioDJ(restoreMusic: Bool) {
        let hadGuestClip = guestRadioDJKey != nil || guestRadioDJTask != nil
        guestRadioDJ = nil
        guestRadioDJKey = nil
        guestRadioDJTask?.cancel()
        guestRadioDJTask = nil
        guard hadGuestClip else { return }
        let wasSpeaking = isRadioDjSpeaking || radioDJClipPlayer.isPlaying || radioDjBanner != nil || radioDjVoiceLabel != nil
        radioDJClipPlayer.stop()
        isRadioDjSpeaking = false
        radioDjBanner = nil
        radioDjVoiceLabel = nil
        if restoreMusic && wasSpeaking {
            setRadioDJDucked(false)
        }
    }

    private func stopRadioDJ(restoreMusic: Bool) {
        hostRadioDJ = nil
        let wasSpeaking = isRadioDjSpeaking || radioDJClipPlayer.isPlaying
        radioDJClipPlayer.stop()
        let clearUI = isRadioDjSpeaking || radioDjBanner != nil || radioDjVoiceLabel != nil
        isRadioDjSpeaking = false
        if clearUI {
            radioDjBanner = nil
            radioDjVoiceLabel = nil
        }
        if restoreMusic {
            if wasSpeaking {
                setRadioDJDucked(false)
            }
        } else {
            radioDJVolumeTask?.cancel()
            radioDJVolumeTask = nil
            radioDJVolumeScale = 1
        }
    }

    /// Keeps the host clip in proportion when the music is a quiet master.
    /// Host clips are mastered at -16 LUFS, so without this a quiet track
    /// (positive ReplayGain that cannot be boosted above volume 1) plays far
    /// below the voice and the host suddenly sounds much too loud.
    private func radioDJHostVolume() -> Float {
        guard let gainDb = currentGainDb, gainDb.isFinite, gainDb > 0 else { return 1 }
        return Float(min(1, max(0.25, pow(10, -gainDb / 20))))
    }

    /// Smoothly ducks the music under the DJ (180 ms) and restores it (1.05 s).
    private func setRadioDJDucked(_ ducked: Bool) {
        radioDJVolumeTask?.cancel()
        let startScale = radioDJVolumeScale
        let targetScale: Float = ducked ? Self.radioDJDuckFactor : 1
        let duration: Double = ducked ? 0.18 : 1.05
        if crossfade == nil {
            fadeTask?.cancel()
        }
        let startVolume = player.volume
        let targetVolume = audibleBaseVolume * targetScale
        radioDJVolumeTask = Task { @MainActor [weak self] in
            guard let self else { return }
            let steps = max(1, Int(duration * 20))
            let stepDuration = duration / Double(steps)
            for step in 1...steps {
                if Task.isCancelled { return }
                let progress = Float(step) / Float(steps)
                self.radioDJVolumeScale = startScale + (targetScale - startScale) * progress
                if self.crossfade == nil {
                    self.player.volume = startVolume + (targetVolume - startVolume) * progress
                }
                try? await Task.sleep(for: .seconds(stepDuration))
            }
            guard !Task.isCancelled else { return }
            self.radioDJVolumeScale = targetScale
            if self.crossfade == nil {
                self.player.volume = targetVolume
            }
            self.radioDJVolumeTask = nil
        }
    }

    // MARK: - Last-song cache

    /// Warms the rolling cache around the queue the selected tuner produced.
    private func schedulePrefetch() {
        guard let session else { return }
        PlaybackCache.shared.prefetch(
            queue: queue,
            index: queueIndex,
            session: session,
            isRadio: isRadio,
            offline: offline
        )
        guard !isRadio else { return }
        // Covers are part of the track too: warming them with the audio means the
        // player bar, the queue and the lock screen paint the artwork the moment a
        // track starts instead of waiting for a request.
        ArtworkStore.shared.prefetch(
            songs: PlaybackCache.window(queue: queue, index: queueIndex),
            session: session
        )
    }

    private func persistState() {
        guard !isRadio, let song = currentSong else {
            return
        }
        let state = PersistedPlayerState(
            song: song,
            position: clock.position,
            duration: clock.duration,
            queue: queue,
            queueIndex: queueIndex,
            // When shuffle is off the queue is its own baseline, so saving a
            // second copy would only double the file.
            originalQueue: isShuffleEnabled ? originalQueue : nil,
            isShuffleEnabled: isShuffleEnabled,
            upNextTuner: upNextTuner.rawValue,
            playNextLane: playNextLane.isEmpty ? nil : playNextLane,
            radioTailMode: radioTailMode,
            radioTailSeed: radioTailSeed,
            radioTailStartedAt: radioTailStartedAt,
            radioTailAvoid: radioTailAvoid.isEmpty ? nil : radioTailAvoid
        )
        guard let data = try? Self.stateEncoder.encode(state) else {
            return
        }
        if let url = Self.stateURL {
            try? data.write(to: url, options: .atomic)
            UserDefaults.standard.removeObject(forKey: Self.stateKey)
        } else {
            UserDefaults.standard.set(data, forKey: Self.stateKey)
        }
        lastPersistAt = Date()
    }

    private func clearPersistedState() {
        if let url = Self.stateURL {
            try? FileManager.default.removeItem(at: url)
        }
        UserDefaults.standard.removeObject(forKey: Self.stateKey)
    }

    /// Fills the player bar with the last track and its queue from the previous
    /// run. The stream itself is not opened until the user presses play, so
    /// launching does not need a network call. The queue can be large, so read
    /// and decode the state file off the main thread.
    private func restorePersistedStateIfNeeded() {
        guard currentSong == nil else {
            return
        }
        let url = Self.stateURL
        let legacy = UserDefaults.standard.data(forKey: Self.stateKey)
        Task { [weak self] in
            let state = await Task.detached(priority: .userInitiated) { () -> PersistedPlayerState? in
                let data = url.flatMap { try? Data(contentsOf: $0) } ?? legacy
                guard let data else { return nil }
                let decoder = JSONDecoder()
                decoder.dateDecodingStrategy = .iso8601
                return try? decoder.decode(PersistedPlayerState.self, from: data)
            }.value
            guard let self, self.currentSong == nil, let state else { return }
            self.applyPersistedState(state)
        }
    }

    private func applyPersistedState(_ state: PersistedPlayerState) {
        guard currentSong == nil else {
            return
        }

        var entries: [QueuedSong]
        if let saved = state.queue, !saved.isEmpty {
            entries = saved
        } else {
            entries = [QueuedSong(state.song)]
        }
        let restoredIndex: Int
        if let savedIndex = state.queueIndex,
           entries.indices.contains(savedIndex),
           entries[savedIndex].song.id == state.song.id {
            restoredIndex = savedIndex
        } else if let found = entries.firstIndex(where: { $0.song.id == state.song.id }) {
            restoredIndex = found
        } else {
            entries.insert(QueuedSong(state.song), at: 0)
            restoredIndex = 0
        }

        currentSong = state.song
        queue = entries
        queueIndex = restoredIndex
        originalQueue = state.originalQueue.flatMap { $0.isEmpty ? nil : $0 } ?? entries
        playNextLane = state.playNextLane ?? []
        isShuffleEnabled = state.isShuffleEnabled ?? false
        upNextTuner = state.upNextTuner.flatMap(UpNextTuner.init(rawValue:)) ?? .all
        radioTailMode = state.radioTailMode ?? false
        radioTailSeed = state.radioTailSeed
        radioTailStartedAt = state.radioTailStartedAt
        radioTailAvoid = state.radioTailAvoid ?? []
        isRadio = false
        radioStation = nil
        radioArtwork = nil
        isPlaying = false
        needsRestorePlayback = true
        errorMessage = nil
        clock.position = max(0, state.position)
        clock.duration = state.duration > 0
            ? state.duration
            : Double(state.song.durationSeconds ?? 0)
        updateNowPlayingInfo()
    }

    private func observeStatus(of item: AVPlayerItem) {
        statusObservation?.invalidate()
        statusObservation = item.observe(\.status, options: [.new]) { [weak self] item, _ in
            guard item.status == .failed else {
                return
            }
            Task { @MainActor [weak self] in
                guard let self else {
                    return
                }
                // A streaming ticket expires after 30 minutes. A track resumed
                // after a long pause fails with the old URL; fetch a fresh ticket
                // once and continue from the same position.
                if await self.recoverFromStreamFailure(item: item) {
                    return
                }
                self.isPlaying = false
                self.errorMessage = item.error?.localizedDescription
                    ?? "This song could not be played."
                self.updateNowPlayingInfo()
                self.sendPresence()
            }
        }
    }

    /// Returns true when a fresh ticket was requested and playback restarted.
    private func recoverFromStreamFailure(item: AVPlayerItem) async -> Bool {
        guard item === player.currentItem,
              !isRadio,
              let song = currentSong,
              let session,
              streamRecoverySongId != song.id,
              offline?.localURL(for: song.id) == nil,
              PlaybackCache.shared.localURL(for: song) == nil
        else {
            return false
        }
        let wasPlaying = isPlaying || item === player.currentItem && player.timeControlStatus != .paused
        let current = player.currentTime().seconds
        let resume = current.isFinite && current > 0 ? current : clock.position
        streamRecoverySongId = song.id
        let generation = loadGeneration
        guard let ticket = try? await session.authorized({ api, token in
            try await api.playbackTicket(songId: song.id, token: token)
        }) else {
            isPlaying = false
            errorMessage = "Could not continue streaming this song."
            return true
        }
        guard generation == loadGeneration, currentSong?.id == song.id else { return true }
        guard
            let baseURL = session.api?.baseURL,
            let resolved = resolvedStreamURL(ticket.streamUrl, base: baseURL),
            var components = URLComponents(url: resolved, resolvingAgainstBaseURL: true),
            components.host != nil
        else {
            isPlaying = false
            errorMessage = "The server returned an invalid stream address."
            return true
        }
        if let token = ticket.ticket, !token.isEmpty {
            var items = components.queryItems ?? []
            items.removeAll { $0.name == "ticket" }
            items.append(URLQueryItem(name: "ticket", value: token))
            components.queryItems = items
        }
        guard let url = components.url else {
            isPlaying = false
            errorMessage = "The server returned an invalid stream address."
            return true
        }
        let newItem = await makePlayerItem(url: url)
        guard generation == loadGeneration, currentSong?.id == song.id else { return true }
        player.replaceCurrentItem(with: newItem)
        observeEnd(of: newItem)
        observeStatus(of: newItem)
        if resume > 0.5 {
            await player.seek(to: CMTime(seconds: min(resume, clock.duration > 0 ? clock.duration : resume), preferredTimescale: 600))
        }
        currentGainDb = ticket.gainDb
        baseVolume = PlaybackPreferences.volume(for: ticket.gainDb)
        player.volume = audibleBaseVolume * radioDJVolumeScale
        errorMessage = nil
        if wasPlaying {
            await activateAudioSessionAndWait()
            player.play()
            isPlaying = true
            if activePlay == nil {
                beginActivePlay(for: song, at: resume)
            }
        }
        updateNowPlayingInfo()
        sendPresence()
        return true
    }

    private func observeEnd(of item: AVPlayerItem) {
        if let endObserver {
            NotificationCenter.default.removeObserver(endObserver)
        }
        endObserver = NotificationCenter.default.addObserver(
            forName: .AVPlayerItemDidPlayToEndTime,
            object: item,
            queue: .main
        ) { [weak self] _ in
            Task { @MainActor [weak self] in
                guard let self else { return }
                // An old item from before a crossfade swap can still report its end.
                guard self.player.currentItem === item else { return }
                if let state = self.crossfade {
                    // The incoming track ended during its fade-in (a very short
                    // track); clean up the old deck and continue normally.
                    self.completeCrossfade(state)
                }
                // A guest waits for the host to move the party; sending a skip
                // here would double-advance when everyone's track ends together.
                if self.party?.isFollowing == true { return }
                self.next(auto: true)
            }
        }
    }

    private func configureRemoteCommands() {
        let center = MPRemoteCommandCenter.shared()

        center.playCommand.addTarget { [weak self] _ in
            Task { @MainActor [weak self] in
                if let self, !self.isPlaying {
                    self.togglePlayPause()
                }
            }
            return .success
        }

        center.pauseCommand.addTarget { [weak self] _ in
            Task { @MainActor [weak self] in
                if let self, self.isPlaying {
                    self.togglePlayPause()
                }
            }
            return .success
        }

        center.togglePlayPauseCommand.addTarget { [weak self] _ in
            Task { @MainActor [weak self] in
                self?.togglePlayPause()
            }
            return .success
        }

        center.nextTrackCommand.addTarget { [weak self] _ in
            Task { @MainActor [weak self] in
                self?.next()
            }
            return .success
        }

        center.previousTrackCommand.addTarget { [weak self] _ in
            Task { @MainActor [weak self] in
                self?.previous()
            }
            return .success
        }

        center.changePlaybackPositionCommand.addTarget { [weak self] event in
            guard let positionEvent = event as? MPChangePlaybackPositionCommandEvent else {
                return .commandFailed
            }
            Task { @MainActor [weak self] in
                self?.seek(to: positionEvent.positionTime)
            }
            return .success
        }
    }

    private func sendPresence() {
        guard let session, session.tokens != nil else {
            return
        }
        let songId = isRadio ? nil : currentSong?.id
        let playing = isPlaying
        let device = clientId
        var radioName: String? = nil
        var radioDetail: String? = nil
        if isRadio, let station = radioStation {
            radioName = station.name
            radioDetail = station.meta.isEmpty ? nil : station.meta
        }
        Task {
            let shouldPause = (try? await session.authorized { api, token in
                try await api.sendPresence(
                    songId: songId,
                    isPlaying: playing,
                    clientId: device,
                    radioName: radioName,
                    radioDetail: radioDetail,
                    deviceName: UIDevice.current.userInterfaceIdiom == .pad ? "iPad" : "iPhone",
                    token: token
                )
            }) ?? false
            if shouldPause {
                self.pauseForAnotherDevice()
            }
        }
    }

    /// Another device of the same account started playing, so this one stops.
    private func pauseForAnotherDevice() {
        // While a party is active the shared queue is what keeps devices in sync,
        // so the presence "playback moved" rule must not stop either side.
        guard isPlaying, party?.isActive != true else {
            return
        }
        resumesAfterInterruption = false
        interruptionPausedAt = nil
        fadeTask?.cancel()
        cancelCrossfade()
        player.volume = audibleBaseVolume * radioDJVolumeScale
        player.pause()
        stopRadioDJ(restoreMusic: true)
        isPlaying = false
        updateNowPlayingInfo()
        persistState()
        // Report the pause right away, so starting again on this device counts as
        // a fresh playback instead of looking like the old one.
        sendPresence()
    }

    private func startPresenceHeartbeat() {
        presenceTask = Task { [weak self] in
            // attach() sends the initial heartbeat once the first screen has
            // settled; sleep first so init() never fires a request before launch.
            while !Task.isCancelled {
                try? await Task.sleep(for: .seconds(30))
                guard !Task.isCancelled else { return }
                // No point talking to the server while iOS has the app suspended.
                if UIApplication.shared.applicationState != .background {
                    self?.sendPresence()
                }
            }
        }
    }

    private func updateNowPlayingInfo(artwork: UIImage? = nil) {
        // The OS keeps ticking the elapsed time by itself at the rate we publish.
        // Advertising the intent to play while the track is still buffering makes
        // the lock screen run ahead of the app, so follow the player itself.
        let playing = isPlaying && itemStartedPlaying && player.timeControlStatus == .playing
        if isRadio, let station = radioStation {
            var info: [String: Any] = [
                MPMediaItemPropertyTitle: station.name,
                MPMediaItemPropertyArtist: station.meta.isEmpty ? "Internet radio" : station.meta,
                MPMediaItemPropertyAlbumTitle: "Internet radio",
                MPNowPlayingInfoPropertyIsLiveStream: true,
                MPNowPlayingInfoPropertyPlaybackRate: playing ? 1.0 : 0.0,
                MPNowPlayingInfoPropertyDefaultPlaybackRate: 1.0,
                MPNowPlayingInfoPropertyMediaType: MPNowPlayingInfoMediaType.audio.rawValue
            ]
            if let image = artwork ?? radioArtwork {
                info[MPMediaItemPropertyArtwork] = MPMediaItemArtwork(boundsSize: image.size) { _ in
                    image
                }
            }
            MPNowPlayingInfoCenter.default().nowPlayingInfo = info
            return
        }

        guard let song = currentSong else {
            MPNowPlayingInfoCenter.default().nowPlayingInfo = nil
            return
        }
        var info: [String: Any] = [
            MPMediaItemPropertyTitle: song.title,
            MPMediaItemPropertyArtist: song.artist ?? "",
            MPMediaItemPropertyAlbumTitle: song.album ?? "",
            MPMediaItemPropertyPlaybackDuration: clock.duration,
            MPNowPlayingInfoPropertyElapsedPlaybackTime: clock.position,
            MPNowPlayingInfoPropertyPlaybackRate: playing ? 1.0 : 0.0,
            MPNowPlayingInfoPropertyDefaultPlaybackRate: 1.0,
            MPNowPlayingInfoPropertyMediaType: MPNowPlayingInfoMediaType.audio.rawValue
        ]
        if let artwork {
            info[MPMediaItemPropertyArtwork] = MPMediaItemArtwork(boundsSize: artwork.size) { _ in
                artwork
            }
        } else if let cached = ArtworkStore.shared.cachedSong(song.id) {
            // Show something immediately, then replace it with the sharp 1000×1000
            // crop as soon as the full cover arrives.
            let quick = cached.preparedForLockScreen()
            info[MPMediaItemPropertyArtwork] = MPMediaItemArtwork(boundsSize: quick.size) { _ in
                quick
            }
        }
        MPNowPlayingInfoCenter.default().nowPlayingInfo = info

        // When the artwork wasn't ready yet, fill it in as soon as it arrives.
        guard artwork == nil, let session else {
            return
        }
        Task { [weak self] in
            guard let image = await ArtworkStore.shared.nowPlayingImage(for: song.id, session: session) else {
                return
            }
            guard let self, self.currentSong?.id == song.id else {
                return
            }
            var current = MPNowPlayingInfoCenter.default().nowPlayingInfo ?? info
            current[MPMediaItemPropertyArtwork] = MPMediaItemArtwork(boundsSize: image.size) { _ in
                image
            }
            MPNowPlayingInfoCenter.default().nowPlayingInfo = current
        }
    }
}
