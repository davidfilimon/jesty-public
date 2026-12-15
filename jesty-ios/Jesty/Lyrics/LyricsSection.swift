import SwiftUI

struct LyricsSection: View {
    let song: Song
    @ObservedObject var clock: PlaybackClock
    /// Off when the enclosing sheet already shows a "Lyrics" heading.
    var showsTitle = true

    @EnvironmentObject private var session: Session
    @State private var lyrics: SongLyrics?
    @State private var lines: [LyricLine] = []
    @State private var isLoading = true

    private var activeIndex: Int {
        guard !lines.isEmpty else {
            return -1
        }
        var result = -1
        for (index, line) in lines.enumerated() {
            if line.time <= clock.position + 0.2 {
                result = index
            } else {
                break
            }
        }
        return result
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            if showsTitle {
                Text("Lyrics")
                    .font(.headline)
                    .foregroundStyle(Theme.text)
            }
            content
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .task(id: song.id) {
            await load()
        }
    }

    @ViewBuilder
    private var content: some View {
        if isLoading {
            ProgressView()
                .tint(Theme.accent)
        } else if lyrics?.instrumental == true {
            Text("Instrumental track")
                .font(.footnote)
                .foregroundStyle(Theme.muted)
        } else if lines.isEmpty, let plain = lyrics?.plainLyrics, !plain.isEmpty {
            Text(plain)
                .font(.footnote)
                .foregroundStyle(Theme.secondary)
                .lineSpacing(4)
        } else if lines.isEmpty {
            Text("No lyrics available for this song yet.")
                .font(.footnote)
                .foregroundStyle(Theme.muted)
        } else {
            syncedLines
        }
    }

    private var syncedLines: some View {
        ScrollViewReader { proxy in
            ScrollView {
                VStack(alignment: .leading, spacing: 7) {
                    ForEach(Array(lines.enumerated()), id: \.offset) { index, line in
                        Text(line.text.isEmpty ? " " : line.text)
                            .font(.subheadline.weight(.semibold))
                            .foregroundStyle(index == activeIndex ? Theme.text : Theme.muted)
                            .frame(maxWidth: .infinity, alignment: .leading)
                            .id(index)
                    }
                }
                .padding(.vertical, 4)
            }
            .frame(maxHeight: 240)
            .onChange(of: activeIndex) { _, newValue in
                guard newValue >= 0 else {
                    return
                }
                withAnimation(.easeInOut(duration: 0.25)) {
                    proxy.scrollTo(newValue, anchor: .center)
                }
            }
        }
    }

    private func load() async {
        isLoading = true
        do {
            let fetched = try await session.authorized { api, token in
                try await api.lyrics(songId: song.id, token: token)
            }
            lyrics = fetched
            lines = fetched?.syncedLyrics.map(LyricsParser.parse) ?? []
        } catch {
            lyrics = nil
            lines = []
        }
        isLoading = false
    }
}
