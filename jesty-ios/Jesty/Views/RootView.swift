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
    @StateObject private var share = AppEnvironment.shared.share

    /// A cold start opens on the mark (like Spotify) instead of a half-built screen.
    @State private var isBooting = true

    var body: some View {
        ZStack {
            Group {
                if session.tokens == nil {
                    LoginView()
                } else {
                    MainTabView()
                }
            }
            .opacity(isBooting ? 0 : 1)

            if isBooting {
                JestySplashView()
                    .transition(.opacity)
                    // The splash fades out over the first tap; it must not eat it.
                    .allowsHitTesting(false)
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

            // Keep the splash brief: the sign-in form only needs a short beat to
            // settle (a long artificial delay reads as a slow launch), and a
            // signed-in start waits for artwork only for as long as it is useful.
            let minimum: TimeInterval = signedIn ? 0.5 : 0.6
            let elapsed = Date().timeIntervalSince(startedAt)
            if elapsed < minimum {
                try? await Task.sleep(for: .milliseconds(Int((minimum - elapsed) * 1000)))
            }

            withAnimation(.easeOut(duration: 0.3)) {
                isBooting = false
            }
        }
        .onChange(of: session.tokens == nil) { _, signedOut in
            configureOffline()
            if signedOut {
                library.reset()
                home.reset()
                player.stop()
                PlaybackCache.shared.clear()
                metadata.reset()
                party.reset()
                similar.close()
            }
        }
        .onOpenURL { url in
            // A jesty://connect link (camera app, QR scanner, message) fills in
            // the server and invite on the login screen instead of leaving the
            // listener to type them.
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

    /// Fills the artwork cache for the first library page while the splash is up,
    /// so the list does not open on placeholder tiles.
    private func warmFirstScreen() async {
        let store = library
        let activeSession = session

        let waitDeadline = Date().addingTimeInterval(0.8)
        while store.songs.isEmpty && Date() < waitDeadline {
            try? await Task.sleep(for: .milliseconds(60))
        }

        let songs = Array(store.songs.prefix(24))
        guard !songs.isEmpty else { return }

        await withTaskGroup(of: Void.self) { group in
            group.addTask { @MainActor in
                await withTaskGroup(of: Void.self) { covers in
                    for song in songs {
                        covers.addTask { @MainActor in
                            _ = await ArtworkStore.shared.image(for: song.id, session: activeSession)
                        }
                    }
                }
            }
            // Never hold the splash for artwork that is not coming.
            group.addTask {
                try? await Task.sleep(for: .milliseconds(600))
            }
            await group.next()
            group.cancelAll()
        }
    }
}
