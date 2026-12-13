import SwiftUI

/// A direct "more like this song" list. The server ranks the whole library by
/// how close each track's measured sound is to the seed, so a familiar song and
/// one the listener has never played compete the same way. Tapping a row plays
/// the list as its own queue.
struct SimilarSongsView: View {
    let seed: Song

    @EnvironmentObject private var similar: SimilarStore
    @EnvironmentObject private var session: Session
    @EnvironmentObject private var player: PlayerModel
    @EnvironmentObject private var library: LibraryStore
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        NavigationStack {
            ScrollView {
                VStack(alignment: .leading, spacing: 18) {
                    header
                    content
                }
                .padding(20)
            }
            .background(Theme.background.ignoresSafeArea())
            .navigationTitle("Similar songs")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("Close") { dismiss() }
                }
            }
        }
        .preferredColorScheme(.dark)
    }

    private var header: some View {
        VStack(alignment: .leading, spacing: 6) {
            Text("Similar to \(seed.title)")
                .font(.title3.weight(.bold))
                .foregroundStyle(Theme.text)
            Text(seed.artist ?? "Unknown artist")
                .font(.subheadline)
                .foregroundStyle(Theme.secondary)
            Text("Tracks whose sound is closest to this one, whether you know them or not.")
                .font(.footnote)
                .foregroundStyle(Theme.muted)
        }
    }

    @ViewBuilder
    private var content: some View {
        if similar.loading {
            HStack(spacing: 10) {
                ProgressView()
                Text("Finding similar songs…")
                    .font(.subheadline)
                    .foregroundStyle(Theme.secondary)
            }
            .frame(maxWidth: .infinity, alignment: .leading)
        } else if similar.results.isEmpty {
            Text(
                similar.errorMessage
                    ?? "No similar songs yet. Analyze the audio so sound matching has data to work with."
            )
            .font(.footnote)
            .foregroundStyle(Theme.secondary)
        } else {
            Button {
                if let first = similar.results.first {
                    play(first.song)
                }
            } label: {
                Label("Play all", systemImage: "play.fill")
                    .frame(maxWidth: .infinity)
            }
            .buttonStyle(.borderedProminent)
            .tint(Theme.accent)

            VStack(spacing: 0) {
                ForEach(similar.results) { item in
                    row(item)
                        .contentShape(Rectangle())
                        .onTapGesture {
                            play(item.song)
                        }
                        .accessibilityAddTraits(.isButton)
                        .songSwipeActions(item.song)
                        .contextMenu {
                            SongContextMenuContent(
                                song: item.song,
                                queue: similar.results.map(\.song),
                                session: session,
                                library: library,
                                player: player
                            )
                        }

                    if item.id != similar.results.last?.id {
                        Divider().overlay(Theme.line)
                    }
                }
            }
        }
    }

    private func row(_ item: Recommendation) -> some View {
        HStack(spacing: 12) {
            ArtworkView(songId: item.song.id, size: 48)
            VStack(alignment: .leading, spacing: 2) {
                Text(item.song.title)
                    .font(.subheadline.weight(.semibold))
                    .foregroundStyle(
                        player.currentSong?.id == item.song.id ? Theme.accent : Theme.text
                    )
                    .lineLimit(1)
                Text(item.song.artist ?? "Unknown artist")
                    .font(.caption)
                    .foregroundStyle(Theme.secondary)
                    .lineLimit(1)
                Text(item.reason)
                    .font(.caption2)
                    .foregroundStyle(Theme.muted)
                    .lineLimit(1)
            }
            Spacer(minLength: 8)
            if let seconds = item.song.durationSeconds {
                Text(durationText(Double(seconds)))
                    .font(.caption.monospacedDigit())
                    .foregroundStyle(Theme.muted)
            }
        }
        .padding(.vertical, 8)
        .contentShape(Rectangle())
    }

    private func play(_ song: Song) {
        Task {
            await player.play(song, in: similar.results.map(\.song), session: session)
        }
    }
}
