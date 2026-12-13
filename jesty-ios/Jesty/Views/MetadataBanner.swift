import SwiftUI

/// Slim bar under the header that follows the server's metadata lookup on every
/// tab, mirroring the web client.
struct MetadataBanner: View {
    @EnvironmentObject private var metadata: MetadataStore
    @State private var showMatches = false

    private var running: Bool { metadata.isRunning || metadata.analysisRunning }
    private var showingAnalysis: Bool { metadata.analysisRunning }

    private var title: String {
        if showingAnalysis { return "Analyzing audio" }
        return running ? "Updating library metadata" : "Library metadata updated"
    }

    private var detail: String? {
        if showingAnalysis {
            guard let status = metadata.analysis, status.total > 0 else {
                return "Reading the library…"
            }
            return "\(status.processed) of \(status.total) songs · tempo, energy and mood"
        }
        if running {
            guard let status = metadata.status, status.total > 0 else {
                return "Reading the library…"
            }
            return "\(status.processed) of \(status.total) songs · genres, albums, covers and titles"
        }
        return metadata.notice
    }

    private var progress: (done: Double, total: Double)? {
        if showingAnalysis, let status = metadata.analysis, status.total > 0 {
            return (Double(status.processed), Double(status.total))
        }
        if let status = metadata.status, status.running, status.total > 0 {
            return (Double(status.processed), Double(status.total))
        }
        return nil
    }

    var body: some View {
        VStack(spacing: 0) {
            HStack(spacing: 10) {
                if running {
                    ProgressView()
                        .controlSize(.small)
                        .tint(Theme.accent)
                } else {
                    Image(systemName: "checkmark.circle.fill")
                        .font(.system(size: 14))
                        .foregroundStyle(Theme.accent)
                }

                VStack(alignment: .leading, spacing: 1) {
                    Text(title)
                        .font(.footnote.weight(.semibold))
                        .foregroundStyle(Theme.text)
                    if let detail {
                        Text(detail)
                            .font(.caption2)
                            .foregroundStyle(Theme.secondary)
                            .lineLimit(1)
                    }
                }

                Spacer(minLength: 8)

                if !running, !metadata.matches.isEmpty {
                    Button("What was found") {
                        showMatches = true
                    }
                    .font(.caption.weight(.semibold))
                    .foregroundStyle(Theme.accent)
                }

                Button {
                    metadata.dismiss()
                } label: {
                    Image(systemName: "xmark")
                        .font(.system(size: 11, weight: .bold))
                        .foregroundStyle(Theme.secondary)
                        .frame(width: 28, height: 28)
                }
                .accessibilityLabel(running ? "Hide update status" : "Dismiss update status")
            }
            .padding(.horizontal, 16)
            .padding(.vertical, 8)

            if let progress {
                ProgressView(value: progress.done, total: progress.total)
                    .tint(Theme.accent)
                    .padding(.bottom, 6)
                    .padding(.horizontal, 16)
            }
        }
        .background(Theme.surfaceElevated)
        .overlay(alignment: .bottom) {
            Rectangle()
                .fill(Theme.line)
                .frame(height: 0.5)
        }
        .sheet(isPresented: $showMatches) {
            MetadataMatchesView(matches: metadata.matches)
        }
    }
}

/// What the last lookup changed, one row per matched song.
struct MetadataMatchesView: View {
    let matches: [GenreMatch]
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        ZStack {
            Theme.background.ignoresSafeArea()

            VStack(spacing: 0) {
                JestySheetHeader(
                    title: "What the lookup found",
                    subtitle: "\(matches.count) song\(matches.count == 1 ? "" : "s") changed"
                ) {
                    dismiss()
                }

                ScrollView {
                    VStack(alignment: .leading, spacing: 0) {
                        ForEach(matches) { match in
                            row(match)
                            Rectangle()
                                .fill(Theme.line)
                                .frame(height: 0.5)
                        }
                    }
                    .padding(.horizontal, 20)
                    .padding(.bottom, 24)
                }
            }
        }
        .preferredColorScheme(.dark)
        .tint(Theme.accent)
    }

    private func row(_ match: GenreMatch) -> some View {
        VStack(alignment: .leading, spacing: 5) {
            Text(match.title)
                .font(.subheadline.weight(.semibold))
                .foregroundStyle(Theme.text)
                .lineLimit(2)

            if let artist = match.artist, !artist.isEmpty {
                Text(artist)
                    .font(.caption)
                    .foregroundStyle(Theme.secondary)
                    .lineLimit(1)
            }

            HStack(spacing: 6) {
                if let album = match.album {
                    badge(album)
                }
                if let genre = match.genre {
                    badge(genre)
                }
                if match.cover {
                    badge("Cover", accent: true)
                }
                if match.moved == true {
                    badge("Moved")
                }
                if match.album == nil && match.genre == nil && !match.cover && match.moved != true {
                    badge("Title fixed")
                }
            }

            if let previous = match.previousTitle, previous != match.title {
                Text("was “\(previous)”")
                    .font(.caption2)
                    .foregroundStyle(Theme.muted)
                    .lineLimit(2)
            }
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .padding(.vertical, 11)
    }

    private func badge(_ text: String, accent: Bool = false) -> some View {
        Text(text)
            .font(.caption2.weight(.semibold))
            .foregroundStyle(accent ? Theme.accent : Theme.secondary)
            .padding(.horizontal, 9)
            .padding(.vertical, 3)
            .background(
                Capsule().fill(
                    accent
                        ? Theme.accent.opacity(0.16)
                        : Theme.surfaceElevated
                )
            )
            .lineLimit(1)
    }
}
