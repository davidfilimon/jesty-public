import SwiftUI

/// A sheet that opens when an album card is tapped: cover, the recommendation
/// reason, Play/Shuffle and the full track list. The same shape as the profile
/// and queue sheets, so it feels like opening something rather than a new screen.
struct AlbumDetailView: View {
    let album: AlbumRecommendation

    @EnvironmentObject private var session: Session
    @EnvironmentObject private var player: PlayerModel
    @EnvironmentObject private var library: LibraryStore
    @EnvironmentObject private var share: ShareCoordinator
    @Environment(\.dismiss) private var dismiss
    @State private var artistTarget: ArtistTarget?
    @State private var pendingDelete: Song?
    @State private var deletedSongIds: Set<UUID> = []

    private var isAdmin: Bool {
        session.tokens?.role == "admin"
    }

    private var songs: [Song] {
        album.songs.filter { !deletedSongIds.contains($0.id) }
    }

    var body: some View {
        VStack(spacing: 0) {
            JestySheetHeader(
                title: album.album,
                subtitle: album.artist,
                onSubtitleTap: {
                    guard let artist = album.artist, !artist.isEmpty else { return }
                    artistTarget = ArtistTarget(
                        name: ArtistMatching.primary(artist)
                    )
                }
            ) {
                dismiss()
            }

            ScrollView {
                VStack(spacing: 16) {
                    ArtworkView(songId: album.coverSongId, size: 180)
                        .shadow(color: .black.opacity(0.35), radius: 20, y: 10)

                    VStack(spacing: 4) {
                        Text("\(songs.count) \(songs.count == 1 ? "song" : "songs")")
                            .font(.caption.weight(.semibold))
                            .foregroundStyle(Theme.secondary)
                        if !album.reason.isEmpty {
                            Text(album.reason)
                                .font(.caption2)
                                .foregroundStyle(Theme.muted)
                                .multilineTextAlignment(.center)
                        }
                    }

                    HStack(spacing: 10) {
                        JestyPillButton(title: "Play", systemImage: "play.fill") {
                            if let first = songs.first {
                                start(first)
                            }
                        }
                        JestyPillButton(
                            title: "Shuffle",
                            systemImage: "shuffle",
                            kind: .secondary
                        ) {
                            shuffle()
                        }
                        JestyPillButton(
                            title: "Share",
                            systemImage: "square.and.arrow.up",
                            kind: .secondary
                        ) {
                            share.share(.album(
                                name: album.album,
                                artist: album.artist,
                                cover: songs.first,
                                coverUrl: nil,
                                deezerUrl: nil
                            ))
                        }
                    }

                    VStack(spacing: 0) {
                        ForEach(Array(songs.enumerated()), id: \.element.id) { index, song in
                            HStack(spacing: 12) {
                                Text("\(index + 1)")
                                    .font(.caption.monospacedDigit())
                                    .foregroundStyle(Theme.muted)
                                    .frame(width: 20, alignment: .trailing)
                                ArtworkView(songId: song.id, size: 44)
                                VStack(alignment: .leading, spacing: 1) {
                                    Text(song.title)
                                        .font(.subheadline.weight(.semibold))
                                        .foregroundStyle(
                                            player.currentSong?.id == song.id
                                                ? Theme.accent
                                                : Theme.text
                                        )
                                        .lineLimit(1)
                                    Text(song.artist ?? album.artist ?? "Unknown artist")
                                        .font(.caption)
                                        .foregroundStyle(Theme.secondary)
                                        .lineLimit(1)
                                }
                                Spacer(minLength: 4)
                                if let seconds = song.durationSeconds {
                                    Text(durationText(Double(seconds)))
                                        .font(.caption2.monospacedDigit())
                                        .foregroundStyle(Theme.muted)
                                }
                            }
                            .padding(.vertical, 7)
                            .contentShape(Rectangle())
                            .onTapGesture {
                                start(song)
                            }
                            .accessibilityAddTraits(.isButton)
                            .songSwipeActions(song)
                            .contextMenu {
                                SongContextMenuContent(
                                    song: song,
                                    queue: songs,
                                    session: session,
                                    library: library,
                                    player: player,
                                    onDelete: isAdmin ? { pendingDelete = song } : nil
                                )
                            }

                            if index < songs.count - 1 {
                                Rectangle()
                                    .fill(Theme.line)
                                    .frame(height: 0.5)
                                    .padding(.leading, 76)
                            }
                        }
                    }
                }
                .padding(.horizontal, 16)
                .padding(.top, 4)
                .padding(.bottom, 24)
            }
        }
        .background(Theme.background.ignoresSafeArea())
        .presentationDetents([.medium, .large])
        .presentationDragIndicator(.hidden)
        .sheet(item: $artistTarget) { target in
            ArtistView(artist: target.name)
                .environmentObject(session)
                .environmentObject(player)
                .environmentObject(library)
        }
        .alert(
            "Delete \(pendingDelete?.title ?? "song")?",
            isPresented: Binding(
                get: { pendingDelete != nil },
                set: { if !$0 { pendingDelete = nil } }
            )
        ) {
            Button("Delete", role: .destructive) {
                guard let song = pendingDelete else { return }
                pendingDelete = nil
                Task {
                    if await library.deleteSong(song, session: session) {
                        deletedSongIds.insert(song.id)
                        if player.currentSong?.id == song.id {
                            player.stop()
                        }
                        if album.songs.allSatisfy({ deletedSongIds.contains($0.id) }) {
                            dismiss()
                        }
                    }
                }
            }
            Button("Cancel", role: .cancel) {
                pendingDelete = nil
            }
        } message: {
            Text("This permanently deletes the song from the server. This cannot be undone.")
        }
    }

    private func start(_ song: Song) {
        Task {
            await player.play(song, in: songs, session: session)
            dismiss()
        }
    }

    private func shuffle() {
        Task {
            await player.shufflePlay(songs, session: session)
            dismiss()
        }
    }
}
