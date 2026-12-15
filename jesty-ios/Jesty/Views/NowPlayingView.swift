import SwiftUI

struct NowPlayingView: View {
    @EnvironmentObject private var player: PlayerModel
    @EnvironmentObject private var session: Session
    @EnvironmentObject private var library: LibraryStore
    @EnvironmentObject private var party: PartyStore
    @Environment(\.dismiss) private var dismiss
    @State private var showLyricsSheet = false
    @State private var artistTarget: ArtistTarget?

    var body: some View {
        ZStack {
            Theme.background.ignoresSafeArea()

            VStack(spacing: 0) {
                header

                if let song = player.currentSong {
                    GeometryReader { proxy in
                        ScrollView(showsIndicators: false) {
                            VStack(spacing: 18) {
                                Spacer(minLength: 0)

                                Group {
                                    if player.isRadio {
                                        RadioNowPlayingArtwork(
                                            image: player.radioArtwork,
                                            maxWidth: proxy.size.width - 48,
                                            maxHeight: proxy.size.height * 0.46
                                        )
                                    } else {
                                        NowPlayingArtwork(
                                            songId: song.id,
                                            maxWidth: proxy.size.width - 48,
                                            maxHeight: proxy.size.height * 0.46
                                        )
                                    }
                                }
                                .shadow(color: .black.opacity(0.35), radius: 24, y: 12)

                                meta(for: song)

                                if !player.isRadio, party.isFollowing != true {
                                    UpNextTunerRow()
                                }

                                if player.isRadio {
                                    liveBadge
                                } else {
                                    PlaybackTimeline(clock: player.clock) { seconds in
                                        player.seek(to: seconds)
                                    }
                                }

                                controls

                                if let error = player.errorMessage {
                                    Text(error)
                                        .font(.footnote)
                                        .foregroundStyle(Theme.accent)
                                        .multilineTextAlignment(.center)
                                }

                                Spacer(minLength: 10)

                                if !player.isRadio {
                                    // The queue sits below the fold: the first screen
                                    // stays clean and scrolling down reveals it.
                                    QueueSection()
                                        .padding(.top, 6)
                                }
                            }
                            .frame(minHeight: proxy.size.height)
                            .padding(.horizontal, 24)
                            .padding(.bottom, 8)
                        }
                    }
                } else {
                    Spacer()
                    Text("Nothing is playing right now.")
                        .font(.subheadline)
                        .foregroundStyle(Theme.secondary)
                    Spacer()
                }
            }
            .sheet(item: $artistTarget) { target in
                ArtistView(artist: target.name)
                    .environmentObject(session)
                    .environmentObject(player)
                    .environmentObject(library)
            }
        }
        .presentationDragIndicator(.hidden)
        .presentationDetents([.fraction(0.78)])
        .sheet(isPresented: $showLyricsSheet) {
            if let song = player.currentSong {
                LyricsSheet(song: song, clock: player.clock)
                    .environmentObject(session)
            }
        }
        .onChange(of: player.currentSong?.id) { _, _ in
            showLyricsSheet = false
        }
    }

    private var header: some View {
        HStack {
            Button {
                dismiss()
            } label: {
                Image(systemName: "chevron.down")
                    .font(.system(size: 15, weight: .bold))
                    .foregroundStyle(Theme.text)
                    .frame(width: 36, height: 36)
                    .background(Circle().fill(Theme.surface))
            }
            .buttonStyle(.plain)
            .accessibilityLabel("Close now playing")

            Spacer()

            if let song = player.currentSong, !player.isRadio {
                Button {
                    Task { await library.toggleLike(song, session: session) }
                } label: {
                    Image(systemName: library.isLiked(song) ? "heart.fill" : "heart")
                        .font(.system(size: 15, weight: .bold))
                        .foregroundStyle(library.isLiked(song) ? Theme.accent : Theme.text)
                        .frame(width: 36, height: 36)
                        .background(Circle().fill(Theme.surface))
                }
                .buttonStyle(.plain)
                .accessibilityLabel(library.isLiked(song) ? "Remove from liked" : "Like")
            }
        }
        .padding(.horizontal, 20)
        .padding(.top, 20)
        .padding(.bottom, 2)
    }

    private func meta(for song: Song) -> some View {
        VStack(spacing: 3) {
            Text(song.title)
                .font(.title3.weight(.bold))
                .foregroundStyle(Theme.text)
                .multilineTextAlignment(.center)
                .lineLimit(2)
            if let artist = song.artist, !artist.isEmpty {
                Button {
                    artistTarget = ArtistTarget(
                        name: ArtistMatching.primary(artist)
                    )
                } label: {
                    HStack(spacing: 3) {
                        Text(artist)
                            .lineLimit(1)
                        Image(systemName: "chevron.right")
                            .font(.system(size: 9, weight: .bold))
                    }
                    .font(.subheadline)
                    .foregroundStyle(Theme.secondary)
                }
                .buttonStyle(.plain)
                .accessibilityHint("Open artist")
            } else {
                Text("Unknown artist")
                    .font(.subheadline)
                    .foregroundStyle(Theme.secondary)
            }
            if let album = song.album, !album.isEmpty {
                Text(album)
                    .font(.caption)
                    .foregroundStyle(Theme.muted)
                    .lineLimit(1)
            }
        }
        .frame(maxWidth: .infinity)
    }

    private var liveBadge: some View {
        HStack(spacing: 7) {
            Circle()
                .fill(Theme.accent)
                .frame(width: 8, height: 8)
            Text("LIVE")
                .font(.caption.weight(.bold))
                .tracking(1)
        }
        .foregroundStyle(Theme.secondary)
        .frame(maxWidth: .infinity)
    }

    private var controls: some View {
        Group {
            if player.isRadio {
                Button {
                    player.togglePlayPause()
                } label: {
                    Image(systemName: player.isPlaying ? "pause.circle.fill" : "play.circle.fill")
                        .font(.system(size: 64))
                        .foregroundStyle(Theme.text)
                }
                .buttonStyle(.plain)
            } else {
                HStack(spacing: 18) {
                    Button {
                        player.toggleShuffle()
                    } label: {
                        Image(systemName: "shuffle")
                            .font(.system(size: 17, weight: .semibold))
                            .foregroundStyle(player.canShuffle && player.isShuffleEnabled ? Theme.accent : Theme.secondary)
                            .frame(width: 40, height: 44)
                    }
                    .disabled(!player.canShuffle)
                    .opacity(player.canShuffle ? 1 : 0.4)
                    .accessibilityLabel(party.isFollowing
                        ? "The host sets the shuffle"
                        : player.isShuffleEnabled ? "Shuffle on" : "Shuffle off")

                    Button {
                        player.previous()
                    } label: {
                        Image(systemName: "backward.fill")
                            .font(.system(size: 22))
                            .frame(width: 44, height: 44)
                    }

                    Button {
                        player.togglePlayPause()
                    } label: {
                        Image(systemName: player.isPlaying ? "pause.circle.fill" : "play.circle.fill")
                            .font(.system(size: 64))
                            .foregroundStyle(Theme.text)
                    }

                    Button {
                        player.next()
                    } label: {
                        Image(systemName: "forward.fill")
                            .font(.system(size: 22))
                            .frame(width: 44, height: 44)
                    }

                    Button {
                        showLyricsSheet = true
                    } label: {
                        Image(systemName: "text.quote")
                            .font(.system(size: 17, weight: .semibold))
                            .foregroundStyle(Theme.secondary)
                            .frame(width: 40, height: 44)
                    }
                    .accessibilityLabel("Show lyrics")
                }
                .foregroundStyle(Theme.text)
                .buttonStyle(.plain)
            }
        }
    }
}

/// The queue lives inside the Now Playing scroll, under the Queue button, so it
/// reads like the lyrics used to and never covers the player.
private struct QueueSection: View {
    @EnvironmentObject private var player: PlayerModel
    @EnvironmentObject private var party: PartyStore

    /// One row: a 42pt artwork plus symmetric vertical insets. The rows get an
    /// explicit height and the List loses its own row spacing and content
    /// margins, so the height given to the nested List is exact. Relying on the
    /// List's default row metrics left the bottom rows clipped by a few points on
    /// iOS versions that pad list rows differently.
    private let artworkSize: CGFloat = 42
    private let rowVerticalInset: CGFloat = 8
    private var rowHeight: CGFloat { artworkSize + rowVerticalInset * 2 }

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack {
                Text("Queue")
                    .font(.headline)
                    .foregroundStyle(Theme.text)
                Spacer(minLength: 8)
                if !player.queue.isEmpty {
                    Text("\(player.queueIndex + 1) of \(player.queue.count)")
                        .font(.caption)
                        .foregroundStyle(Theme.muted)
                }
            }

            // Up Next tuner: reshapes the radio tail from the playing track.
            if !player.isRadio, player.currentSong != nil, party.isFollowing != true {
                UpNextTunerRow()
            }

            if player.queue.isEmpty {
                Text("The queue is empty. Play a song to fill it up.")
                    .font(.footnote)
                    .foregroundStyle(Theme.muted)
                    .frame(maxWidth: .infinity, alignment: .center)
                    .padding(.vertical, 12)
            } else {
                List {
                    ForEach(Array(player.queue.enumerated()), id: \.element.id) { index, entry in
                        let song = entry.song
                        Button {
                            Task { await player.playQueueIndex(index) }
                        } label: {
                            HStack(spacing: 12) {
                                ArtworkView(songId: song.id, size: artworkSize)
                                VStack(alignment: .leading, spacing: 1) {
                                    Text(song.title)
                                        .font(.subheadline.weight(.semibold))
                                        .foregroundStyle(index == player.queueIndex ? Theme.accent : Theme.text)
                                        .lineLimit(1)
                                    Text(song.artist ?? "Unknown artist")
                                        .font(.caption)
                                        .foregroundStyle(Theme.secondary)
                                        .lineLimit(1)
                                }
                                Spacer(minLength: 4)
                                if index == player.queueIndex {
                                    Image(systemName: "speaker.wave.2.fill")
                                        .font(.system(size: 12))
                                        .foregroundStyle(Theme.accent)
                                }
                            }
                            .frame(height: artworkSize)
                            .contentShape(Rectangle())
                        }
                        .buttonStyle(.plain)
                        .contextMenu {
                            // The playing track stays put; only what follows can be
                            // swapped or dropped, and a guest's queue is the host's.
                            if index != player.queueIndex, party.isFollowing != true {
                                Button {
                                    Task { await player.replaceInQueue(index) }
                                } label: {
                                    Label(
                                        "Replace with another",
                                        systemImage: "arrow.triangle.2.circlepath"
                                    )
                                }
                                Button(role: .destructive) {
                                    player.removeFromQueue(index)
                                } label: {
                                    Label("Remove from queue", systemImage: "minus.circle")
                                }
                            }
                        }
                        .listRowBackground(Theme.background)
                        .listRowSeparatorTint(Theme.line)
                        .listRowInsets(EdgeInsets(
                            top: rowVerticalInset,
                            leading: 0,
                            bottom: rowVerticalInset,
                            trailing: 0
                        ))
                    }
                    .onMove { offsets, destination in
                        guard let source = offsets.first else {
                            return
                        }
                        player.moveQueueItem(from: source, to: destination)
                    }
                }
                .listStyle(.plain)
                .listRowSpacing(0)
                .scrollContentBackground(.hidden)
                .scrollDisabled(true)
                .contentMargins(0, for: .scrollContent)
                // A nested list needs its own height to show every row inside the
                // outer scroll; every row is exactly artworkSize + 2 * rowVerticalInset.
                .frame(height: CGFloat(player.queue.count) * rowHeight)
                .environment(\.defaultMinListRowHeight, 0)
                // Guests reorder through a party command; the host applies it
                // and publishes the new queue, so the shared order stays single-writer.
                .environment(\.editMode, .constant(.active))
            }
        }
        .frame(maxWidth: .infinity, alignment: .leading)
    }
}

/// Lyrics open over the player as a sheet, the way the queue used to.
private struct LyricsSheet: View {
    let song: Song
    @ObservedObject var clock: PlaybackClock
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        ZStack {
            Theme.background.ignoresSafeArea()

            VStack(spacing: 0) {
                JestySheetHeader(
                    title: "Lyrics",
                    subtitle: song.artist.map { "\(song.title) · \($0)" } ?? song.title
                ) {
                    dismiss()
                }

                ScrollView {
                    LyricsSection(song: song, clock: clock, showsTitle: false)
                        .padding(.horizontal, 20)
                        .padding(.top, 4)
                        .padding(.bottom, 24)
                }
            }
        }
        .presentationDetents([.fraction(0.6), .large])
        .presentationDragIndicator(.hidden)
    }
}

private struct NowPlayingArtwork: View {
    let songId: UUID
    let maxWidth: CGFloat
    let maxHeight: CGFloat

    @EnvironmentObject private var session: Session
    @State private var image: UIImage?

    /// Always a square, like the lock screen artwork. Non-square covers are
    /// centre-cropped instead of letterboxed.
    private var side: CGFloat {
        max(160, min(maxWidth, maxHeight))
    }

    var body: some View {
        ZStack {
            RoundedRectangle(cornerRadius: 18, style: .continuous)
                .fill(Theme.surfaceElevated)
            if let image {
                Image(uiImage: image)
                    .resizable()
                    .scaledToFill()
                    .frame(width: side, height: side)
            } else {
                Image(systemName: "music.note")
                    .font(.system(size: 42))
                    .foregroundStyle(Theme.muted)
            }
        }
        .frame(width: side, height: side)
        .clipShape(RoundedRectangle(cornerRadius: 18, style: .continuous))
        .task(id: songId) {
            // Show the cached thumbnail immediately, then swap to the sharp
            // 1000×1000 square crop that the lock screen also uses.
            if let cached = ArtworkStore.shared.cachedSong(songId) {
                image = cached
            }
            let prepared = await ArtworkStore.shared.nowPlayingImage(for: songId, session: session)
            guard !Task.isCancelled else {
                return
            }
            if let prepared {
                image = prepared
            }
        }
    }
}

private struct PlaybackTimeline: View {
    @ObservedObject var clock: PlaybackClock
    var disabled = false
    let onSeek: (Double) -> Void

    @State private var scrubPosition: Double = 0
    @State private var isScrubbing = false

    var body: some View {
        VStack(spacing: 2) {
            Slider(
                value: $scrubPosition,
                in: 0...max(clock.duration, 1),
                onEditingChanged: { editing in
                    isScrubbing = editing
                    if !editing {
                        onSeek(scrubPosition)
                    }
                }
            )
            .tint(Theme.accent)
            .disabled(disabled)
            .opacity(disabled ? 0.5 : 1)

            HStack {
                Text(durationText(scrubPosition))
                Spacer()
                Text(durationText(clock.duration))
            }
            .font(.caption2.monospacedDigit())
            .foregroundStyle(Theme.muted)
        }
        .onAppear {
            scrubPosition = clock.position
        }
        .onChange(of: clock.position) { _, newValue in
            if !isScrubbing {
                scrubPosition = newValue
            }
        }
    }
}

private struct RadioNowPlayingArtwork: View {
    let image: UIImage?
    let maxWidth: CGFloat
    let maxHeight: CGFloat

    private var side: CGFloat {
        max(160, min(maxWidth, maxHeight))
    }

    var body: some View {
        ZStack {
            RoundedRectangle(cornerRadius: 18, style: .continuous)
                .fill(Theme.surfaceElevated)
            if let image {
                Image(uiImage: image)
                    .resizable()
                    .scaledToFill()
                    .frame(width: side, height: side)
            } else {
                Image(systemName: "dot.radiowaves.left.and.right")
                    .font(.system(size: 52))
                    .foregroundStyle(Theme.muted)
            }
        }
        .frame(width: side, height: side)
        .clipShape(RoundedRectangle(cornerRadius: 18, style: .continuous))
    }
}

/// The Up Next tuner chips, shared by the now playing screen and its queue
/// sheet. Every chip reshapes the same queue; they stay on one line, and a
/// narrow phone scrolls the row sideways instead of wrapping.
private struct UpNextTunerRow: View {
    @EnvironmentObject private var player: PlayerModel

    var body: some View {
        ScrollView(.horizontal, showsIndicators: false) {
            HStack(spacing: 6) {
                ForEach(UpNextTuner.allCases) { tuner in
                    Button {
                        Task { await player.tuneUpNext(tuner) }
                    } label: {
                        chip(tuner.title, active: player.upNextTuner == tuner)
                    }
                    .buttonStyle(.plain)
                    .accessibilityAddTraits(
                        player.upNextTuner == tuner ? .isSelected : []
                    )
                }
            }
            .padding(.horizontal, 1)
        }
    }

    private func chip(_ title: String, active: Bool) -> some View {
        Text(title)
            .font(.caption.weight(.semibold))
            .lineLimit(1)
            .padding(.horizontal, 10)
            .padding(.vertical, 6)
            .background(
                Capsule().fill(active ? Theme.accent.opacity(0.18) : Theme.surface)
            )
            .overlay(
                Capsule().stroke(active ? Theme.accent : Theme.line, lineWidth: 1)
            )
            .foregroundStyle(active ? Theme.accent : Theme.secondary)
    }
}


