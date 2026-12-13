import SwiftUI

struct PlaylistsView: View {
    @EnvironmentObject private var session: Session
    @EnvironmentObject private var library: LibraryStore
    @EnvironmentObject private var offline: OfflineStore

    @State private var showCreate = false
    @State private var pendingDelete: PlaylistSummary?
    @StateObject private var shared = SharedPlaylistsStore()
    @State private var selectedShared: SharedPlaylistInfo?
    @State private var path: [PlaylistSummary] = []

    /// While offline, a playlist downloaded after the last library sync still
    /// needs to appear in the list.
    private var visiblePlaylists: [PlaylistSummary] {
        guard library.isOffline else {
            return library.playlists
        }
        let downloaded = offline.playlists.map(\.summary)
        let downloadedIds = Set(downloaded.map(\.id))
        return downloaded + library.playlists.filter { !downloadedIds.contains($0.id) }
    }

    var body: some View {
        NavigationStack(path: $path) {
            VStack(spacing: 0) {
                JestyPageHeader(
                    title: "Playlists",
                    subtitle: "\(visiblePlaylists.count) \(visiblePlaylists.count == 1 ? "playlist" : "playlists")"
                ) {
                    JestyIconButton(systemName: "plus", help: "New playlist") {
                        showCreate = true
                    }
                    JestyPartyButton()
                    JestyProfileButton()
                }

                content

                if library.isOffline {
                    Text("Offline — downloaded playlists still play. Reconnect to refresh the list.")
                        .font(.caption)
                        .foregroundStyle(Theme.secondary)
                        .multilineTextAlignment(.center)
                        .padding(.horizontal, 16)
                        .padding(.bottom, 8)
                }
            }
            .background(Theme.background.ignoresSafeArea())
            .toolbar(.hidden, for: .navigationBar)
            .navigationDestination(for: PlaylistSummary.self) { playlist in
                PlaylistDetailView(playlist: playlist)
            }
            .sheet(isPresented: $showCreate) {
                CreatePlaylistSheet()
                    .environmentObject(session)
                    .environmentObject(library)
            }
            .sheet(item: $selectedShared) { info in
                SharedPlaylistSheet(store: shared, info: info) { summary in
                    path.append(summary)
                }
                .environmentObject(session)
                .environmentObject(library)
            }
            .task {
                await shared.load(session: session)
            }
            .alert(
                "Delete \(pendingDelete?.name ?? "playlist")?",
                isPresented: Binding(
                    get: { pendingDelete != nil },
                    set: { if !$0 { pendingDelete = nil } }
                )
            ) {
                Button("Delete", role: .destructive) {
                    guard let playlist = pendingDelete else {
                        return
                    }
                    pendingDelete = nil
                    Task {
                        if await library.deletePlaylist(playlist, session: session) {
                            offline.removePlaylist(playlist.id)
                        }
                    }
                }
                Button("Cancel", role: .cancel) {
                    pendingDelete = nil
                }
            } message: {
                Text("This also removes its downloaded copy from this phone, if there is one.")
            }
        }
    }

    @ViewBuilder
    private var content: some View {
        ScrollView {
            LazyVStack(alignment: .leading, spacing: 0) {
                SharedPlaylistsSection(store: shared) { info in
                    if info.imported,
                       let localId = info.localPlaylistId,
                       let summary = visiblePlaylists.first(where: { $0.id == localId }) {
                        path.append(summary)
                    } else {
                        selectedShared = info
                    }
                }

                if visiblePlaylists.isEmpty {
                    EmptyStateView(
                        icon: "music.note.list",
                        title: "No playlists yet",
                        message: "Tap + to create a playlist, then add songs from your library."
                    )
                    .frame(maxWidth: .infinity)
                    .padding(.top, 40)
                } else {
                    ForEach(visiblePlaylists) { playlist in
                        NavigationLink(value: playlist) {
                            PlaylistRow(
                                playlist: playlist,
                                isDownloaded: offline.isDownloaded(playlist.id)
                            )
                        }
                        .buttonStyle(.plain)
                        .contextMenu {
                            if playlist.isOwner != false {
                                Button(role: .destructive) {
                                    pendingDelete = playlist
                                } label: {
                                    Label("Delete playlist", systemImage: "trash")
                                }
                            }
                        }

                        Rectangle()
                            .fill(Theme.line)
                            .frame(height: 0.5)
                            .padding(.leading, 72)
                    }
                }
            }
            .padding(.horizontal, 16)
        }
        .refreshable {
            await library.refresh(session: session)
            await shared.load(session: session)
        }
    }
}

struct PlaylistRow: View {
    let playlist: PlaylistSummary
    var isDownloaded = false

    var body: some View {
        HStack(spacing: 12) {
            PlaylistArtworkView(
                playlistId: playlist.id,
                hasCover: playlist.hasCover,
                size: 56,
                version: Int(playlist.updatedAt.timeIntervalSince1970)
            )
            VStack(alignment: .leading, spacing: 2) {
                Text(playlist.name)
                    .font(.subheadline.weight(.semibold))
                    .foregroundStyle(Theme.text)
                    .lineLimit(1)
                if playlist.isShared == true {
                    Text("Shared by \(playlist.ownerUsername ?? "another user")")
                        .font(.caption)
                        .foregroundStyle(Theme.accent)
                        .lineLimit(1)
                } else {
                    Text("\(playlist.songCount) \(playlist.songCount == 1 ? "song" : "songs")")
                        .font(.caption)
                        .foregroundStyle(Theme.secondary)
                }
            }
            Spacer(minLength: 8)
            if isDownloaded {
                Image(systemName: "arrow.down.circle.fill")
                    .font(.caption.weight(.semibold))
                    .foregroundStyle(Theme.accent)
                    .accessibilityLabel("Available offline")
            }
            Image(systemName: "chevron.right")
                .font(.caption.weight(.semibold))
                .foregroundStyle(Theme.muted)
        }
        .padding(.vertical, 8)
        .contentShape(Rectangle())
    }
}

private struct CreatePlaylistSheet: View {
    @EnvironmentObject private var session: Session
    @EnvironmentObject private var library: LibraryStore
    @Environment(\.dismiss) private var dismiss

    @State private var name = ""
    @State private var isBusy = false

    var body: some View {
        ZStack {
            Theme.background.ignoresSafeArea()

            VStack(spacing: 0) {
                JestySheetHeader(title: "New playlist") {
                    dismiss()
                }

                VStack(alignment: .leading, spacing: 16) {
                    JestyField(label: "Name", placeholder: "Late night drive", text: $name)

                    if let error = library.actionError {
                        Text(error)
                            .font(.footnote)
                            .foregroundStyle(.red)
                    }

                    JestyPillButton(
                        title: "Create playlist",
                        systemImage: "plus",
                        busy: isBusy,
                        disabled: name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
                    ) {
                        isBusy = true
                        Task {
                            let created = await library.createPlaylist(named: name, session: session)
                            isBusy = false
                            if created {
                                dismiss()
                            }
                        }
                    }
                    .frame(maxWidth: .infinity)

                    Spacer()
                }
                .padding(20)
            }
        }
        .presentationDetents([.medium])
        .presentationDragIndicator(.hidden)
        .onAppear {
            library.actionError = nil
        }
    }
}
