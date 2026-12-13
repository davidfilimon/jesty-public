import SwiftUI
import UIKit

struct PlayerBar: View {
    @EnvironmentObject private var player: PlayerModel
    @EnvironmentObject private var session: Session
    @EnvironmentObject private var library: LibraryStore
    @EnvironmentObject private var party: PartyStore
    @ObservedObject var clock: PlaybackClock
    let onOpen: () -> Void

    private var progress: Double {
        guard clock.duration > 0 else {
            return 0
        }
        return min(1, max(0, clock.position / clock.duration))
    }

    var body: some View {
        VStack(spacing: 0) {
            GeometryReader { proxy in
                ZStack(alignment: .leading) {
                    Rectangle().fill(Theme.line)
                    Rectangle()
                        .fill(Theme.accent)
                        .frame(width: proxy.size.width * progress)
                }
            }
            .frame(height: 2)

            HStack(spacing: 12) {
                if let song = player.currentSong {
                    Button(action: onOpen) {
                        HStack(spacing: 12) {
                            if player.isRadio {
                                RadioPlayerArtwork(image: player.radioArtwork, size: 44)
                            } else {
                                ArtworkView(songId: song.id, size: 44)
                            }
                            VStack(alignment: .leading, spacing: 2) {
                                Text(song.title)
                                    .font(.subheadline.weight(.semibold))
                                    .foregroundStyle(Theme.text)
                                    .lineLimit(1)
                                Text(song.artist ?? "Unknown artist")
                                    .font(.caption)
                                    .foregroundStyle(Theme.secondary)
                                    .lineLimit(1)
                            }
                        }
                        .contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)

                    Spacer(minLength: 8)

                    Button {
                        player.toggleShuffle()
                    } label: {
                        Image(systemName: "shuffle")
                            .font(.system(size: 15, weight: .semibold))
                            .foregroundStyle(player.canShuffle && player.isShuffleEnabled ? Theme.accent : Theme.secondary)
                            .frame(width: 32, height: 40)
                    }
                    .buttonStyle(.plain)
                    .disabled(!player.canShuffle)
                    .opacity(player.canShuffle ? 1 : 0.4)
                    .accessibilityLabel(party.isFollowing
                        ? "The host sets the shuffle"
                        : player.isShuffleEnabled ? "Shuffle on" : "Shuffle off")

                    Button {
                        player.previous()
                    } label: {
                        Image(systemName: "backward.fill")
                            .font(.system(size: 16))
                            .foregroundStyle(Theme.text)
                            .frame(width: 32, height: 40)
                    }
                    .buttonStyle(.plain)
                    .accessibilityLabel("Previous song")

                    Button {
                        player.togglePlayPause()
                    } label: {
                        Image(systemName: player.isPlaying ? "pause.fill" : "play.fill")
                            .font(.system(size: 20))
                            .foregroundStyle(Theme.text)
                            .frame(width: 38, height: 40)
                    }
                    .buttonStyle(.plain)

                    Button {
                        player.next()
                    } label: {
                        Image(systemName: "forward.fill")
                            .font(.system(size: 16))
                            .foregroundStyle(Theme.text)
                            .frame(width: 32, height: 40)
                    }
                    .buttonStyle(.plain)
                    .accessibilityLabel("Next song")

                    // Mirrors shuffle on the left so play stays in the middle.
                    if !player.isRadio {
                        Button {
                            Task { await library.toggleLike(song, session: session) }
                        } label: {
                            Image(systemName: library.isLiked(song) ? "heart.fill" : "heart")
                                .font(.system(size: 15, weight: .semibold))
                                .foregroundStyle(library.isLiked(song) ? Theme.accent : Theme.secondary)
                                .frame(width: 32, height: 40)
                        }
                        .buttonStyle(.plain)
                        .accessibilityLabel(library.isLiked(song) ? "Remove from liked" : "Like")
                    }
                }
            }
            .padding(.horizontal, 14)
            .padding(.vertical, 6)
        }
        .background(Theme.surface)
        .overlay(alignment: .top) {
            Rectangle()
                .fill(Theme.line)
                .frame(height: 0.5)
        }
    }
}

private struct RadioPlayerArtwork: View {
    let image: UIImage?
    let size: CGFloat

    var body: some View {
        ZStack {
            RoundedRectangle(cornerRadius: size * 0.14, style: .continuous)
                .fill(Theme.surfaceElevated)
            if let image {
                Image(uiImage: image)
                    .resizable()
                    .scaledToFill()
            } else {
                Image(systemName: "dot.radiowaves.left.and.right")
                    .font(.system(size: size * 0.32))
                    .foregroundStyle(Theme.muted)
            }
        }
        .frame(width: size, height: size)
        .clipShape(RoundedRectangle(cornerRadius: size * 0.14, style: .continuous))
    }
}
