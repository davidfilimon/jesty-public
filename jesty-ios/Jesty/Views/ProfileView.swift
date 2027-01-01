import AVFoundation
import PhotosUI
import SwiftUI
import UIKit
import UniformTypeIdentifiers

struct ProfileView: View {
    var onAvatarChanged: (() -> Void)? = nil

    @EnvironmentObject private var session: Session
    @EnvironmentObject private var metadata: MetadataStore
    @EnvironmentObject private var offline: OfflineStore
    @EnvironmentObject private var home: HomeStore
    @EnvironmentObject private var player: PlayerModel
    @Environment(\.dismiss) private var dismiss

    @State private var profile: AccountProfile?
    @State private var invites: [Invite] = []
    @State private var isLoading = true
    @State private var errorMessage: String?
    @State private var notice: String?

    @State private var avatarItem: PhotosPickerItem?
    @State private var showAvatarPicker = false
    @State private var isUploadingAvatar = false
    @State private var avatarVersion = 0
    @State private var confirmRemoveAvatar = false
    @State private var confirmRemoveDownloads = false
    @State private var confirmDeleteAccount = false
    @State private var deletingAccount = false

    @State private var showCreateInvite = false
    @State private var newCode: String?
    @State private var accounts: [AdminUserSummary] = []
    @State private var resetBusyId: UUID?
    @State private var passwordReset: AdminPasswordReset?
    @State private var sessions: [AccountSession] = []
    @State private var sessionsError: String?
    @State private var sessionBusyId: UUID?
    @State private var listenBrainzConnected = false
    @State private var listenBrainzInput = ""
    @State private var scrobblingBusy = false
    @State private var scrobblingError: String?
    @State private var normalizeLoudness = PlaybackPreferences.normalizeLoudness
    @State private var crossfadeSeconds = PlaybackPreferences.crossfadeSeconds
    @State private var showRecap = false
    @State private var currentPassword = ""
    @State private var newPassword = ""
    @State private var confirmNewPassword = ""
    @State private var savingPassword = false
    @State private var passwordError: String?
    @State private var passwordNotice: String?

    @State private var radioDJStatus: RadioDJStatus?
    @State private var radioDJStatusError: String?
    @State private var radioDJEnabled = PlaybackPreferences.radioDjEnabled
    @State private var radioDJEverySongs = PlaybackPreferences.radioDjEverySongs
    @State private var radioDJPreviewBusy = false
    @State private var radioDJPreviewError: String?
    @StateObject private var radioDJPreviewPlayer = RadioDJAudioPlayer()

    @State private var requireInvite = false
    @State private var settingsLoaded = false
    @State private var settingsBusy = false
    @State private var settingsError: String?

    @State private var connectInfo: ServerConnectInfo?
    @State private var connectQr: UIImage?
    @State private var connectBusy = false
    @State private var connectError: String?
    @State private var showConnect = false

    @State private var libraryLocation: LibraryLocation?
    @State private var libraryPath = ""
    @State private var libraryLocationBusy = false
    @State private var libraryLocationError: String?
    @State private var libraryLocationNotice: String?

    @State private var serverUpdate: ServerUpdateStatus?
    @State private var updateBusy = false
    @State private var updateError: String?
    @State private var updateMessage: String?
    @State private var analysis: AudioAnalysisStatus?
    @State private var analysisBusy = false
    @State private var analysisError: String?
    @State private var scanBusy = false
    @State private var scanMessage: String?
    @State private var showFileImporter = false
    @State private var importNotice: String?
    @State private var importError: String?

    private var isAdmin: Bool {
        profile?.role == "admin"
    }

    /// The profile is split into pills instead of one long scroll: the account
    /// details first, downloads, then the admin tools grouped by what they touch.
    private enum ProfileTab: String, CaseIterable, Identifiable {
        case account
        case downloads
        case equalizer
        case library
        case server

        var id: String { rawValue }

        var label: String {
            switch self {
            case .account: return "Account"
            case .downloads: return "Downloads"
            case .equalizer: return "Equalizer"
            case .library: return "Library"
            case .server: return "Server"
            }
        }

        var icon: String {
            switch self {
            case .account: return "person.crop.circle"
            case .downloads: return "arrow.down.circle"
            case .equalizer: return "slider.vertical.3"
            case .library: return "music.note.list"
            case .server: return "server.rack"
            }
        }
    }

    @State private var tab: ProfileTab = .account

    private var tabs: [ProfileTab] {
        isAdmin ? ProfileTab.allCases : [.account, .downloads, .equalizer]
    }

    /// The profile can arrive after the screen rendered; never leave the panel on
    /// a tab that is not available.
    private var activeTab: ProfileTab {
        tabs.contains(tab) ? tab : .account
    }

    private var tabBar: some View {
        VStack(spacing: 0) {
            ScrollView(.horizontal, showsIndicators: false) {
                HStack(spacing: 22) {
                    ForEach(tabs) { item in
                        let isSelected = activeTab == item
                        Button {
                            tab = item
                        } label: {
                            VStack(spacing: 0) {
                                HStack(spacing: 6) {
                                    Image(systemName: item.icon)
                                        .font(.system(size: 13, weight: .medium))
                                        .foregroundStyle(isSelected ? Theme.accent : Theme.muted)
                                    Text(item.label)
                                        .font(.subheadline.weight(isSelected ? .semibold : .medium))
                                        .foregroundStyle(isSelected ? Theme.text : Theme.secondary)
                                }
                                .padding(.vertical, 10)

                                Rectangle()
                                    .fill(isSelected ? Theme.accent : .clear)
                                    .frame(height: 2)
                            }
                            .contentShape(Rectangle())
                        }
                        .buttonStyle(.plain)
                        .accessibilityAddTraits(isSelected ? .isSelected : [])
                    }
                }
                .padding(.horizontal, 20)
            }
            divider
        }
    }

    @ViewBuilder
    private func tabContent(_ tab: ProfileTab) -> some View {
        switch tab {
        case .account:
            TasteSettingsSection()
            divider
            accountSection
            divider
            passwordSection
            divider
            playbackSection
            divider
            radioDJSection
            divider
            scrobblingSection
            divider
            devicesSection
            divider
            recapSection
            divider
            dangerSection
        case .downloads:
            offlineSection
        case .equalizer:
            EqualizerView()
        case .library:
            if isAdmin {
                importSection
                divider
                librarySection
                divider
                libraryToolsSection
            }
        case .server:
            if isAdmin {
                updateSection
                divider
                connectSection
                divider
                serverSection
                divider
                invitesSection
                divider
                accountsSection
            }
        }
    }

    var body: some View {
        ZStack {
            Theme.background.ignoresSafeArea()

            VStack(spacing: 0) {
                JestySheetHeader(title: "Profile", subtitle: nil) {
                    dismiss()
                }

                ScrollView {
                    VStack(alignment: .leading, spacing: 0) {
                        avatarSection
                            .padding(.horizontal, 20)
                            .padding(.top, 4)
                            .padding(.bottom, 18)

                        tabBar

                        VStack(alignment: .leading, spacing: 20) {
                            if let notice {
                                Text(notice)
                                    .font(.caption)
                                    .foregroundStyle(Theme.accent)
                                    .frame(maxWidth: .infinity, alignment: .leading)
                            }
                            if let errorMessage {
                                Text(errorMessage)
                                    .font(.caption)
                                    .foregroundStyle(.red)
                                    .frame(maxWidth: .infinity, alignment: .leading)
                            }

                            if isLoading && profile == nil {
                                ProgressView()
                                    .tint(Theme.accent)
                                    .frame(maxWidth: .infinity)
                                    .padding(.vertical, 16)
                            }

                            tabContent(activeTab)

                            divider

                            JestyPillButton(
                                title: "Sign out",
                                systemImage: "rectangle.portrait.and.arrow.right",
                                kind: .danger
                            ) {
                                Task {
                                    await session.signOut()
                                    dismiss()
                                }
                            }
                        }
                        .padding(.horizontal, 20)
                        .padding(.top, 20)
                        .padding(.bottom, 36)
                    }
                }
            }
        }
        .presentationDragIndicator(.hidden)
        .photosPicker(
            isPresented: $showAvatarPicker,
            selection: $avatarItem,
            matching: .images
        )
        .onChange(of: avatarItem) { _, item in
            guard let item else {
                return
            }
            Task { await uploadAvatar(item) }
        }
        .sheet(isPresented: $showRecap) {
            RecapSheet()
        }
        .sheet(isPresented: $showCreateInvite) {
            CreateInviteSheet { invite in
                invites.insert(invite, at: 0)
                newCode = invite.code
                UIPasteboard.general.string = invite.code
                notice = "New code \(invite.code) copied to the clipboard."
            }
            .environmentObject(session)
        }
        .alert(
            "Remove your profile photo?",
            isPresented: $confirmRemoveAvatar
        ) {
            Button("Remove photo", role: .destructive) {
                Task { await removeAvatar() }
            }
            Button("Cancel", role: .cancel) {}
        } message: {
            Text("Your initials will be shown instead.")
        }
        .alert(
            "Remove all downloaded playlists?",
            isPresented: $confirmRemoveDownloads
        ) {
            Button("Remove downloads", role: .destructive) {
                offline.removeAll()
            }
            Button("Cancel", role: .cancel) {}
        } message: {
            Text("The playlists stay in your library; only the copies on this phone are deleted.")
        }
        .alert(
            "Delete your account?",
            isPresented: $confirmDeleteAccount
        ) {
            Button("Delete account", role: .destructive) {
                Task { await deleteAccount() }
            }
            Button("Cancel", role: .cancel) {}
        } message: {
            Text("This permanently deletes your account, playlists, likes, downloads and listening history from the server. This cannot be undone.")
        }
        .task {
            await load()
            if isAdmin {
                async let updateCheck: Void = checkServerUpdate()
                async let analysisLoad: Void = refreshAnalysis()
                async let locationLoad: Void = loadLibraryLocation()
                _ = await (updateCheck, analysisLoad, locationLoad)
            }
        }
        .onDisappear {
            radioDJPreviewPlayer.stop()
        }
    }

    private var avatarSection: some View {
        HStack(alignment: .center, spacing: 16) {
            Button {
                showAvatarPicker = true
            } label: {
                ZStack(alignment: .bottomTrailing) {
                    AvatarView(
                        userId: profile?.userId ?? session.tokens?.userId ?? UUID(),
                        hasAvatar: profile?.hasAvatar ?? true,
                        size: 68
                    )
                    .id(avatarVersion)
                    .overlay(Circle().stroke(Theme.line, lineWidth: 1))

                    Image(systemName: "camera.fill")
                        .font(.system(size: 10, weight: .semibold))
                        .foregroundStyle(.white)
                        .frame(width: 24, height: 24)
                        .background(Circle().fill(Theme.surfaceElevated))
                        .overlay(Circle().stroke(Theme.background, lineWidth: 2))
                }
            }
            .buttonStyle(.plain)
            .accessibilityLabel("Change profile photo")

            VStack(alignment: .leading, spacing: 4) {
                HStack(spacing: 8) {
                    Text(profile?.username ?? session.tokens?.username ?? "Account")
                        .font(.title3.weight(.bold))
                        .foregroundStyle(Theme.text)
                        .lineLimit(1)

                    if let profile {
                        let admin = profile.role == "admin"
                        Text(admin ? "Administrator" : "Member")
                            .font(.caption2.weight(.semibold))
                            .foregroundStyle(admin ? Theme.accent : Theme.secondary)
                            .padding(.horizontal, 7)
                            .padding(.vertical, 2)
                            .background(
                                RoundedRectangle(cornerRadius: 5, style: .continuous)
                                    .fill(admin ? Theme.accent.opacity(0.14) : Theme.surface)
                            )
                    }
                }

                if let email = profile?.email, !email.isEmpty {
                    Text(email)
                        .font(.caption)
                        .foregroundStyle(Theme.muted)
                        .lineLimit(1)
                }

                HStack(spacing: 14) {
                    Button(isUploadingAvatar ? "Uploading…" : "Change photo") {
                        showAvatarPicker = true
                    }
                    .font(.caption.weight(.semibold))
                    .foregroundStyle(Theme.accent)
                    .buttonStyle(.plain)
                    .disabled(isUploadingAvatar)

                    if profile?.hasAvatar == true {
                        Button("Remove") {
                            confirmRemoveAvatar = true
                        }
                        .font(.caption.weight(.medium))
                        .foregroundStyle(Theme.secondary)
                        .buttonStyle(.plain)
                    }
                }
                .padding(.top, 2)
            }

            Spacer(minLength: 0)
        }
    }

    private var libraryToolsSection: some View {
        let anyRunning = scanBusy || metadata.starting || metadata.isRunning || analysisBusy || analysis?.running == true
        return JestySection("Library tools") {
            VStack(alignment: .leading, spacing: 10) {
                Text("Rescans tags and folders on disk, fills in missing genres, album names and covers through Deezer, and analyses audio for tempo, energy and mood in one step.")
                    .font(.caption)
                    .foregroundStyle(Theme.secondary)

                if let scanMessage {
                    Text(scanMessage)
                        .font(.caption)
                        .foregroundStyle(Theme.accent)
                }

                if let genreLookup = metadata.status {
                    Text(
                        genreLookup.running
                            ? "Looking up genres \(genreLookup.processed)\(genreLookup.total > 0 ? " / \(genreLookup.total)" : "")…"
                            : genreLookup.message ?? "\(genreLookup.tagged) songs have a genre."
                    )
                    .font(.caption.weight(.semibold))
                    .foregroundStyle(Theme.text)

                    if genreLookup.running, genreLookup.total > 0 {
                        ProgressView(
                            value: Double(genreLookup.processed),
                            total: Double(genreLookup.total)
                        )
                        .tint(Theme.accent)
                    }
                }

                if let genreError = metadata.errorMessage {
                    Text(genreError)
                        .font(.caption)
                        .foregroundStyle(.red)
                }

                if let analysis {
                    Text(
                        analysis.running
                            ? "Analyzing \(analysis.processed)\(analysis.total > 0 ? " / \(analysis.total)" : "")…"
                            : analysis.message ?? "\(analysis.analyzed) songs analyzed."
                    )
                    .font(.caption.weight(.semibold))
                    .foregroundStyle(Theme.text)

                    if analysis.running, analysis.total > 0 {
                        ProgressView(
                            value: Double(analysis.processed),
                            total: Double(analysis.total)
                        )
                        .tint(Theme.accent)
                    }
                }

                if let analysisError {
                    Text(analysisError)
                        .font(.caption)
                        .foregroundStyle(.red)
                }

                JestyPillButton(
                    title: scanBusy ? "Scanning…" : (anyRunning ? "Updating…" : "Update library"),
                    systemImage: "arrow.clockwise",
                    kind: .primary,
                    busy: anyRunning,
                    disabled: anyRunning
                ) {
                    Task { await updateLibraryAll() }
                }
            }
            .frame(maxWidth: .infinity, alignment: .leading)
        }
        .task(id: analysis?.running) {
            guard analysis?.running == true else {
                return
            }
            while !Task.isCancelled {
                try? await Task.sleep(for: .seconds(1.5))
                if UIApplication.shared.applicationState != .background {
                    await refreshAnalysis()
                }
                if analysis?.running != true {
                    break
                }
            }
        }
    }

    private func updateLibraryAll() async {
        await rescanLibrary()
        if !metadata.isRunning {
            await metadata.startLookup()
        }
        if analysis?.running != true {
            await startAnalysis()
        }
    }

    private func refreshAnalysis() async {
        do {
            analysis = try await session.authorized { api, token in
                try await api.audioAnalysis(token: token)
            }
            metadata.adoptAnalysis(analysis)
            analysisError = nil
        } catch {
            analysisError = error.localizedDescription
        }
    }

    private func startAnalysis() async {
        analysisBusy = true
        analysisError = nil
        do {
            analysis = try await session.authorized { api, token in
                try await api.startAudioAnalysis(token: token)
            }
            metadata.adoptAnalysis(analysis)
        } catch {
            analysisError = error.localizedDescription
        }
        analysisBusy = false
    }

    private func rescanLibrary() async {
        scanBusy = true
        scanMessage = nil
        analysisError = nil
        // The store scans, reloads the Home shelf and bumps libraryVersion so the
        // library list refreshes too, instead of leaving stale recommendations.
        if await home.scan(session: session) {
            scanMessage = home.notice
        } else {
            analysisError = home.errorMessage
        }
        scanBusy = false
    }

    private var offlineSection: some View {
        JestySection("Offline downloads") {
            VStack(alignment: .leading, spacing: 10) {
                HStack {
                    VStack(alignment: .leading, spacing: 3) {
                        Text(offline.playlists.isEmpty
                            ? "No downloaded playlists"
                            : "\(offline.playlists.count) \(offline.playlists.count == 1 ? "playlist" : "playlists")")
                            .font(.footnote.weight(.semibold))
                            .foregroundStyle(Theme.text)
                        Text("\(formattedOfflineSize) stored on this phone")
                            .font(.caption)
                            .foregroundStyle(Theme.secondary)
                    }
                    Spacer(minLength: 8)
                    if !offline.playlists.isEmpty {
                        Button("Remove all", role: .destructive) {
                            confirmRemoveDownloads = true
                        }
                        .font(.caption.weight(.semibold))
                    }
                }

                Text("Only playlists can be downloaded. Tap Download on a playlist page; the files stay on the phone and play without a connection. iPhone keeps them in the app's own storage, so there is no folder to choose.")
                    .font(.caption)
                    .foregroundStyle(Theme.secondary)
                    .fixedSize(horizontal: false, vertical: true)

                if !offline.playlists.isEmpty {
                    Divider().overlay(Theme.line)
                    // A playlist deleted on the server leaves its files here; this
                    // list is the only place to remove such an orphan copy.
                    ForEach(offline.playlists) { record in
                        HStack(spacing: 8) {
                            VStack(alignment: .leading, spacing: 2) {
                                Text(record.name)
                                    .font(.footnote.weight(.medium))
                                    .foregroundStyle(Theme.text)
                                    .lineLimit(1)
                                Text("\(record.songs.count) \(record.songs.count == 1 ? "song" : "songs")")
                                    .font(.caption2)
                                    .foregroundStyle(Theme.muted)
                            }
                            Spacer(minLength: 8)
                            Button("Remove", role: .destructive) {
                                offline.removePlaylist(record.id)
                            }
                            .font(.caption.weight(.semibold))
                        }
                    }
                }
            }
        }
    }

    private var formattedOfflineSize: String {
        let formatter = ByteCountFormatter()
        formatter.countStyle = .file
        return formatter.string(fromByteCount: offline.usageBytes)
    }

    private var dangerSection: some View {
        JestySection("Delete account") {
            VStack(alignment: .leading, spacing: 10) {
                Text("Permanently delete your account and its data from this server. This cannot be undone.")
                    .font(.caption)
                    .foregroundStyle(Theme.secondary)
                JestyPillButton(
                    title: deletingAccount ? "Deleting…" : "Delete account",
                    systemImage: "trash",
                    kind: .danger,
                    busy: deletingAccount,
                    disabled: deletingAccount
                ) {
                    confirmDeleteAccount = true
                }
            }
        }
    }

    private func deleteAccount() async {
        deletingAccount = true
        errorMessage = nil
        do {
            try await session.deleteAccount()
            dismiss()
        } catch {
            errorMessage = error.localizedDescription
        }
        deletingAccount = false
    }

    private var devicesSection: some View {
        JestySection("Signed-in devices") {
            VStack(alignment: .leading, spacing: 10) {
                Text("Devices using your account. Sign out one you no longer use or lost.")
                    .font(.caption)
                    .foregroundStyle(Theme.secondary)
                if let sessionsError {
                    Text(sessionsError)
                        .font(.footnote)
                        .foregroundStyle(Theme.accent)
                }
                if sessions.isEmpty {
                    Text("No active sessions.")
                        .font(.footnote)
                        .foregroundStyle(Theme.muted)
                } else {
                    VStack(spacing: 0) {
                        divider
                        ForEach(sessions) { item in
                            sessionRow(item)
                            divider
                        }
                    }
                }
            }
        }
    }

    private func sessionRow(_ item: AccountSession) -> some View {
        let label = item.deviceName?.isEmpty == false
            ? (item.deviceName ?? "Unknown device")
            : "Unknown device"
        return HStack(spacing: 10) {
            VStack(alignment: .leading, spacing: 2) {
                HStack(spacing: 6) {
                    Text(label)
                        .font(.subheadline.weight(.semibold))
                        .foregroundStyle(Theme.text)
                        .lineLimit(1)
                    if item.current {
                        Text("This device")
                            .font(.caption2.weight(.semibold))
                            .foregroundStyle(Theme.accent)
                    }
                }
                Text("Last seen \(item.lastSeenAt.formatted(date: .abbreviated, time: .shortened))")
                    .font(.caption2)
                    .foregroundStyle(Theme.muted)
            }
            Spacer(minLength: 4)
            if sessionBusyId == item.id {
                ProgressView()
                    .tint(Theme.accent)
            } else {
                Button("Sign out") {
                    Task { await revokeSession(item) }
                }
                .font(.caption.weight(.semibold))
                .foregroundStyle(Theme.accent)
                .buttonStyle(.plain)
                .accessibilityLabel("Sign out \(label)")
            }
        }
        .padding(.vertical, 11)
    }

    private func revokeSession(_ item: AccountSession) async {
        sessionBusyId = item.id
        sessionsError = nil
        notice = nil
        do {
            if item.current {
                // Signing out this device drops the local session as well.
                await session.signOut()
                return
            }
            try await session.authorized { api, token in
                try await api.revokeSession(id: item.id, token: token)
            }
            sessions.removeAll { $0.id == item.id }
            notice = "Signed out \(item.deviceName ?? "that device")."
        } catch {
            sessionsError = error.localizedDescription
        }
        sessionBusyId = nil
    }

    private var scrobblingSection: some View {
        JestySection("ListenBrainz") {
            VStack(alignment: .leading, spacing: 10) {
                Text(listenBrainzConnected
                    ? "Scrobbling is on. Completed plays are sent to ListenBrainz."
                    : "Paste your ListenBrainz user token to scrobble completed plays.")
                    .font(.caption)
                    .foregroundStyle(Theme.secondary)
                if let scrobblingError {
                    Text(scrobblingError)
                        .font(.footnote)
                        .foregroundStyle(Theme.accent)
                }
                JestyField(
                    label: "User token",
                    placeholder: "Paste your ListenBrainz token",
                    text: $listenBrainzInput,
                    secure: true
                )
                JestyPillButton(
                    title: listenBrainzConnected ? "Update token" : "Connect",
                    systemImage: "checkmark.circle",
                    busy: scrobblingBusy,
                    disabled: listenBrainzInput.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
                ) {
                    Task { await saveListenBrainz(clear: false) }
                }
                if listenBrainzConnected {
                    JestyPillButton(
                        title: "Disconnect",
                        kind: .secondary,
                        disabled: scrobblingBusy
                    ) {
                        Task { await saveListenBrainz(clear: true) }
                    }
                }
            }
        }
    }

    private var playbackSection: some View {
        JestySection("Playback") {
            VStack(alignment: .leading, spacing: 12) {
                Toggle("Normalise loudness (ReplayGain)", isOn: $normalizeLoudness)
                    .onChange(of: normalizeLoudness) { _, value in
                        PlaybackPreferences.normalizeLoudness = value
                    }
                Stepper(
                    crossfadeSeconds > 0
                        ? "Crossfade: \(Int(crossfadeSeconds)) s"
                        : "Crossfade: Off",
                    value: $crossfadeSeconds,
                    in: 0...12,
                    step: 1
                )
                .onChange(of: crossfadeSeconds) { _, value in
                    PlaybackPreferences.crossfadeSeconds = value
                }
                Text("Loudness normalisation uses each track's analysed loudness. Crossfade fades the end of one track into the start of the next.")
                    .font(.caption)
                    .foregroundStyle(Theme.secondary)
            }
        }
    }

    private var radioDJServerAvailable: Bool {
        radioDJStatus?.isAvailable == true
    }

    private var radioDJSection: some View {
        JestySection("Radio DJ") {
            VStack(alignment: .leading, spacing: 12) {
                if let status = radioDJStatus {
                    if status.enabled && status.isAvailable {
                        Text("Spoken intros between songs from \(status.displayName).")
                            .font(.caption)
                            .foregroundStyle(Theme.secondary)
                        if !status.llmConfigured {
                            Text("No language model is configured; Radio DJ uses built-in scripts.")
                                .font(.caption)
                                .foregroundStyle(Theme.secondary)
                        }
                    } else if !status.enabled {
                        Text("Radio DJ is disabled on the server.")
                            .font(.caption)
                            .foregroundStyle(Theme.secondary)
                    } else if !status.ttsConfigured {
                        Text("No text-to-speech voice is configured on the server.")
                            .font(.caption)
                            .foregroundStyle(Theme.secondary)
                    } else {
                        Text("The voice server is configured but not reachable right now.")
                            .font(.caption)
                            .foregroundStyle(Theme.secondary)
                    }
                } else if let radioDJStatusError {
                    Text(radioDJStatusError)
                        .font(.caption)
                        .foregroundStyle(Theme.secondary)
                } else {
                    Text("Checking Radio DJ availability…")
                        .font(.caption)
                        .foregroundStyle(Theme.secondary)
                }

                Toggle("Enable Radio DJ", isOn: $radioDJEnabled)
                    .disabled(!radioDJServerAvailable)
                    .onChange(of: radioDJEnabled) { _, value in
                        PlaybackPreferences.radioDjEnabled = value
                        player.radioDjPreferencesDidChange()
                        if !value {
                            radioDJPreviewPlayer.stop()
                            radioDJPreviewError = nil
                        }
                    }

                if radioDJServerAvailable && radioDJEnabled {
                    Stepper(
                        radioDJEverySongs <= 1
                            ? "After every song"
                            : "Every \(radioDJEverySongs) songs",
                        value: $radioDJEverySongs,
                        in: 1...15,
                        step: 1
                    )
                    .onChange(of: radioDJEverySongs) { _, value in
                        let clamped = max(1, min(15, value))
                        radioDJEverySongs = clamped
                        PlaybackPreferences.radioDjEverySongs = clamped
                        player.radioDjPreferencesDidChange()
                    }
                }

                if radioDJServerAvailable && radioDJEnabled {
                    if let radioDJPreviewError {
                        Text(radioDJPreviewError)
                            .font(.footnote)
                            .foregroundStyle(Theme.accent)
                    }

                    JestyPillButton(
                        title: radioDJPreviewPlayer.isPlaying ? "Stop preview" : "Preview voice",
                        systemImage: radioDJPreviewPlayer.isPlaying ? "stop.fill" : "play.fill",
                        kind: .secondary,
                        busy: radioDJPreviewBusy,
                        disabled: !radioDJServerAvailable
                    ) {
                        Task { await previewRadioDJ() }
                    }
                }

                Text("Radio DJ speaks a short introduction before selected tracks. Tap the LIVE pill while it is talking to mute it.")
                    .font(.caption)
                    .foregroundStyle(Theme.secondary)
            }
        }
    }

    private func previewRadioDJ() async {
        if radioDJPreviewPlayer.isPlaying {
            radioDJPreviewPlayer.stop()
            return
        }
        radioDJPreviewError = nil
        radioDJPreviewBusy = true
        defer { radioDJPreviewBusy = false }
        let localHour = Calendar.current.component(.hour, from: Date())
        do {
            let preview = try await session.authorized { api, token in
                try await api.radioDjPreview(localHour: localHour, token: token)
            }
            guard preview.hasAudio, let audioUrl = preview.audioUrl, !audioUrl.isEmpty else {
                radioDJPreviewError = "No preview voice is available on the server."
                return
            }
            let data = try await session.authorized { api, token in
                try await api.radioDjClipData(audioUrl: audioUrl, token: token)
            }
            // Preview must be audible even on the silent switch before any
            // music has activated the session.
            RadioDJAudioPlayer.activatePlaybackSession()
            try radioDJPreviewPlayer.play(data: data)
        } catch {
            radioDJPreviewError = error.localizedDescription
        }
    }

    private var recapSection: some View {
        JestySection("Year in review") {
            VStack(alignment: .leading, spacing: 10) {
                Text("See your most played songs, artists and genres from the last year.")
                    .font(.caption)
                    .foregroundStyle(Theme.secondary)
                JestyPillButton(title: "Open year in review", systemImage: "calendar") {
                    showRecap = true
                }
            }
        }
    }

    private func saveListenBrainz(clear: Bool) async {
        scrobblingBusy = true
        scrobblingError = nil
        notice = nil
        let value = listenBrainzInput.trimmingCharacters(in: .whitespacesAndNewlines)
        do {
            let settings = try await session.authorized { api, token in
                try await api.updateScrobbling(
                    listenBrainzToken: clear || value.isEmpty ? nil : value,
                    token: token
                )
            }
            listenBrainzConnected = settings.listenBrainzConnected
            if settings.listenBrainzConnected {
                listenBrainzInput = ""
            }
            notice = settings.listenBrainzConnected
                ? "ListenBrainz scrobbling is on."
                : "ListenBrainz scrobbling is off."
        } catch {
            scrobblingError = error.localizedDescription
        }
        scrobblingBusy = false
    }

    private var accountSection: some View {
        JestySection("Account") {
            VStack(spacing: 0) {
                divider
                infoRow("Username", profile?.username ?? session.tokens?.username ?? "—")
                divider
                infoRow("Email", profile?.email ?? "No email")
                divider
                infoRow("Role", (profile?.role ?? "—").capitalized)
            }
        }
    }

    private var canSubmitPassword: Bool {
        !currentPassword.isEmpty && newPassword.count >= 12 && !confirmNewPassword.isEmpty
    }

    private var passwordSection: some View {
        JestySection("Change password") {
            VStack(alignment: .leading, spacing: 10) {
                Text("Your other signed-in devices will be logged out.")
                    .font(.caption)
                    .foregroundStyle(Theme.secondary)
                JestyField(
                    label: "Current password",
                    placeholder: "Your current password",
                    text: $currentPassword,
                    secure: true,
                    contentType: .password,
                    autocapitalization: .never
                )
                JestyField(
                    label: "New password",
                    placeholder: "At least 12 characters",
                    text: $newPassword,
                    secure: true,
                    contentType: .newPassword,
                    autocapitalization: .never
                )
                JestyField(
                    label: "Confirm new password",
                    placeholder: "Repeat the new password",
                    text: $confirmNewPassword,
                    secure: true,
                    contentType: .newPassword,
                    autocapitalization: .never
                )
                if let passwordError {
                    Text(passwordError)
                        .font(.footnote)
                        .foregroundStyle(Theme.accent)
                }
                if let passwordNotice {
                    Text(passwordNotice)
                        .font(.footnote)
                        .foregroundStyle(Theme.accent)
                }
                JestyPillButton(
                    title: savingPassword ? "Updating…" : "Update password",
                    systemImage: "lock",
                    busy: savingPassword,
                    disabled: savingPassword || !canSubmitPassword
                ) {
                    Task { await submitPassword() }
                }
            }
        }
    }

    private func submitPassword() async {
        passwordError = nil
        passwordNotice = nil
        guard newPassword == confirmNewPassword else {
            passwordError = "The new passwords do not match."
            return
        }
        guard newPassword.count >= 12 else {
            passwordError = "Use at least 12 characters for the new password."
            return
        }
        savingPassword = true
        do {
            try await session.changePassword(
                currentPassword: currentPassword,
                newPassword: newPassword
            )
            currentPassword = ""
            newPassword = ""
            confirmNewPassword = ""
            passwordNotice = "Password updated. Your other signed-in devices have been signed out."
        } catch {
            passwordError = error.localizedDescription
        }
        savingPassword = false
    }

    // MARK: - Server update

    private var updateAvailable: Bool { serverUpdate?.available == true }
    private var updateUnsupported: Bool { serverUpdate?.supported == false }
    private var updateBlocked: Bool { serverUpdate?.partyRunning == true }

    private var updateDetail: String {
        guard let serverUpdate else {
            return "Check whether a newer server build is available."
        }
        if !serverUpdate.supported {
            return serverUpdate.reason ?? "This server cannot update itself."
        }
        if serverUpdate.available {
            let revision = serverUpdate.latestRevision ?? "a newer build"
            return serverUpdate.branch.map { "New version \(revision) on \($0)." }
                ?? "New version \(revision)."
        }
        if let revision = serverUpdate.currentRevision {
            return serverUpdate.branch.map { "Running \($0) at \(revision)." } ?? "Running \(revision)."
        }
        return "This server is up to date."
    }

    private var updateActionTitle: String {
        if updateBusy { return "Working…" }
        if updateAvailable {
            return "Update to \(serverUpdate?.latestRevision ?? "the latest build")"
        }
        return "Check for updates"
    }

    private var updateSection: some View {
        JestySection("Update") {
            VStack(alignment: .leading, spacing: 10) {
                Text(updateDetail)
                    .font(.caption)
                    .foregroundStyle(Theme.secondary)
                    .fixedSize(horizontal: false, vertical: true)

                if updateBlocked {
                    Text("A listening party is running. Wait for it to end.")
                        .font(.caption)
                        .foregroundStyle(Theme.secondary)
                }
                if let updateMessage {
                    Text(updateMessage)
                        .font(.caption)
                        .foregroundStyle(Theme.accent)
                }
                if let updateError {
                    Text(updateError)
                        .font(.caption)
                        .foregroundStyle(.red)
                }
                if updateBusy {
                    ProgressView()
                        .tint(Theme.accent)
                }

                Button {
                    Task {
                        if updateAvailable {
                            await startServerUpdate()
                        } else {
                            await checkServerUpdate()
                        }
                    }
                } label: {
                    Text(updateActionTitle)
                        .font(.footnote.weight(.semibold))
                        .frame(maxWidth: .infinity)
                        .frame(height: 40)
                        .background(
                            updateAvailable ? Theme.success : Theme.surface,
                            in: RoundedRectangle(cornerRadius: 8, style: .continuous)
                        )
                        .overlay(
                            RoundedRectangle(cornerRadius: 8, style: .continuous)
                                .stroke(updateAvailable ? .clear : Theme.line, lineWidth: 1)
                        )
                        .foregroundStyle(updateAvailable ? .white : Theme.text)
                }
                .buttonStyle(.plain)
                .disabled(updateBusy || updateUnsupported || (updateAvailable && updateBlocked))
                .opacity(updateBusy || updateUnsupported ? 0.55 : 1)
            }
        }
    }

    private func checkServerUpdate() async {
        updateBusy = true
        defer { updateBusy = false }
        do {
            serverUpdate = try await session.authorized { api, token in
                try await api.serverUpdate(token: token)
            }
            updateError = nil
        } catch {
            serverUpdate = nil
            updateError = error.localizedDescription
        }
    }

    private func startServerUpdate() async {
        updateBusy = true
        updateMessage = nil
        defer { updateBusy = false }
        do {
            updateMessage = try await session.authorized { api, token in
                try await api.startServerUpdate(token: token)
            }
            updateError = nil
            // The installer pulls, rebuilds and restarts the API. Watch the cheap
            // local state until the restarted server reports the new revision, so
            // the card never sits on "Working…" after the update finished.
            for _ in 0..<360 {
                try? await Task.sleep(for: .seconds(2))
                if Task.isCancelled { return }
                guard let state = try? await session.authorized({ api, token in
                    try await api.serverUpdateState(token: token)
                }) else {
                    // The API is down while it restarts; keep waiting.
                    continue
                }
                if state.updateRunning { continue }
                if !state.supported {
                    updateError = "This server does not offer updates yet."
                    return
                }
                if state.available {
                    updateError = "The update did not apply. Check the server logs and try again."
                    await checkServerUpdate()
                    return
                }
                if let revision = state.currentRevision {
                    updateMessage = "Server updated to \(revision)."
                } else {
                    updateMessage = "Server updated."
                }
                await checkServerUpdate()
                return
            }
            updateError = "The update is taking longer than usual. Check the server logs."
        } catch {
            updateError = error.localizedDescription
        }
    }

    private var serverSection: some View {
        JestySection("Server") {
            VStack(alignment: .leading, spacing: 10) {
                Toggle(isOn: Binding(
                    get: { requireInvite },
                    set: { value in
                        guard value != requireInvite else { return }
                        requireInvite = value
                        Task { await updateRequireInvite(value) }
                    }
                )) {
                    VStack(alignment: .leading, spacing: 3) {
                        Text("Require an invite code")
                            .font(.footnote.weight(.semibold))
                            .foregroundStyle(Theme.text)
                        Text("New accounts need a code from you before they can join this server.")
                            .font(.caption)
                            .foregroundStyle(Theme.secondary)
                            .fixedSize(horizontal: false, vertical: true)
                    }
                }
                .tint(Theme.accent)
                .disabled(settingsBusy || !settingsLoaded)

                if settingsBusy {
                    ProgressView()
                        .tint(Theme.accent)
                }

                if let settingsError {
                    Text(settingsError)
                        .font(.caption)
                        .foregroundStyle(.red)
                }
            }
        }
    }

    private var connectSection: some View {
        JestySection("Connect a phone") {
            VStack(alignment: .leading, spacing: 12) {
                Text("Scan this code with the Jesty app on another phone. It fills in this server's address and invite code, so nobody has to type them. The code is created only when you ask for it.")
                    .font(.caption)
                    .foregroundStyle(Theme.secondary)
                    .fixedSize(horizontal: false, vertical: true)

                if showConnect, let connectQr {
                    Image(uiImage: connectQr)
                        .interpolation(.none)
                        .resizable()
                        .scaledToFit()
                        .frame(maxWidth: 200, maxHeight: 200)
                        .padding(12)
                        .background(
                            RoundedRectangle(cornerRadius: 8, style: .continuous)
                                .fill(Color.white)
                        )
                        .frame(maxWidth: .infinity)
                        .accessibilityLabel("QR code with the server address")
                }

                if showConnect, let connectInfo {
                    VStack(alignment: .leading, spacing: 10) {
                        connectValueRow(label: "Server address", value: connectInfo.url)
                        if let code = connectInfo.inviteCode {
                            connectValueRow(label: "Invite code", value: code)
                        }
                    }

                    Text(
                        connectInfo.requireInvite
                            ? "Accounts need an invite code. This code is reusable; revoke it from the invite list when you no longer need it."
                            : "Invitations are off, so the code only fills in the address."
                    )
                    .font(.caption2)
                    .foregroundStyle(Theme.muted)
                    .fixedSize(horizontal: false, vertical: true)
                }

                if showConnect {
                    JestyPillButton(title: "Hide code", systemImage: "xmark", kind: .secondary) {
                        hideConnectCode()
                    }
                } else {
                    JestyPillButton(
                        title: connectBusy ? "Creating\u{2026}" : "Show pairing QR",
                        systemImage: "qrcode",
                        busy: connectBusy
                    ) {
                        Task { await showConnectCode() }
                    }
                }

                if let connectError {
                    Text(connectError)
                        .font(.caption)
                        .foregroundStyle(.red)
                }
            }
        }
    }

    private func connectValueRow(label: String, value: String) -> some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(label)
                .font(.caption2)
                .foregroundStyle(Theme.secondary)
            HStack(spacing: 8) {
                Text(value)
                    .font(.system(.footnote, design: .monospaced).weight(.semibold))
                    .foregroundStyle(Theme.text)
                    .lineLimit(1)
                    .truncationMode(.middle)
                    .textSelection(.enabled)
                Spacer(minLength: 4)
                JestyIconButton(systemName: "doc.on.doc", help: "Copy \(label.lowercased())") {
                    UIPasteboard.general.string = value
                    notice = "\(label) copied."
                }
            }
        }
    }

    private func showConnectCode() async {
        connectBusy = true
        connectError = nil
        do {
            let info = try await session.authorized { api, token in
                try await api.serverConnectInfo(token: token)
            }
            let png = try await session.authorized { api, token in
                try await api.serverConnectQr(token: token)
            }
            guard let image = UIImage(data: png) else {
                connectError = "Could not read the pairing code."
                connectBusy = false
                return
            }
            connectInfo = info
            connectQr = image
            withAnimation(.easeOut(duration: 0.16)) {
                showConnect = true
            }
            // The server keeps a reusable "Phone connect" invite for the code; the
            // list was loaded before it existed, so refresh it.
            if let refreshed = try? await session.authorized({ api, token in
                try await api.invites(token: token)
            }) {
                invites = refreshed
            }
        } catch {
            connectError = error.localizedDescription
        }
        connectBusy = false
    }

    private func hideConnectCode() {
        withAnimation(.easeOut(duration: 0.16)) {
            showConnect = false
        }
        connectQr = nil
        connectInfo = nil
    }

    private var importSection: some View {
        JestySection("Import songs") {
            VStack(alignment: .leading, spacing: 10) {
                Text("Upload audio files from this phone into the server's library. They land in the folder below and are scanned like any other track.")
                    .font(.caption)
                    .foregroundStyle(Theme.secondary)
                    .fixedSize(horizontal: false, vertical: true)

                if home.isImporting {
                    HStack(spacing: 10) {
                        ProgressView().tint(Theme.accent)
                        Text("Uploading songs…")
                            .font(.caption)
                            .foregroundStyle(Theme.secondary)
                    }
                }

                if let notice = importNotice {
                    Text(notice)
                        .font(.caption)
                        .foregroundStyle(Theme.accent)
                }
                if let error = importError {
                    Text(error)
                        .font(.caption)
                        .foregroundStyle(.red)
                }

                JestyPillButton(
                    title: home.isImporting ? "Uploading…" : "Import songs",
                    systemImage: "square.and.arrow.up",
                    kind: .secondary,
                    busy: home.isImporting,
                    disabled: home.isImporting
                ) {
                    showFileImporter = true
                }
            }
            .frame(maxWidth: .infinity, alignment: .leading)
        }
        .fileImporter(
            isPresented: $showFileImporter,
            allowedContentTypes: [.audio],
            allowsMultipleSelection: true
        ) { result in
            guard case .success(let urls) = result else {
                return
            }
            Task { await importSongs(urls) }
        }
    }

    private func importSongs(_ urls: [URL]) async {
        importNotice = nil
        importError = nil
        if await home.importFiles(urls, session: session) {
            importNotice = home.notice
        } else {
            importError = home.errorMessage
        }
    }

    private var librarySection: some View {
        JestySection("Server library folder") {
            VStack(alignment: .leading, spacing: 10) {
                Text("Where this server saves imported songs and playlists. This is not the folder used for downloads on this phone.")
                    .font(.caption)
                    .foregroundStyle(Theme.secondary)
                    .fixedSize(horizontal: false, vertical: true)

                JestyField(
                    label: "Folder",
                    placeholder: libraryLocation?.defaultPath ?? "music",
                    text: $libraryPath
                )

                HStack(spacing: 10) {
                    JestyPillButton(
                        title: libraryLocationBusy ? "Saving…" : "Save folder",
                        systemImage: "externaldrive",
                        kind: .secondary,
                        busy: libraryLocationBusy,
                        disabled: libraryPath.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
                            || libraryPath == libraryLocation?.path
                    ) {
                        Task { await saveLibraryLocation() }
                    }

                    if let defaultPath = libraryLocation?.defaultPath,
                       defaultPath != libraryLocation?.path {
                        Button("Use default") {
                            libraryPath = defaultPath
                        }
                        .font(.caption.weight(.semibold))
                    }
                }

                Text("Changing the folder does not move existing files, and the next scan only looks at the new folder.")
                    .font(.caption2)
                    .foregroundStyle(Theme.muted)
                    .fixedSize(horizontal: false, vertical: true)

                if let libraryLocationNotice {
                    Text(libraryLocationNotice)
                        .font(.caption)
                        .foregroundStyle(Theme.accent)
                }
                if let libraryLocationError {
                    Text(libraryLocationError)
                        .font(.caption)
                        .foregroundStyle(.red)
                }
            }
        }
    }

    private func loadLibraryLocation() async {
        do {
            let location = try await session.authorized { api, token in
                try await api.libraryLocation(token: token)
            }
            libraryLocation = location
            libraryPath = location.path
            libraryLocationError = nil
        } catch {
            libraryLocationError = error.localizedDescription
        }
    }

    private func saveLibraryLocation() async {
        let trimmed = libraryPath.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else {
            return
        }
        libraryLocationBusy = true
        libraryLocationError = nil
        libraryLocationNotice = nil
        do {
            let location = try await session.authorized { api, token in
                try await api.updateLibraryLocation(path: trimmed, token: token)
            }
            libraryLocation = location
            libraryPath = location.path
            libraryLocationNotice = "New imports will be saved in that folder."
        } catch {
            libraryLocationError = error.localizedDescription
        }
        libraryLocationBusy = false
    }

    private var invitesSection: some View {
        JestySection("Invite friends") {
            VStack(alignment: .leading, spacing: 10) {
                Text("Share a code so someone can create an account on your server.")
                    .font(.caption)
                    .foregroundStyle(Theme.secondary)

                if let newCode {
                    HStack(spacing: 10) {
                        Text(newCode)
                            .font(.system(.subheadline, design: .monospaced).weight(.bold))
                            .foregroundStyle(Theme.text)
                        Spacer()
                        JestyIconButton(systemName: "doc.on.doc", help: "Copy code") {
                            UIPasteboard.general.string = newCode
                            notice = "Code copied."
                        }
                        ShareLink(item: newCode) {
                            Image(systemName: "square.and.arrow.up")
                                .font(.system(size: 14, weight: .semibold))
                                .foregroundStyle(Theme.text)
                                .frame(width: 36, height: 36)
                                .background(Circle().fill(Theme.surfaceElevated))
                        }
                    }
                    .padding(12)
                    .background(
                        RoundedRectangle(cornerRadius: 12, style: .continuous)
                            .fill(Theme.accent.opacity(0.12))
                    )
                }

                if invites.isEmpty {
                    Text("No invite codes yet.")
                        .font(.footnote)
                        .foregroundStyle(Theme.muted)
                } else {
                    VStack(spacing: 0) {
                        divider
                        ForEach(invites) { invite in
                            inviteRow(invite)
                            divider
                        }
                    }
                }

                JestyPillButton(title: "Create code", systemImage: "plus") {
                    showCreateInvite = true
                }
            }
        }
    }

    private func inviteRow(_ invite: Invite) -> some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack(spacing: 8) {
                Text(invite.code)
                    .font(.system(.footnote, design: .monospaced).weight(.semibold))
                    .foregroundStyle(Theme.text)
                Spacer(minLength: 4)
                Button {
                    UIPasteboard.general.string = invite.code
                    notice = "Code copied."
                } label: {
                    Image(systemName: "doc.on.doc")
                        .font(.system(size: 13, weight: .semibold))
                        .foregroundStyle(Theme.secondary)
                        .frame(width: 30, height: 30)
                }
                .buttonStyle(.plain)
                .accessibilityLabel("Copy invite code")

                ShareLink(item: invite.code) {
                    Image(systemName: "square.and.arrow.up")
                        .font(.system(size: 13, weight: .semibold))
                        .foregroundStyle(Theme.secondary)
                        .frame(width: 30, height: 30)
                }

                Button {
                    Task { await revoke(invite) }
                } label: {
                    Image(systemName: "trash")
                        .font(.system(size: 13, weight: .semibold))
                        .foregroundStyle(Theme.muted)
                        .frame(width: 30, height: 30)
                }
                .buttonStyle(.plain)
                .accessibilityLabel("Revoke invite code")
            }

            Text(inviteDetail(invite))
                .font(.caption2)
                .foregroundStyle(Theme.muted)
                .lineLimit(2)
        }
        .padding(.vertical, 10)
    }

    private func inviteDetail(_ invite: Invite) -> String {
        var parts: [String] = []
        if let note = invite.note, !note.isEmpty {
            parts.append(note)
        }
        if let maxUses = invite.maxUses {
            parts.append("\(invite.useCount)/\(maxUses) uses")
        } else {
            parts.append("\(invite.useCount) uses")
        }
        if let expiresAt = invite.expiresAt {
            let formatter = DateFormatter()
            formatter.dateStyle = .medium
            parts.append("expires \(formatter.string(from: expiresAt))")
        }
        if let name = invite.lastUsedByUsername, !name.isEmpty {
            parts.append("last used by \(name)")
        }
        return parts.joined(separator: " · ")
    }

    private func infoRow(_ label: String, _ value: String) -> some View {
        HStack {
            Text(label)
                .font(.footnote)
                .foregroundStyle(Theme.secondary)
            Spacer(minLength: 8)
            Text(value)
                .font(.footnote.weight(.semibold))
                .foregroundStyle(Theme.text)
                .lineLimit(1)
        }
        .padding(.vertical, 11)
    }

    private var divider: some View {
        Rectangle()
            .fill(Theme.line)
            .frame(height: 0.5)
    }

    private var accountsSection: some View {
        JestySection("Accounts") {
            VStack(alignment: .leading, spacing: 10) {
                Text("Reset a password for someone who forgot theirs. Their devices are signed out and the new password is shown once to pass along.")
                    .font(.caption)
                    .foregroundStyle(Theme.secondary)

                if let passwordReset {
                    VStack(alignment: .leading, spacing: 8) {
                        Text("New password for \(passwordReset.username)")
                            .font(.footnote.weight(.semibold))
                            .foregroundStyle(Theme.text)
                        HStack(spacing: 10) {
                            Text(passwordReset.password)
                                .font(.system(.subheadline, design: .monospaced).weight(.bold))
                                .foregroundStyle(Theme.text)
                                .textSelection(.enabled)
                            Spacer(minLength: 4)
                            JestyIconButton(systemName: "doc.on.doc", help: "Copy password") {
                                UIPasteboard.general.string = passwordReset.password
                                notice = "Password copied."
                            }
                            ShareLink(item: passwordReset.password) {
                                Image(systemName: "square.and.arrow.up")
                                    .font(.system(size: 14, weight: .semibold))
                                    .foregroundStyle(Theme.text)
                                    .frame(width: 36, height: 36)
                                    .background(Circle().fill(Theme.surfaceElevated))
                            }
                        }
                    }
                    .padding(12)
                    .background(
                        RoundedRectangle(cornerRadius: 12, style: .continuous)
                            .fill(Theme.accent.opacity(0.12))
                    )
                }

                if accounts.isEmpty {
                    Text("No other accounts yet.")
                        .font(.footnote)
                        .foregroundStyle(Theme.muted)
                } else {
                    VStack(spacing: 0) {
                        divider
                        ForEach(accounts) { user in
                            accountRow(user)
                            divider
                        }
                    }
                }
            }
        }
    }

    private func accountRow(_ user: AdminUserSummary) -> some View {
        HStack(spacing: 10) {
            VStack(alignment: .leading, spacing: 2) {
                Text(user.username)
                    .font(.subheadline.weight(.semibold))
                    .foregroundStyle(Theme.text)
                Text(accountDetail(user))
                    .font(.caption2)
                    .foregroundStyle(Theme.muted)
                    .lineLimit(2)
            }
            Spacer(minLength: 4)
            if user.locked {
                Text("Locked")
                    .font(.caption2.weight(.semibold))
                    .foregroundStyle(Theme.accent)
            }
            if user.id != profile?.userId {
                if resetBusyId == user.id {
                    ProgressView()
                        .tint(Theme.accent)
                } else {
                    Button("Reset") {
                        Task { await resetPassword(for: user) }
                    }
                    .font(.caption.weight(.semibold))
                    .foregroundStyle(Theme.accent)
                    .buttonStyle(.plain)
                    .accessibilityLabel("Reset password for \(user.username)")
                }
            }
        }
        .padding(.vertical, 10)
    }

    private func accountDetail(_ user: AdminUserSummary) -> String {
        var parts: [String] = []
        let email = user.email.flatMap { $0.isEmpty ? nil : $0 } ?? "No email"
        parts.append(email)
        parts.append(user.role == "admin" ? "Administrator" : "User")
        if user.id == profile?.userId {
            parts.append("that is you")
        }
        return parts.joined(separator: " · ")
    }

    private func resetPassword(for user: AdminUserSummary) async {
        resetBusyId = user.id
        errorMessage = nil
        notice = nil
        do {
            let reset = try await session.authorized { api, token in
                try await api.resetUserPassword(userId: user.id, token: token)
            }
            passwordReset = reset
            if let index = accounts.firstIndex(where: { $0.id == user.id }) {
                let current = accounts[index]
                accounts[index] = AdminUserSummary(
                    id: current.id,
                    username: current.username,
                    email: current.email,
                    role: current.role,
                    createdAt: current.createdAt,
                    locked: false
                )
            }
            notice = "Password reset for \(reset.username)."
        } catch {
            errorMessage = error.localizedDescription
        }
        resetBusyId = nil
    }

    private func load() async {
        if let userId = session.tokens?.userId {
            ArtworkStore.shared.clearAvatar(userId)
        }
        isLoading = true
        errorMessage = nil
        do {
            let fetched = try await session.authorized { api, token in
                try await api.accountProfile(token: token)
            }
            profile = fetched
            avatarVersion += 1
            sessions = (try? await session.authorized { api, token in
                try await api.sessions(token: token)
            }) ?? []
            listenBrainzConnected = (try? await session.authorized { api, token in
                try await api.scrobbling(token: token)
            })?.listenBrainzConnected ?? false
            await loadRadioDJStatus()
            if fetched.role == "admin" {
                invites = (try? await session.authorized { api, token in
                    try await api.invites(token: token)
                }) ?? []
                accounts = (try? await session.authorized { api, token in
                    try await api.adminUsers(token: token)
                }) ?? []

                if let settings = try? await session.authorized({ api, token in
                    try await api.serverSettings(token: token)
                }) {
                    requireInvite = settings.requireInvite
                    settingsLoaded = true
                    settingsError = nil
                } else {
                    settingsError = "Could not load the server settings."
                }
            }
        } catch {
            errorMessage = error.localizedDescription
        }
        isLoading = false
    }

    private func loadRadioDJStatus() async {
        do {
            let status = try await session.authorized { api, token in
                try await api.radioDjStatus(token: token)
            }
            radioDJStatus = status
            radioDJStatusError = nil
            player.applyRadioDJStatus(status)
            let available = status.enabled && status.ttsConfigured
            if !available {
                // The server cannot speak right now, so do not leave a stale
                // local enable flag that would keep the player asking for clips.
                radioDJEnabled = false
                if PlaybackPreferences.radioDjEnabled {
                    PlaybackPreferences.radioDjEnabled = false
                    player.radioDjPreferencesDidChange()
                }
            }
        } catch {
            radioDJStatus = nil
            radioDJStatusError = "Radio DJ is not available on this server."
        }
    }

    private func updateRequireInvite(_ value: Bool) async {
        settingsBusy = true
        settingsError = nil
        notice = nil
        do {
            let updated = try await session.authorized { api, token in
                try await api.updateServerSettings(requireInvite: value, token: token)
            }
            requireInvite = updated.requireInvite
            notice = updated.requireInvite
                ? "New accounts now need an invite code."
                : "Registration is open to everyone."
        } catch {
            requireInvite = !value
            settingsError = error.localizedDescription
        }
        settingsBusy = false
    }

    private func uploadAvatar(_ item: PhotosPickerItem) async {
        isUploadingAvatar = true
        errorMessage = nil
        defer {
            isUploadingAvatar = false
            avatarItem = nil
        }
        do {
            guard
                let data = try await item.loadTransferable(type: Data.self),
                let jpeg = ImageUploader.jpeg(from: data)
            else {
                errorMessage = "Could not read that image."
                return
            }
            try await session.authorized { api, token in
                try await api.updateAvatar(image: jpeg, token: token)
            }
            ArtworkStore.shared.clearAvatars()
            avatarVersion += 1
            await load()
            onAvatarChanged?()
            notice = "Profile photo updated."
        } catch {
            errorMessage = error.localizedDescription
        }
    }

    private func removeAvatar() async {
        errorMessage = nil
        do {
            try await session.authorized { api, token in
                try await api.deleteAvatar(token: token)
            }
            ArtworkStore.shared.clearAvatars()
            avatarVersion += 1
            await load()
            onAvatarChanged?()
            notice = "Profile photo removed."
        } catch {
            errorMessage = error.localizedDescription
        }
    }

    private func revoke(_ invite: Invite) async {
        do {
            try await session.authorized { api, token in
                try await api.revokeInvite(id: invite.id, token: token)
            }
            invites.removeAll { $0.id == invite.id }
            if newCode == invite.code {
                newCode = nil
            }
            notice = "Invite code revoked."
        } catch {
            errorMessage = error.localizedDescription
        }
    }
}

private struct CreateInviteSheet: View {
    let onCreated: (Invite) -> Void

    @EnvironmentObject private var session: Session
    @Environment(\.dismiss) private var dismiss

    @State private var note = ""
    @State private var days = "7"
    @State private var maxUses = ""
    @State private var isBusy = false
    @State private var errorMessage: String?

    var body: some View {
        ZStack {
            Theme.background.ignoresSafeArea()

            VStack(spacing: 0) {
                JestySheetHeader(title: "New invite code") {
                    dismiss()
                }

                ScrollView {
                    VStack(alignment: .leading, spacing: 16) {
                        JestyField(label: "Note", placeholder: "Who is this for? (optional)", text: $note)

                        HStack(spacing: 12) {
                            JestyField(
                                label: "Expires in (days)",
                                placeholder: "7",
                                text: $days,
                                keyboard: .numberPad
                            )
                            JestyField(
                                label: "Max uses",
                                placeholder: "Unlimited",
                                text: $maxUses,
                                keyboard: .numberPad
                            )
                        }

                        Text("Leave max uses empty for a code that never runs out.")
                            .font(.caption)
                            .foregroundStyle(Theme.muted)

                        if let errorMessage {
                            Text(errorMessage)
                                .font(.footnote)
                                .foregroundStyle(.red)
                        }

                        JestyPillButton(title: "Create code", systemImage: "plus", busy: isBusy) {
                            create()
                        }
                        .frame(maxWidth: .infinity)
                    }
                    .padding(20)
                }
            }
        }
        .presentationDetents([.medium])
        .presentationDragIndicator(.hidden)
    }

    private func create() {
        isBusy = true
        errorMessage = nil
        Task {
            do {
                let invite = try await session.authorized { api, token in
                    try await api.createInvite(
                        note: note.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
                            ? nil
                            : note.trimmingCharacters(in: .whitespacesAndNewlines),
                        expiresInDays: Int(days.trimmingCharacters(in: .whitespaces)),
                        maxUses: Int(maxUses.trimmingCharacters(in: .whitespaces)),
                        token: token
                    )
                }
                isBusy = false
                onCreated(invite)
                dismiss()
            } catch {
                isBusy = false
                errorMessage = error.localizedDescription
            }
        }
    }
}

/// The year-in-review sheet: totals, monthly bars and the top songs, artists and
/// genres from the server's listening-log aggregation.
private struct RecapSheet: View {
    @EnvironmentObject private var session: Session
    @Environment(\.dismiss) private var dismiss

    @State private var year = Calendar.current.component(.year, from: Date())
    @State private var recap: YearRecap?
    @State private var isLoading = true
    @State private var errorMessage: String?

    private static let months = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"]

    var body: some View {
        ZStack {
            Theme.background.ignoresSafeArea()
            VStack(spacing: 0) {
                JestySheetHeader(title: String(year) + " wrapped", subtitle: "Year in review") {
                    dismiss()
                }
                ScrollView {
                    VStack(alignment: .leading, spacing: 18) {
                        HStack(spacing: 8) {
                            JestyPillButton(title: String(year - 1), kind: .secondary) {
                                year -= 1
                                Task { await load() }
                            }
                            if year < Calendar.current.component(.year, from: Date()) {
                                JestyPillButton(title: String(year + 1), kind: .secondary) {
                                    year += 1
                                    Task { await load() }
                                }
                            }
                        }
                        if let errorMessage {
                            Text(errorMessage)
                                .font(.footnote)
                                .foregroundStyle(Theme.accent)
                        }
                        if isLoading && recap == nil {
                            ProgressView()
                                .frame(maxWidth: .infinity)
                        } else if let recap {
                            stats(recap)
                            monthsChart(recap)
                            topSongs(recap)
                            topArtists(recap)
                            topGenres(recap)
                        }
                    }
                    .padding(16)
                }
            }
        }
        .presentationDragIndicator(.hidden)
        .task {
            await load()
        }
    }

    private func load() async {
        isLoading = true
        errorMessage = nil
        do {
            recap = try await session.authorized { api, token in
                try await api.recap(year: year, token: token)
            }
        } catch {
            errorMessage = error.localizedDescription
        }
        isLoading = false
    }

    private func stats(_ recap: YearRecap) -> some View {
        let hours = recap.listeningSeconds / 3600
        let minutes = (recap.listeningSeconds % 3600) / 60
        return HStack(spacing: 10) {
            statTile("\(recap.totalPlays)", "plays")
            statTile(hours > 0 ? "\(hours) h \(minutes) m" : "\(minutes) min", "listened")
            statTile("\(recap.uniqueSongs)", "songs")
            statTile("\(recap.uniqueArtists)", "artists")
        }
    }

    private func statTile(_ value: String, _ label: String) -> some View {
        VStack(spacing: 3) {
            Text(value)
                .font(.headline)
                .foregroundStyle(Theme.text)
                .lineLimit(1)
                .minimumScaleFactor(0.7)
            Text(label)
                .font(.caption2)
                .foregroundStyle(Theme.secondary)
        }
        .frame(maxWidth: .infinity)
        .padding(.vertical, 12)
        .background(Theme.surface)
        .clipShape(RoundedRectangle(cornerRadius: 12, style: .continuous))
    }

    private func monthsChart(_ recap: YearRecap) -> some View {
        let maxCount = max(1, recap.monthlyPlays.max() ?? 1)
        return JestySection("By month") {
            HStack(alignment: .bottom, spacing: 4) {
                ForEach(Array(recap.monthlyPlays.enumerated()), id: \.offset) { index, count in
                    VStack(spacing: 3) {
                        Spacer(minLength: 0)
                        RoundedRectangle(cornerRadius: 3)
                            .fill(count > 0 ? Theme.accent : Theme.line)
                            .frame(height: max(2, CGFloat(count) / CGFloat(maxCount) * 80))
                        Text(Self.months[index])
                            .font(.system(size: 8))
                            .foregroundStyle(Theme.muted)
                    }
                    .frame(maxWidth: .infinity)
                }
            }
            .frame(height: 110, alignment: .bottom)
        }
    }

    private func topSongs(_ recap: YearRecap) -> some View {
        JestySection("Top songs") {
            if recap.topSongs.isEmpty {
                // Keep the year literal: Text's localized interpolation would
                // group digits (2025 -> 2.025) in locales such as Romanian.
                Text(verbatim: "No plays in \(recap.year).")
                    .font(.caption)
                    .foregroundStyle(Theme.secondary)
            } else {
                VStack(alignment: .leading, spacing: 8) {
                    ForEach(Array(recap.topSongs.enumerated()), id: \.element.id) { index, item in
                        HStack(spacing: 10) {
                            Text(verbatim: "\(index + 1)")
                                .font(.caption.monospacedDigit())
                                .foregroundStyle(Theme.muted)
                                .frame(width: 16, alignment: .trailing)
                            VStack(alignment: .leading, spacing: 1) {
                                Text(item.song.title)
                                    .font(.subheadline.weight(.semibold))
                                    .foregroundStyle(Theme.text)
                                    .lineLimit(1)
                                Text(item.song.artist ?? "Unknown artist")
                                    .font(.caption)
                                    .foregroundStyle(Theme.secondary)
                                    .lineLimit(1)
                            }
                            Spacer(minLength: 6)
                            Text("\(item.playCount) plays")
                                .font(.caption)
                                .foregroundStyle(Theme.secondary)
                        }
                    }
                }
            }
        }
    }

    private func topArtists(_ recap: YearRecap) -> some View {
        JestySection("Top artists") {
            if recap.topArtists.isEmpty {
                Text("No artists yet.")
                    .font(.caption)
                    .foregroundStyle(Theme.secondary)
            } else {
                VStack(alignment: .leading, spacing: 8) {
                    ForEach(Array(recap.topArtists.enumerated()), id: \.element.id) { index, artist in
                        HStack(spacing: 10) {
                            Text(verbatim: "\(index + 1)")
                                .font(.caption.monospacedDigit())
                                .foregroundStyle(Theme.muted)
                                .frame(width: 16, alignment: .trailing)
                            Text(artist.name)
                                .font(.subheadline.weight(.semibold))
                                .foregroundStyle(Theme.text)
                                .lineLimit(1)
                            Spacer(minLength: 6)
                            Text("\(artist.playCount) plays")
                                .font(.caption)
                                .foregroundStyle(Theme.secondary)
                        }
                    }
                }
            }
        }
    }

    private func topGenres(_ recap: YearRecap) -> some View {
        JestySection("Top genres") {
            if recap.topGenres.isEmpty {
                Text("No genre tags on the songs played this year.")
                    .font(.caption)
                    .foregroundStyle(Theme.secondary)
            } else {
                VStack(alignment: .leading, spacing: 8) {
                    ForEach(recap.topGenres) { genre in
                        HStack {
                            Text(genre.name)
                                .font(.subheadline.weight(.semibold))
                                .foregroundStyle(Theme.text)
                            Spacer(minLength: 6)
                            Text("\(genre.playCount) plays")
                                .font(.caption)
                                .foregroundStyle(Theme.secondary)
                        }
                    }
                }
            }
        }
    }
}

/// Profile card for the taste allow-lists. It edits the same profile the
/// first-run onboarding writes, so restrictions can be changed later.
struct TasteSettingsSection: View {
    @EnvironmentObject private var session: Session
    @EnvironmentObject private var home: HomeStore

    @State private var profile: TasteProfile?
    @State private var loading = true
    @State private var editing = false
    @State private var busy = false
    @State private var errorMessage: String?
    @State private var notice: String?

    private var hasLibrary: Bool {
        guard let profile else { return false }
        return !profile.availableGenres.isEmpty
            || !profile.availableOrigins.isEmpty
            || !profile.availableArtists.isEmpty
    }

    private var summaryLines: [String] {
        guard let profile else { return [] }
        let genreLabels = Dictionary(uniqueKeysWithValues: profile.availableGenres.map { ($0.id, $0.label) })
        let originLabels = Dictionary(uniqueKeysWithValues: profile.availableOrigins.map { ($0.id, $0.label) })
        var lines: [String] = []
        if !profile.genres.isEmpty {
            lines.append("Genres: " + profile.genres.map { genreLabels[$0] ?? $0 }.joined(separator: ", "))
        }
        if !profile.origins.isEmpty {
            lines.append("Languages: " + profile.origins.map { originLabels[$0] ?? $0 }.joined(separator: ", "))
        }
        if !profile.artists.isEmpty {
            let shown = profile.artists.prefix(5).joined(separator: ", ")
            let extra = profile.artists.count > 5 ? " +\(profile.artists.count - 5)" : ""
            lines.append("Artists: \(shown)\(extra)")
        }
        return lines
    }

    var body: some View {
        JestySection("Your taste") {
            VStack(alignment: .leading, spacing: 10) {
                Text("Choose the genres, languages and artists you want in recommendations, smart playlists and Daily mixes. Leave it empty to hear everything on the server.")
                    .font(.caption)
                    .foregroundStyle(Theme.secondary)

                if let errorMessage {
                    Text(errorMessage).font(.caption).foregroundStyle(Theme.accent)
                }
                if let notice {
                    Text(notice).font(.caption).foregroundStyle(Theme.accent)
                }

                if loading && profile == nil {
                    HStack(spacing: 8) {
                        ProgressView().tint(Theme.accent)
                        Text("Loading your taste…").font(.caption).foregroundStyle(Theme.secondary)
                    }
                } else if profile != nil {
                    if !hasLibrary {
                        Text("Add some songs to the server first, then you can pick genres, languages and artists here.")
                            .font(.caption)
                            .foregroundStyle(Theme.secondary)
                    } else if summaryLines.isEmpty {
                        Text("Everything is welcome right now.")
                            .font(.subheadline)
                            .foregroundStyle(Theme.text)
                    } else {
                        Text(summaryLines.joined(separator: "\n"))
                            .font(.subheadline)
                            .foregroundStyle(Theme.text)
                    }
                    JestyPillButton(
                        title: "Edit taste",
                        systemImage: "slider.horizontal.3",
                        disabled: !hasLibrary || busy
                    ) {
                        errorMessage = nil
                        editing = true
                    }
                }
            }
        }
        .task { await load() }
        .sheet(isPresented: $editing) {
            if let profile {
                TastePickerView(
                    profile: profile,
                    onboarding: false,
                    busy: busy,
                    errorMessage: errorMessage,
                    onSave: { genres, origins, artists in
                        Task { await save(genres: genres, origins: origins, artists: artists) }
                    },
                    onClose: {
                        if !busy { editing = false }
                    }
                )
            }
        }
    }

    private func load() async {
        loading = true
        defer { loading = false }
        do {
            profile = try await session.authorized { api, token in
                try await api.tasteProfile(token: token)
            }
            errorMessage = nil
        } catch {
            if error is CancellationError { return }
            errorMessage = error.localizedDescription
        }
    }

    private func save(genres: [String], origins: [String], artists: [String]) async {
        guard !busy else { return }
        busy = true
        errorMessage = nil
        notice = nil
        do {
            let updated = try await session.authorized { api, token in
                try await api.updateTasteProfile(
                    genres: genres,
                    origins: origins,
                    artists: artists,
                    token: token
                )
            }
            profile = updated
            editing = false
            notice = "Your taste is updated. Recommendations follow it now."
            await home.refresh(session: session)
        } catch {
            errorMessage = error.localizedDescription
        }
        busy = false
    }
}

/// Shared genre/language/artist picker used by onboarding and the Profile card.
struct TastePickerView: View {
    let profile: TasteProfile
    let onboarding: Bool
    let busy: Bool
    let errorMessage: String?
    let onSave: ([String], [String], [String]) -> Void
    var onSkip: (() -> Void)? = nil
    var onClose: (() -> Void)? = nil

    @State private var step = 0
    @State private var genres: Set<String>
    @State private var origins: Set<String>
    @State private var artists: Set<String>
    @State private var artistQuery = ""

    private let stepLabels = ["Genres", "Languages & scenes", "Artists"]

    init(
        profile: TasteProfile,
        onboarding: Bool,
        busy: Bool,
        errorMessage: String?,
        onSave: @escaping ([String], [String], [String]) -> Void,
        onSkip: (() -> Void)? = nil,
        onClose: (() -> Void)? = nil
    ) {
        self.profile = profile
        self.onboarding = onboarding
        self.busy = busy
        self.errorMessage = errorMessage
        self.onSave = onSave
        self.onSkip = onSkip
        self.onClose = onClose
        _genres = State(initialValue: Set(profile.genres))
        _origins = State(initialValue: Set(profile.origins))
        _artists = State(initialValue: Set(profile.artists))
    }

    private var artistOptions: [TasteArtistFacet] {
        let query = artistQuery.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        let list = profile.availableArtists
        let filtered = query.isEmpty ? list : list.filter { $0.name.lowercased().contains(query) }
        return Array(filtered.prefix(120))
    }

    var body: some View {
        ZStack {
            Theme.background.ignoresSafeArea()
            VStack(spacing: 0) {
                HStack(alignment: .top, spacing: 10) {
                    VStack(alignment: .leading, spacing: 3) {
                        Text(onboarding ? "Pick what you want to hear" : "Your taste")
                            .font(.title3.weight(.bold))
                            .foregroundStyle(Theme.text)
                        Text("Choose genres, languages or artists you want in recommendations, smart playlists and Daily mixes. Leave a section empty to keep everything.")
                            .font(.caption)
                            .foregroundStyle(Theme.secondary)
                        Text("Step \(step + 1) of \(stepLabels.count) · \(stepLabels[step])")
                            .font(.caption.weight(.semibold))
                            .foregroundStyle(Theme.accent)
                    }
                    Spacer(minLength: 8)
                    if let onClose {
                        JestyIconButton(systemName: "xmark", help: "Close taste picker") {
                            if !busy { onClose() }
                        }
                    }
                }
                .padding(.horizontal, 16)
                .padding(.top, 12)
                .padding(.bottom, 10)

                Rectangle().fill(Theme.line).frame(height: 0.5)

                ScrollView {
                    VStack(alignment: .leading, spacing: 16) {
                        if step == 0 {
                            facetSection("Genres", facets: profile.availableGenres, selection: $genres, emptyNote: "No genre tags have been found in the library yet.")
                        } else if step == 1 {
                            facetSection("Languages & scenes", facets: profile.availableOrigins, selection: $origins, emptyNote: "No language or scene tags have been found yet.")
                        } else {
                            VStack(alignment: .leading, spacing: 8) {
                                Text("Artists").font(.caption.weight(.semibold)).foregroundStyle(Theme.secondary)
                                if profile.availableArtists.isEmpty {
                                    Text("Artists appear here once songs are indexed.")
                                        .font(.caption2)
                                        .foregroundStyle(Theme.muted)
                                } else {
                                    TextField("Search artists", text: $artistQuery)
                                        .textFieldStyle(.plain)
                                        .foregroundStyle(Theme.text)
                                        .padding(10)
                                        .background(RoundedRectangle(cornerRadius: 8, style: .continuous).fill(Theme.surface))
                                    if !artists.isEmpty {
                                        Text("\(artists.count) artist\(artists.count == 1 ? "" : "s") selected")
                                            .font(.caption2)
                                            .foregroundStyle(Theme.muted)
                                    }
                                    LazyVGrid(columns: [GridItem(.adaptive(minimum: 130), spacing: 8)], alignment: .leading, spacing: 8) {
                                        ForEach(artistOptions) { artist in
                                            facetChip(
                                                label: artist.name,
                                                count: artist.songCount,
                                                isOn: artists.contains(artist.name)
                                            ) {
                                                toggle(artist.name, in: $artists)
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                    .padding(.horizontal, 16)
                    .padding(.vertical, 14)
                }

                if let errorMessage, !errorMessage.isEmpty {
                    Text(errorMessage)
                        .font(.footnote)
                        .foregroundStyle(Theme.accent)
                        .padding(.horizontal, 16)
                        .padding(.bottom, 6)
                }

                Rectangle().fill(Theme.line).frame(height: 0.5)
                HStack(spacing: 10) {
                    if let onSkip {
                        JestyPillButton(
                            title: "Skip — show everything",
                            kind: .secondary,
                            busy: false,
                            disabled: busy
                        ) {
                            if !busy { onSkip() }
                        }
                    }
                    Spacer(minLength: 0)
                    if let onClose {
                        JestyPillButton(title: "Cancel", kind: .secondary, disabled: busy) {
                            if !busy { onClose() }
                        }
                    }
                    if step > 0 {
                        JestyPillButton(title: "Back", kind: .secondary, disabled: busy) {
                            if !busy { step -= 1 }
                        }
                    }
                    if step < stepLabels.count - 1 {
                        JestyPillButton(title: "Next", disabled: busy) {
                            if !busy { step += 1 }
                        }
                    } else {
                        JestyPillButton(
                            title: busy
                                ? "Saving…"
                                : (onboarding ? "Save and start listening" : "Save taste"),
                            disabled: busy
                        ) {
                            if !busy {
                                onSave(Array(genres), Array(origins), Array(artists))
                            }
                        }
                    }
                }
                .padding(.horizontal, 16)
                .padding(.vertical, 10)
            }
        }
    }

    @ViewBuilder
    private func facetSection(
        _ title: String,
        facets: [TasteFacet],
        selection: Binding<Set<String>>,
        emptyNote: String
    ) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            Text(title).font(.caption.weight(.semibold)).foregroundStyle(Theme.secondary)
            if facets.isEmpty {
                Text(emptyNote).font(.caption2).foregroundStyle(Theme.muted)
            } else {
                LazyVGrid(columns: [GridItem(.adaptive(minimum: 130), spacing: 8)], alignment: .leading, spacing: 8) {
                    ForEach(facets) { facet in
                        facetChip(
                            label: facet.label,
                            count: facet.songCount,
                            isOn: selection.wrappedValue.contains(facet.id)
                        ) {
                            toggle(facet.id, in: selection)
                        }
                    }
                }
            }
        }
    }

    private func facetChip(
        label: String,
        count: Int,
        isOn: Bool,
        action: @escaping () -> Void
    ) -> some View {
        Button(action: action) {
            HStack(spacing: 6) {
                Image(systemName: isOn ? "checkmark.circle.fill" : "circle")
                    .font(.system(size: 13, weight: .semibold))
                Text(label)
                    .font(.caption.weight(.semibold))
                    .lineLimit(1)
                Spacer(minLength: 2)
                Text("\(count)")
                    .font(.caption2)
                    .foregroundStyle(Theme.muted)
            }
            .foregroundStyle(isOn ? Theme.accent : Theme.text)
            .padding(.horizontal, 10)
            .frame(height: 34)
            .background(RoundedRectangle(cornerRadius: 10, style: .continuous).fill(Theme.surfaceElevated))
            .overlay(
                RoundedRectangle(cornerRadius: 10, style: .continuous)
                    .stroke(isOn ? Theme.accent.opacity(0.5) : Theme.line, lineWidth: 0.5)
            )
        }
        .buttonStyle(.plain)
    }

    private func toggle(_ value: String, in selection: Binding<Set<String>>) {
        var next = selection.wrappedValue
        if next.contains(value) {
            next.remove(value)
        } else {
            next.insert(value)
        }
        selection.wrappedValue = next
    }
}
