import SwiftUI
import UIKit

enum MainTab {
    case home
    case library
    case playlists
    case radio
    case friends
}

struct MainTabView: View {
    @EnvironmentObject private var library: LibraryStore
    @EnvironmentObject private var session: Session
    @EnvironmentObject private var player: PlayerModel
    @EnvironmentObject private var home: HomeStore
    @EnvironmentObject private var metadata: MetadataStore
    @EnvironmentObject private var offline: OfflineStore
    @EnvironmentObject private var pendingPlays: PendingPlayStore
    @EnvironmentObject private var party: PartyStore
    @EnvironmentObject private var similar: SimilarStore
    @EnvironmentObject private var messages: MessagesStore
    @ObservedObject private var push = PushRegistration.shared
    @EnvironmentObject private var share: ShareCoordinator

    @Environment(\.scenePhase) private var scenePhase
    @State private var tab: MainTab = .home
    @State private var showPlayer = false
    @State private var wasInBackground = false
    @State private var whatsNewVersion: String?
    @State private var tasteProfile: TasteProfile?
    @State private var tasteLoading = true
    @State private var tasteBusy = false
    @State private var tasteError: String?

    private var showTasteOnboarding: Bool {
        guard let taste = tasteProfile, !tasteLoading else { return false }
        return !taste.configured && library.songCount > 0 && !library.isOffline
    }

    var body: some View {
        VStack(spacing: 0) {
            if metadata.showsBanner {
                MetadataBanner()
            }

            Group {
                switch tab {
                case .home:
                    HomeView()
                case .library:
                    LibraryView()
                case .playlists:
                    PlaylistsView()
                case .radio:
                    RadioView()
                case .friends:
                    FriendsView()
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)

            if player.currentSong != nil {
                PlayerBar(clock: player.clock) { showPlayer = true }
            }

            tabBar
        }
        .background(Theme.background.ignoresSafeArea())
        .sheet(isPresented: $showPlayer) {
            NowPlayingView()
                .environmentObject(library)
                .environmentObject(session)
                .environmentObject(party)
                .environmentObject(similar)
        }
        .sheet(item: $similar.sheet, onDismiss: { similar.close() }) { sheet in
            SimilarSongsView(seed: sheet.song)
                .environmentObject(similar)
                .environmentObject(session)
                .environmentObject(player)
                .environmentObject(library)
        }
        .sheet(item: $share.pending) { request in
            SendToFriendSheet(request: request)
        }
        .task {
            player.attach(session)
            player.attachOffline(offline)
            player.attachPendingPlays(pendingPlays)
            player.attachHome(home)
            player.attachParty(party)
            party.attach(session: session, player: player, library: library)
            session.attachPlayer(player)
            metadata.attach(session)
            // Filled-in albums, covers and titles need both lists to reload once
            // the lookup ends, wherever the app happens to be.
            metadata.onFinished = {
                Task {
                    await library.refresh(session: session)
                    await home.refresh(session: session)
                }
            }
            // Critical path first: hydrate disk caches and start Home + Library
            // immediately without blocking behind push authorization or sync work.
            if let userId = session.tokens?.userId {
                async let homeCache: Void = home.hydrateCache(for: userId)
                async let libraryCache: Void = library.hydrateCache(for: userId)
                _ = await (homeCache, libraryCache)
            }
            async let homeLoad: Void = home.loadIfNeeded(session: session)
            async let libraryLoad: Void = library.loadIfNeeded(session: session)
            async let tasteLoad: Void = loadTasteProfile()
            _ = await (homeLoad, libraryLoad, tasteLoad)

            // Secondary startup work runs in parallel once the first screen is ready.
            async let pushSetup: Void = {
                await PushRegistration.shared.requestAuthorization()
                await PushRegistration.shared.register(session: session)
            }()
            async let unreadLoad: Void = messages.load(session: session)
            async let offlineSync: Void = offline.syncDownloadedPlaylists(session: session)
            async let playsFlush: Void = pendingPlays.flush(session: session)
            _ = await (pushSetup, unreadLoad, offlineSync, playsFlush)
        }

        .onChange(of: home.libraryVersion) { _, _ in
            Task { await library.refresh(session: session) }
        }
        .onChange(of: scenePhase) { _, phase in
            if phase == .background {
                wasInBackground = true
                return
            }
            // Only run foreground-return syncs when actually returning from the
            // background; initial cold launch is already handled by `.task`.
            guard phase == .active, wasInBackground else { return }
            wasInBackground = false
            // A launch that raced the server or a network drop left the cached
            // library on screen; retry as soon as the app is foreground again.
            if library.isOffline {
                Task {
                    await library.refresh(session: session)
                    await home.refresh(session: session)
                }
            }
            // The server watches the local folder itself; pick up new tracks or
            // metadata changes by checking the version before a full reload.
            Task {
                let changes = await library.refreshIfChanged(session: session)
                if changes.contains(.catalogue) || changes.contains(.home) {
                    await home.refresh(session: session)
                }
                if changes.contains(.messages) {
                    await messages.load(session: session)
                }
                if changes.contains(.profile) {
                    await loadTasteProfile()
                }
            }
            // Pick up songs added to a playlist that is downloaded here.
            Task { await offline.syncDownloadedPlaylists(session: session) }
            // The connection is back: send the plays kept from the offline stretch.
            Task { await pendingPlays.flush(session: session) }
            // The APNs token may have arrived after the first foreground.
            Task { await PushRegistration.shared.register(session: session) }
        }
        .onAppear {
            // A message push can launch the app straight into a chat.
            if push.pendingChat != nil {
                tab = .friends
            }
            // Announce the newly installed version once the first screen is up.
            if WhatsNew.pendingVersion() != nil && !showTasteOnboarding {
                if let version = WhatsNew.pendingVersion() {
                    withAnimation(.spring(response: 0.42, dampingFraction: 0.86)) {
                        whatsNewVersion = version
                    }
                }
            }
        }
        .onChange(of: push.pendingChat) { _, chat in
            if chat != nil {
                tab = .friends
            }
        }
        .overlay {
            if let version = whatsNewVersion, !showTasteOnboarding {
                WhatsNewPopup(version: version) {
                    WhatsNew.markSeen(version)
                    withAnimation(.easeOut(duration: 0.18)) {
                        whatsNewVersion = nil
                    }
                }
                .transition(.opacity.combined(with: .scale(scale: 0.94)))
                .zIndex(10)
            }
        }
        .overlay {
            if showTasteOnboarding, let taste = tasteProfile {
                TastePickerView(
                    profile: taste,
                    onboarding: true,
                    busy: tasteBusy,
                    errorMessage: tasteError,
                    onSave: { genres, origins, artists in
                        Task { await saveTaste(genres: genres, origins: origins, artists: artists) }
                    },
                    onSkip: {
                        Task { await saveTaste(genres: [], origins: [], artists: []) }
                    }
                )
                .transition(.opacity)
                .zIndex(20)
            }
        }
        .task(id: library.isOffline) {
            guard library.isOffline else { return }
            while !Task.isCancelled {
                try? await Task.sleep(for: .seconds(15))
                guard !Task.isCancelled else { return }
                if UIApplication.shared.applicationState != .background {
                    await library.refresh(session: session)
                    await home.refresh(session: session)
                }
                if !library.isOffline { return }
            }
        }
        .task {
            // Keep the unread badge current even while another tab is open.
            while !Task.isCancelled {
                try? await Task.sleep(for: .seconds(20))
                guard !Task.isCancelled else { return }
                if UIApplication.shared.applicationState != .background {
                    await messages.load(session: session)
                }
            }
        }
    }

    private func loadTasteProfile() async {
        guard session.tokens != nil || session.api != nil else {
            tasteLoading = false
            return
        }
        defer { tasteLoading = false }
        do {
            tasteProfile = try await session.authorized { api, token in
                try await api.tasteProfile(token: token)
            }
        } catch {
            // Older servers have no taste profile; skip onboarding silently.
        }
    }

    private func saveTaste(genres: [String], origins: [String], artists: [String]) async {
        guard !tasteBusy else { return }
        tasteBusy = true
        tasteError = nil
        do {
            let updated = try await session.authorized { api, token in
                try await api.updateTasteProfile(
                    genres: genres,
                    origins: origins,
                    artists: artists,
                    token: token
                )
            }
            tasteProfile = updated
            await home.refresh(session: session)
        } catch {
            tasteError = error.localizedDescription
        }
        tasteBusy = false
    }

    private var tabBar: some View {
        HStack(spacing: 0) {
            tabButton(.home, title: "Home", systemImage: "house.fill")
            tabButton(.library, title: "Library", systemImage: "books.vertical.fill")
            tabButton(.playlists, title: "Playlists", systemImage: "music.note.list")
            tabButton(.radio, title: "Radio", systemImage: "dot.radiowaves.left.and.right")
            tabButton(.friends, title: "Friends", systemImage: "person.2.fill")
        }
        .padding(.top, 10)
        .padding(.horizontal, 12)
        .padding(.bottom, 2)
        .background(Theme.surface.ignoresSafeArea(edges: .bottom))
        .overlay(alignment: .top) {
            Rectangle()
                .fill(Theme.line)
                .frame(height: 0.5)
        }
    }

    private func tabButton(_ value: MainTab, title: String, systemImage: String) -> some View {
        Button {
            tab = value
        } label: {
            VStack(spacing: 4) {
                ZStack(alignment: .topTrailing) {
                    Image(systemName: systemImage)
                        .font(.system(size: 18))
                    if value == .friends && messages.unreadTotal > 0 {
                        Circle()
                            .fill(Theme.accent)
                            .frame(width: 8, height: 8)
                            .offset(x: 5, y: -3)
                    }
                }
                Text(title)
                    .font(.caption2.weight(.semibold))
            }
            .foregroundStyle(tab == value ? Theme.accent : Theme.muted)
            .frame(maxWidth: .infinity)
            .padding(.vertical, 6)
        }
        .buttonStyle(.plain)
    }
}
