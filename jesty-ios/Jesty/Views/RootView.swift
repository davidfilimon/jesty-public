import SwiftUI

@MainActor
struct RootView: View {
    // The same store instances the CarPlay scene drives, so both surfaces
    // share one signed-in account and one audio player.
    @StateObject private var session = AppEnvironment.shared.session
    @StateObject private var library = AppEnvironment.shared.library
    @StateObject private var player = AppEnvironment.shared.player
    @StateObject private var home = AppEnvironment.shared.home
    @StateObject private var metadata = AppEnvironment.shared.metadata
    @StateObject private var offline = AppEnvironment.shared.offline
    @StateObject private var pendingPlays = AppEnvironment.shared.pendingPlays
    @StateObject private var party = AppEnvironment.shared.party
    @StateObject private var similar = AppEnvironment.shared.similar
    @StateObject private var messages = AppEnvironment.shared.messages
    @StateObject private var friends = AppEnvironment.shared.friends
    @StateObject private var share = AppEnvironment.shared.share

    /// A cold start opens on the mark (like Spotify) instead of a half-built screen.
    @State private var isBooting = true

    var body: some View {
        ZStack {
            Theme.background.ignoresSafeArea()

            if isBooting {
                JestySplashView()
                    .transition(.opacity)
                    // The splash fades out over the first tap; it must not eat it.
                    .allowsHitTesting(false)
            } else if session.tokens == nil {
                LoginView()
                    .transition(.opacity)
            } else {
                MainTabView()
                    .transition(.opacity)
            }
        }
        .environmentObject(session)
        .environmentObject(library)
        .environmentObject(player)
        .environmentObject(home)
        .environmentObject(metadata)
        .environmentObject(offline)
        .environmentObject(pendingPlays)
        .environmentObject(party)
        .environmentObject(similar)
        .environmentObject(messages)
        .environmentObject(friends)
        .environmentObject(share)
        .preferredColorScheme(.dark)
        .tint(Theme.accent)
        .background(Theme.background)
        .task {
            guard isBooting else { return }

            configureOffline()
            let signedIn = session.tokens != nil
            let startedAt = Date()
            if signedIn {
                await warmFirstScreen()
            }

            // Keep the splash crisp: cached Home + artwork hydrate off-main in
            // tens of milliseconds, so there is no reason to hold a long splash.
            let minimum: TimeInterval = signedIn ? 0.15 : 0.25
            let elapsed = Date().timeIntervalSince(startedAt)
            if elapsed < minimum {
                try? await Task.sleep(for: .milliseconds(Int((minimum - elapsed) * 1000)))
            }

            withAnimation(.easeOut(duration: 0.2)) {
                isBooting = false
            }
        }
        .onChange(of: session.tokens == nil) { _, signedOut in
            configureOffline()
            session.pendingConnection = nil
            if signedOut {
                library.reset()
                home.reset()
                player.stop()
                PlaybackCache.shared.clear()
                metadata.reset()
                party.reset()
                similar.close()
                messages.reset()
                friends.reset()
                share.reset()
                ArtworkStore.shared.reset()
            }
        }
        .onOpenURL { url in
            // A jesty://connect link fills in the server/invite on the login
            // screen only while signed out; never queue it across an active
            // session where it would apply silently after sign-out.
            guard session.tokens == nil else { return }
            guard let link = ServerConnectionLink.parse(url.absoluteString) else { return }
            session.pendingConnection = link
        }
    }

    /// Keeps the offline library scoped to the signed-in account so switching
    /// users never exposes the previous account's downloads.
    private func configureOffline() {
        if let tokens = session.tokens {
            offline.activate(accountId: tokens.userId, serverURL: session.serverURLString)
            pendingPlays.activate(accountId: tokens.userId, serverURL: session.serverURLString)
        } else {
            offline.deactivate()
            pendingPlays.deactivate()
        }
    }

    /// Hydrates cached Home + Library data and pre-warms visible Home artwork
    /// from disk while the splash is up, so the first frame opens populated
    /// instead of waiting behind an artificial timer or warming off-screen tabs.
    private func warmFirstScreen() async {
        guard let userId = session.tokens?.userId else { return }

        async let homeHydration: Void = home.hydrateCache(for: userId)
        async let libraryHydration: Void = library.hydrateCache(for: userId)
        _ = await (homeHydration, libraryHydration)

        // First launch (no disk cache yet): keep the logo + spinner visible
        // while Home fetches instead of flashing an empty screen, capped so a
        // slow or offline server never traps the user on the splash.
        if home.data == nil {
            await withTaskGroup(of: Void.self) { group in
                group.addTask { @MainActor in
                    await home.loadIfNeeded(session: session)
                }
                group.addTask {
                    try? await Task.sleep(for: .milliseconds(2500))
                }
                await group.next()
                group.cancelAll()
            }
        }

        var coverIds: [UUID] = []
        var seen = Set<UUID>()
        func collect(_ id: UUID) {
            if seen.insert(id).inserted {
                coverIds.append(id)
            }
        }
        if let homeData = home.data {
            for song in homeData.recentlyPlayed.prefix(5) { collect(song.id) }
            for item in homeData.recommended.prefix(6) { collect(item.song.id) }
        }
        if coverIds.isEmpty {
            for song in library.songs.prefix(8) { collect(song.id) }
        }

        let idsToWarm = Array(coverIds.prefix(8))
        guard !idsToWarm.isEmpty else { return }

        await withTaskGroup(of: Void.self) { group in
            group.addTask {
                await ArtworkStore.shared.warmFromDisk(songIds: idsToWarm)
            }
            group.addTask {
                try? await Task.sleep(for: .milliseconds(180))
            }
            await group.next()
            group.cancelAll()
        }
    }
}
