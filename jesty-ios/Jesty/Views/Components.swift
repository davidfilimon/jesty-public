import SwiftUI
import UIKit

extension UIImage {
    /// Center-crops the image to 1:1 and redraws it at `targetSize`, which is what
    /// the lock screen / Dynamic Island expect for a full-bleed artwork tile.
    func preparedForLockScreen(targetSize: CGFloat = 1000) -> UIImage {
        let side = min(size.width, size.height)
        let origin = CGPoint(
            x: (size.width - side) / 2.0,
            y: (size.height - side) / 2.0
        )
        let cropRect = CGRect(
            x: origin.x * scale,
            y: origin.y * scale,
            width: side * scale,
            height: side * scale
        )
        guard let cgImage = self.cgImage?.cropping(to: cropRect) else {
            return self
        }
        let cropped = UIImage(cgImage: cgImage, scale: scale, orientation: imageOrientation)

        let canvas = CGSize(width: targetSize, height: targetSize)
        // Render at 1× so a 1000pt tile stays a 1000px image instead of 3000px
        // (≈36 MB) on a 3× screen; the lock screen only needs ~1000px anyway.
        let format = UIGraphicsImageRendererFormat.default()
        format.scale = 1
        let renderer = UIGraphicsImageRenderer(size: canvas, format: format)
        return renderer.image { _ in
            cropped.draw(in: CGRect(origin: .zero, size: canvas))
        }
    }
}

extension CGRect {
}

enum ArtworkFit: Equatable {
    case fill
    case fit
}

struct ArtworkView: View {
    let songId: UUID
    var size: CGFloat
    var cornerRadius: CGFloat? = nil
    var fit: ArtworkFit = .fill

    @EnvironmentObject private var session: Session
    @State private var image: UIImage?

    /// Paint the cached cover on the very first frame instead of flashing the
    /// placeholder while the async load runs.
    @MainActor
    init(songId: UUID, size: CGFloat, cornerRadius: CGFloat? = nil, fit: ArtworkFit = .fill) {
        self.songId = songId
        self.size = size
        self.cornerRadius = cornerRadius
        self.fit = fit
        _image = State(initialValue: ArtworkStore.shared.cachedSong(songId))
    }

    private var radius: CGFloat {
        cornerRadius ?? size * 0.14
    }

    var body: some View {
        ZStack {
            RoundedRectangle(cornerRadius: radius, style: .continuous)
                .fill(Theme.surfaceElevated)
            if let image {
                if fit == .fit {
                    Image(uiImage: image)
                        .resizable()
                        .scaledToFit()
                } else {
                    Image(uiImage: image)
                        .resizable()
                        .scaledToFill()
                }
            } else {
                Image(systemName: "music.note")
                    .font(.system(size: size * 0.32))
                    .foregroundStyle(Theme.muted)
            }
        }
        .frame(width: size, height: size)
        .clipShape(RoundedRectangle(cornerRadius: radius, style: .continuous))
        .task(id: songId) {
            image = ArtworkStore.shared.cachedSong(songId)
            guard image == nil else {
                return
            }
            let loaded = await ArtworkStore.shared.image(for: songId, session: session)
            guard !Task.isCancelled else {
                return
            }
            image = loaded
        }
    }
}

struct PlaylistArtworkView: View {
    let playlistId: UUID
    let hasCover: Bool
    var size: CGFloat
    var version: Int = 0

    @EnvironmentObject private var session: Session
    @State private var image: UIImage?
    @State private var appliedVersion: Int?

    @MainActor
    init(playlistId: UUID, hasCover: Bool, size: CGFloat, version: Int = 0) {
        self.playlistId = playlistId
        self.hasCover = hasCover
        self.size = size
        self.version = version
        _image = State(
            initialValue: hasCover ? ArtworkStore.shared.cachedPlaylist(playlistId) : nil
        )
    }

    private var radius: CGFloat { size * 0.16 }

    var body: some View {
        ZStack {
            RoundedRectangle(cornerRadius: radius, style: .continuous)
                .fill(Theme.surfaceElevated)
            if let image {
                Image(uiImage: image)
                    .resizable()
                    .scaledToFill()
            } else {
                Image(systemName: "music.note.list")
                    .font(.system(size: size * 0.3))
                    .foregroundStyle(Theme.muted)
            }
        }
        .frame(width: size, height: size)
        .clipShape(RoundedRectangle(cornerRadius: radius, style: .continuous))
        .task(id: "\(playlistId)-\(hasCover)-\(version)") {
            guard hasCover else {
                image = nil
                return
            }
            // A new version means the playlist changed elsewhere. Fetch the fresh
            // cover in the background but keep showing the cached one until the
            // new image arrives: wiping the cache first made covers vanish for
            // good whenever the refresh failed or the row was cancelled.
            let refresh = appliedVersion.map { $0 != version } ?? false
            appliedVersion = version
            if !refresh, let cached = ArtworkStore.shared.cachedPlaylist(playlistId) {
                image = cached
                return
            }
            if image == nil,
               let disk = await ArtworkStore.shared.cachedPlaylistOnDisk(playlistId) {
                guard !Task.isCancelled else { return }
                image = disk
            }
            let loaded = await ArtworkStore.shared.playlistImage(
                for: playlistId,
                session: session,
                revision: version,
                forceRefresh: refresh
            )
            guard !Task.isCancelled else {
                return
            }
            if let loaded {
                image = loaded
            }
        }
    }
}

struct AvatarView: View {
    let userId: UUID
    let hasAvatar: Bool
    var size: CGFloat = 44
    var isOnline: Bool = false
    var version: Int = 0

    @EnvironmentObject private var session: Session
    @State private var image: UIImage?
    @State private var appliedVersion: Int?

    @MainActor
    init(userId: UUID, hasAvatar: Bool, size: CGFloat = 44, isOnline: Bool = false, version: Int = 0) {
        self.userId = userId
        self.hasAvatar = hasAvatar
        self.size = size
        self.isOnline = isOnline
        self.version = version
        _image = State(initialValue: hasAvatar ? ArtworkStore.shared.cachedAvatar(userId) : nil)
    }

    var body: some View {
        ZStack {
            Circle()
                .fill(Theme.surfaceElevated)
            if let image {
                Image(uiImage: image)
                    .resizable()
                    .scaledToFill()
            } else {
                Image(systemName: "person.fill")
                    .font(.system(size: size * 0.4))
                    .foregroundStyle(Theme.muted)
            }
        }
        .frame(width: size, height: size)
        .clipShape(Circle())
        .overlay {
            Circle()
                .stroke(isOnline ? Theme.accent : Theme.line, lineWidth: isOnline ? 2 : 0.5)
        }
        .task(id: "\(userId)-\(hasAvatar)-\(version)") {
            guard hasAvatar else {
                image = nil
                return
            }
            // Force a server refresh on a new version, without blanking the photo
            // that is already on screen. Only a real version change clears the
            // cache, so a polling revision that bumps on every refresh no longer
            // re-downloads every avatar.
            if let previous = appliedVersion, previous != version {
                ArtworkStore.shared.clearAvatar(userId)
            }
            appliedVersion = version
            if let cached = ArtworkStore.shared.cachedAvatar(userId) {
                image = cached
            } else if let disk = await ArtworkStore.shared.cachedAvatarOnDisk(userId) {
                guard !Task.isCancelled else { return }
                image = disk
            }
            // Even with a disk copy on screen, ask the store again so an avatar
            // changed on another device replaces the stale photo after its TTL.
            let loaded = await ArtworkStore.shared.avatar(for: userId, session: session)
            guard !Task.isCancelled else {
                return
            }
            if let loaded {
                image = loaded
            }
        }
    }
}

/// Profile shortcut shown in every page header. It opens the profile sheet and
/// drops the cached photo after an avatar change.
struct JestyProfileButton: View {
    @EnvironmentObject private var session: Session
    @EnvironmentObject private var metadata: MetadataStore
    @State private var showProfile = false
    @State private var avatarVersion = 0

    var body: some View {
        Button {
            showProfile = true
        } label: {
            AvatarView(
                userId: session.tokens?.userId ?? UUID(),
                hasAvatar: true,
                size: 36,
                version: avatarVersion
            )
        }
        .buttonStyle(.plain)
        .accessibilityLabel("Open profile")
        .sheet(isPresented: $showProfile) {
            ProfileView {
                avatarVersion += 1
            }
            .environmentObject(session)
            .environmentObject(metadata)
        }
    }
}

/// Party shortcut shown next to the profile button. It is highlighted while a
/// party is running so the shared player is easy to find.
struct JestyPartyButton: View {
    @EnvironmentObject private var party: PartyStore
    @State private var showParty = false

    var body: some View {
        JestyIconButton(
            systemName: "person.2.fill",
            help: party.isActive ? "Listening party active" : "Listening party",
            highlighted: party.isActive
        ) {
            // An old "party ended" notice belongs to the last session, not to
            // the sheet the listener is about to reopen.
            party.notice = nil
            showParty = true
        }
        .sheet(isPresented: $showParty) {
            PartyView()
        }
    }
}

struct SongRow: View {
    let song: Song
    let isCurrent: Bool
    var isLiked = false

    var body: some View {
        HStack(spacing: 12) {
            ArtworkView(songId: song.id, size: 48)
            VStack(alignment: .leading, spacing: 2) {
                Text(song.title)
                    .font(.subheadline.weight(.semibold))
                    .foregroundStyle(isCurrent ? Theme.accent : Theme.text)
                    .lineLimit(1)
                Text(song.artist ?? "Unknown artist")
                    .font(.caption)
                    .foregroundStyle(Theme.secondary)
                    .lineLimit(1)
            }
            Spacer(minLength: 8)
            if let popularity = song.externalPopularity, popularity > 0 {
                Text(popularity.compactCount)
                    .font(.caption2.monospacedDigit())
                    .foregroundStyle(Theme.muted)
                    .accessibilityLabel("Deezer popularity \(popularity)")
            }
            if isLiked {
                Image(systemName: "heart.fill")
                    .font(.system(size: 11))
                    .foregroundStyle(Theme.accent)
            }
            if let seconds = song.durationSeconds {
                Text(durationText(Double(seconds)))
                    .font(.caption.monospacedDigit())
                    .foregroundStyle(Theme.muted)
            }
        }
        .padding(.vertical, 6)
        .contentShape(Rectangle())
    }
}

/// Swipe a track row right to add it to the end of the queue (green), or left
/// to play it next (violet). Neither action destroys anything, so they stay away
/// from the red accent. Only a clearly horizontal drag engages the gesture, so
/// vertical scrolling, tap-to-play and long-press keep working as before.
private struct SongSwipeActions: ViewModifier {
    let song: Song

    @EnvironmentObject private var player: PlayerModel
    @State private var offset: CGFloat = 0
    /// Set once the finger crosses the trigger distance, so the haptic fires
    /// once per gesture instead of on every change.
    @State private var armed: Side?

    private enum Side: Equatable {
        case queue
        case next
    }

    private static let trigger: CGFloat = 76
    private static let limit: CGFloat = 136

    func body(content: Content) -> some View {
        ZStack {
            background
            content
                // Opaque, so the revealed action colour does not show through the
                // transparent parts of the row while it slides.
                .background(Theme.background)
                .offset(x: offset)
                // A row that is being swiped must not also receive its tap on
                // release, whether it is a Button or an onTapGesture row.
                .disabled(abs(offset) > 2)
        }
        .clipShape(Rectangle())
        .contentShape(Rectangle())
        .background(
            HorizontalSwipeReader(
                onChanged: update,
                onEnded: end
            )
        )
    }

    private var side: Side? {
        if offset > 2 { return .queue }
        if offset < -2 { return .next }
        return nil
    }

    @ViewBuilder
    private var background: some View {
        if let side {
            ZStack {
                side == .queue ? Theme.swipeQueue : Theme.swipeNext
                Image(systemName: side == .queue
                      ? "text.badge.plus"
                      : "text.line.first.and.arrowtriangle.forward")
                    .font(.system(size: 20, weight: .semibold))
                    .foregroundStyle(.white)
                    .frame(
                        maxWidth: .infinity,
                        alignment: side == .queue ? .leading : .trailing
                    )
                    .padding(.horizontal, 22)
            }
            .opacity(min(1, abs(offset) / Self.trigger))
        }
    }

    private func update(_ translation: CGFloat) {
        offset = max(-Self.limit, min(Self.limit, translation))
        let crossed = abs(offset) >= Self.trigger
        if crossed, armed == nil {
            armed = offset > 0 ? .queue : .next
            UIImpactFeedbackGenerator(style: .medium).impactOccurred()
        } else if !crossed {
            armed = nil
        }
    }

    private func end(_ translation: CGFloat) {
        if translation >= Self.trigger {
            perform(.queue)
        } else if translation <= -Self.trigger {
            perform(.next)
        }
        withAnimation(.spring(response: 0.32, dampingFraction: 0.8)) {
            offset = 0
        }
        armed = nil
    }

    private func perform(_ side: Side) {
        switch side {
        case .queue:
            player.addToQueue(song)
        case .next:
            player.playNext(song)
        }
        UINotificationFeedbackGenerator().notificationOccurred(.success)
    }
}

/// Reports a horizontal pan over the row without taking the touch away from
/// SwiftUI. A SwiftUI `DragGesture` starts tracking on touch-down, which makes
/// the row's long-press menu (and, on release, the tap that plays the track)
/// behave unpredictably; a pan recognizer that cancels no touches and recognises
/// alongside the scroll view leaves both alone. It only begins for a clearly
/// horizontal drag inside its own row's frame.
private struct HorizontalSwipeReader: UIViewRepresentable {
    let onChanged: (CGFloat) -> Void
    let onEnded: (CGFloat) -> Void

    func makeCoordinator() -> Coordinator {
        Coordinator()
    }

    func makeUIView(context: Context) -> ReaderView {
        let view = ReaderView()
        view.backgroundColor = .clear
        view.isUserInteractionEnabled = false
        view.onWindowChange = { [weak view, weak coordinator = context.coordinator] window in
            guard let view else { return }
            coordinator?.attach(to: window, row: view)
        }
        return view
    }

    func updateUIView(_ uiView: ReaderView, context: Context) {
        context.coordinator.onChanged = onChanged
        context.coordinator.onEnded = onEnded
        if let window = uiView.window {
            context.coordinator.attach(to: window, row: uiView)
        }
    }

    static func dismantleUIView(_ uiView: ReaderView, coordinator: Coordinator) {
        coordinator.detach()
    }

    /// The row-sized view the reader is laid out in; it is never hit-tested, the
    /// recognizer lives on the window and only answers inside this frame.
    final class ReaderView: UIView {
        var onWindowChange: ((UIWindow?) -> Void)?

        override func didMoveToWindow() {
            super.didMoveToWindow()
            onWindowChange?(window)
        }
    }

    final class Coordinator: NSObject, UIGestureRecognizerDelegate {
        var onChanged: (CGFloat) -> Void = { _ in }
        var onEnded: (CGFloat) -> Void = { _ in }

        private weak var row: UIView?
        private weak var pan: UIPanGestureRecognizer?
        private var began = false

        func attach(to window: UIWindow?, row: UIView) {
            guard let window else {
                detach()
                return
            }
            self.row = row
            guard pan == nil else { return }
            let recognizer = UIPanGestureRecognizer(target: self, action: #selector(handle(_:)))
            recognizer.delegate = self
            // Once a horizontal swipe is under way, the row must not also see a tap
            // on release (that is what started the track). The long-press menu and
            // the scroll view are untouched: the pan only begins on a horizontal
            // drag, and until then no touch is cancelled.
            recognizer.cancelsTouchesInView = true
            recognizer.maximumNumberOfTouches = 1
            window.addGestureRecognizer(recognizer)
            pan = recognizer
        }

        func detach() {
            if let pan {
                pan.view?.removeGestureRecognizer(pan)
            }
            pan = nil
            began = false
        }

        @objc private func handle(_ pan: UIPanGestureRecognizer) {
            guard let row else { return }
            let translation = pan.translation(in: row).x
            switch pan.state {
            case .began:
                began = true
            case .changed:
                if began {
                    onChanged(translation)
                }
            case .ended:
                if began {
                    onEnded(translation)
                }
                began = false
            case .cancelled, .failed:
                // A system cancel must not fire the action just because the finger
                // had travelled past the trigger.
                if began {
                    onEnded(0)
                }
                began = false
            default:
                break
            }
        }

        func gestureRecognizerShouldBegin(_ gesture: UIGestureRecognizer) -> Bool {
            guard let pan = gesture as? UIPanGestureRecognizer,
                  let row,
                  let window = row.window else {
                return false
            }
            let location = pan.location(in: window)
            // Several rows share the window, so only the touched row may start.
            guard row.convert(row.bounds, to: window).contains(location) else {
                return false
            }
            let velocity = pan.velocity(in: row)
            return abs(velocity.x) > abs(velocity.y) * 1.3
        }

        func gestureRecognizer(
            _ gesture: UIGestureRecognizer,
            shouldRecognizeSimultaneouslyWith other: UIGestureRecognizer
        ) -> Bool {
            true
        }
    }
}

extension View {
    /// Adds the queue (right) and play-next (left) swipes to a track row.
    func songSwipeActions(_ song: Song) -> some View {
        modifier(SongSwipeActions(song: song))
    }
}

/// The actions shown by long-press and by the row's visible ⋯ menu.
struct SongContextMenuContent: View {
    let song: Song
    let queue: [Song]
    let session: Session
    let library: LibraryStore
    let player: PlayerModel
    /// A loaded collection (Liked songs, library, smart playlist) to walk lazily
    /// through the radio tail instead of queueing the whole list.
    var radioSource: [Song]? = nil
    @EnvironmentObject private var similar: SimilarStore
    @EnvironmentObject private var share: ShareCoordinator
    @EnvironmentObject private var offline: OfflineStore
    var onOpenAlbum: ((Song) -> Void)?
    var onFeedback: ((Song, RecommendationFeedbackKind) -> Void)?
    var onDelete: (() -> Void)?

    var body: some View {
        Button {
            Task { await player.play(song, in: queue, session: session, radioSource: radioSource) }
        } label: {
            Label("Play", systemImage: "play.fill")
        }

        Button {
            player.playNext(song)
        } label: {
            Label("Play next", systemImage: "text.line.first.and.arrowtriangle.forward")
        }

        Button {
            player.addToQueue(song)
        } label: {
            Label("Add to queue", systemImage: "text.badge.plus")
        }

        Button {
            similar.open(song, session: session)
        } label: {
            Label("Similar songs", systemImage: "sparkles")
        }

        Button {
            Task { await library.toggleLike(song, session: session) }
        } label: {
            Label(
                library.isLiked(song) ? "Remove from liked" : "Like",
                systemImage: library.isLiked(song) ? "heart.slash" : "heart"
            )
        }

        Menu {
            ForEach(1...5, id: \.self) { stars in
                Button {
                    Task { await library.setRating(stars, for: song, session: session) }
                } label: {
                    Label(
                        String(repeating: "★", count: stars),
                        systemImage: library.rating(for: song) == stars ? "checkmark" : "star"
                    )
                }
            }
            if library.rating(for: song) > 0 {
                Button(role: .destructive) {
                    Task { await library.setRating(0, for: song, session: session) }
                } label: {
                    Label("Clear rating", systemImage: "xmark")
                }
            }
        } label: {
            let current = library.rating(for: song)
            Label(
                current > 0 ? "Rating: \(current)/5" : "Rate",
                systemImage: current > 0 ? "star.fill" : "star"
            )
        }

        if !library.playlists.isEmpty {
            Menu {
                ForEach(library.playlists) { playlist in
                    Button(playlist.name) {
                        Task {
                            await library.addToPlaylist(
                                song,
                                playlistId: playlist.id,
                                session: session
                            )
                            await offline.syncPlaylist(playlist.id, session: session)
                        }
                    }
                }
            } label: {
                Label("Add to playlist", systemImage: "text.badge.plus")
            }
        }

        if let onOpenAlbum, song.album?.isEmpty == false {
            Button {
                onOpenAlbum(song)
            } label: {
                Label("Open album", systemImage: "square.stack")
            }
        }

        Button {
            share.share(.song(song))
        } label: {
            Label("Send to a friend", systemImage: "paperplane")
        }

        if let onFeedback {
            Button {
                onFeedback(song, .more)
            } label: {
                Label("More like this", systemImage: "hand.thumbsup")
            }

            Button {
                onFeedback(song, .less)
            } label: {
                Label("Not for me", systemImage: "hand.thumbsdown")
            }
        }

        if let onDelete {
            Divider()
            Button(role: .destructive) {
                onDelete()
            } label: {
                Label("Delete", systemImage: "trash")
            }
        }
    }
}

struct EmptyStateView: View {
    let icon: String
    let title: String
    let message: String

    var body: some View {
        VStack(spacing: 10) {
            Image(systemName: icon)
                .font(.system(size: 34))
                .foregroundStyle(Theme.muted)
            Text(title)
                .font(.headline)
                .foregroundStyle(Theme.text)
            Text(message)
                .font(.footnote)
                .foregroundStyle(Theme.secondary)
                .multilineTextAlignment(.center)
        }
        .padding(32)
        .frame(maxWidth: .infinity)
    }
}

// MARK: - What's new

struct WhatsNewFeature: Identifiable {
    let id: String
    let symbol: String
    let title: String
    let detail: String

    init(_ symbol: String, _ title: String, _ detail: String) {
        self.id = title
        self.symbol = symbol
        self.title = title
        self.detail = detail
    }
}

/// Version bookkeeping for the once-per-update welcome card. The card appears
/// the first time a newly installed build reaches the main screen, then stays
/// out of the way until the version changes again.
enum WhatsNew {
    private static let seenVersionKey = "jesty-whats-new-seen-version"

    static let features: [WhatsNewFeature] = [
        WhatsNewFeature(
            "magnifyingglass",
            "Accent-free search everywhere",
            "Server-side library search now folds diacritics and ignores the library root folder, so “acasa” finds “Acasă”."
        ),
        WhatsNewFeature(
            "music.note.list",
            "Artist pages show every track",
            "Opening an artist in a large library now asks for that artist directly and loads every page instead of stopping at the first 200 matches."
        ),
        WhatsNewFeature(
            "wand.and.stars",
            "Faster custom smart playlists",
            "Custom smart playlist counts are now computed from one library read per request instead of re-reading the library for every playlist."
        ),
    ]

    static func currentVersion() -> String? {
        guard let raw = Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String else {
            return nil
        }
        let cleaned = raw.trimmingCharacters(in: .whitespacesAndNewlines)
            .replacingOccurrences(of: "^[vV]", with: "", options: .regularExpression)
        guard !cleaned.isEmpty, cleaned != "0.0.0" else { return nil }
        return cleaned
    }

    static func pendingVersion() -> String? {
        guard let version = currentVersion() else { return nil }
        return UserDefaults.standard.string(forKey: seenVersionKey) == version ? nil : version
    }

    static func markSeen(_ version: String) {
        UserDefaults.standard.set(version, forKey: seenVersionKey)
    }
}

struct WhatsNewPopup: View {
    let version: String
    let onClose: () -> Void

    var body: some View {
        ZStack {
            Color.black.opacity(0.62)
                .ignoresSafeArea()
                .onTapGesture(perform: onClose)

            VStack(spacing: 0) {
                header
                featureList
                footer
            }
            .background(Theme.surfaceElevated)
            .clipShape(RoundedRectangle(cornerRadius: 26, style: .continuous))
            .overlay(
                RoundedRectangle(cornerRadius: 26, style: .continuous)
                    .stroke(Theme.line, lineWidth: 1)
            )
            .shadow(color: .black.opacity(0.55), radius: 34, y: 16)
            .frame(maxWidth: 380)
            .padding(.horizontal, 22)
        }
        .accessibilityElement(children: .contain)
    }

    private var header: some View {
        ZStack(alignment: .topTrailing) {
            LinearGradient(
                colors: [
                    Theme.accent.opacity(0.28),
                    Theme.accent.opacity(0.05),
                    Color.clear,
                ],
                startPoint: .topLeading,
                endPoint: .bottomTrailing
            )

            VStack(spacing: 8) {
                ZStack {
                    Circle()
                        .fill(Theme.accent.opacity(0.14))
                    JestyLogoMark()
                        .fill(Theme.accent)
                        .frame(width: 32, height: 32)
                }
                .frame(width: 58, height: 58)
                .overlay(Circle().stroke(Theme.accent.opacity(0.3), lineWidth: 1))
                .padding(.bottom, 2)

                Text("WHAT'S NEW")
                    .font(.caption2.weight(.bold))
                    .tracking(1.7)
                    .foregroundStyle(Theme.accent)

                Text("Fresh in Jesty")
                    .font(.title2.weight(.bold))
                    .foregroundStyle(Theme.text)

                HStack(spacing: 7) {
                    Text("A few new touches in this update")
                        .font(.footnote)
                        .foregroundStyle(Theme.secondary)
                    Text("v\(version)")
                        .font(.caption2.weight(.bold))
                        .foregroundStyle(Theme.accent)
                        .padding(.horizontal, 8)
                        .padding(.vertical, 3)
                        .background(Theme.accent.opacity(0.14), in: Capsule())
                }
                .multilineTextAlignment(.center)
            }
            .frame(maxWidth: .infinity)
            .padding(.top, 24)
            .padding(.horizontal, 20)
            .padding(.bottom, 18)

            Button(action: onClose) {
                Image(systemName: "xmark")
                    .font(.system(size: 11, weight: .bold))
                    .foregroundStyle(Theme.secondary)
                    .frame(width: 30, height: 30)
                    .background(Theme.text.opacity(0.06), in: Circle())
            }
            .buttonStyle(.plain)
            .padding(14)
            .accessibilityLabel("Close what's new")
        }
    }

    private var featureList: some View {
        VStack(spacing: 4) {
            ForEach(WhatsNew.features) { feature in
                HStack(alignment: .top, spacing: 12) {
                    ZStack {
                        RoundedRectangle(cornerRadius: 11, style: .continuous)
                            .fill(Theme.accent.opacity(0.13))
                        Image(systemName: feature.symbol)
                            .font(.system(size: 15, weight: .semibold))
                            .foregroundStyle(Theme.accent)
                    }
                    .frame(width: 36, height: 36)

                    VStack(alignment: .leading, spacing: 2) {
                        Text(feature.title)
                            .font(.subheadline.weight(.semibold))
                            .foregroundStyle(Theme.text)
                        Text(feature.detail)
                            .font(.caption)
                            .foregroundStyle(Theme.secondary)
                            .fixedSize(horizontal: false, vertical: true)
                    }
                    Spacer(minLength: 0)
                }
                .padding(.vertical, 6)
                .padding(.horizontal, 8)
            }
        }
        .padding(.horizontal, 12)
    }

    private var footer: some View {
        Button(action: onClose) {
            HStack(spacing: 8) {
                Text("Start listening")
                    .font(.subheadline.weight(.semibold))
                Image(systemName: "arrow.right")
                    .font(.caption.weight(.bold))
            }
            .foregroundStyle(.white)
            .frame(maxWidth: .infinity)
            .padding(.vertical, 13)
            .background(
                LinearGradient(
                    colors: [Theme.accent, Color(hex: 0xFF5B52)],
                    startPoint: .topLeading,
                    endPoint: .bottomTrailing
                ),
                in: RoundedRectangle(cornerRadius: 14, style: .continuous)
            )
            .shadow(color: Theme.accent.opacity(0.3), radius: 14, y: 7)
        }
        .buttonStyle(.plain)
        .padding(.horizontal, 20)
        .padding(.top, 12)
        .padding(.bottom, 20)
    }
}
