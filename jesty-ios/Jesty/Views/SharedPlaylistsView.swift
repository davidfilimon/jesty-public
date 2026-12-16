import SwiftUI

/// The playlists a synced server offers, shown after the listener's own and
/// smart playlists.
struct SharedPlaylistsSection: View {
    @ObservedObject var store: SharedPlaylistsStore
    let onSelect: (SharedPlaylistInfo) -> Void

    var body: some View {
        if !store.visiblePlaylists.isEmpty {
            VStack(alignment: .leading, spacing: 4) {
                HStack(spacing: 8) {
                    Text("From your synced server")
                        .font(.subheadline.weight(.semibold))
                        .foregroundStyle(Theme.text)
                    if store.pendingCount > 0 {
                        Text("\(store.pendingCount)")
                            .font(.caption2.weight(.bold))
                            .foregroundStyle(.white)
                            .padding(.horizontal, 6)
                            .padding(.vertical, 2)
                            .background(Theme.accent, in: Capsule())
                    }
                    Spacer()
                }

                ForEach(store.visiblePlaylists) { item in
                    Button {
                        onSelect(item)
                    } label: {
                        row(item)
                    }
                    .buttonStyle(.plain)

                    Rectangle()
                        .fill(Theme.line)
                        .frame(height: 0.5)
                }
            }
            .padding(.vertical, 10)
        }
    }

    private func row(_ item: SharedPlaylistInfo) -> some View {
        HStack(spacing: 12) {
            Image(systemName: "music.note.list")
                .font(.system(size: 18, weight: .semibold))
                .foregroundStyle(Theme.accent)
                .frame(width: 40, height: 40)
                .background(
                    Theme.surfaceElevated,
                    in: RoundedRectangle(cornerRadius: 10, style: .continuous)
                )

            VStack(alignment: .leading, spacing: 2) {
                Text(item.name)
                    .font(.subheadline.weight(.semibold))
                    .foregroundStyle(Theme.text)
                    .lineLimit(1)
                Text("\(item.peerName) · \(item.availableSongCount) of \(item.songCount) songs")
                    .font(.caption)
                    .foregroundStyle(Theme.secondary)
                    .lineLimit(1)
            }

            Spacer(minLength: 8)

            if item.imported {
                Text("Added")
                    .font(.caption2.weight(.semibold))
                    .foregroundStyle(Theme.accent)
            }

            Image(systemName: "chevron.right")
                .font(.caption.weight(.semibold))
                .foregroundStyle(Theme.muted)
        }
        .padding(.vertical, 6)
        .contentShape(Rectangle())
    }
}

/// Opens one shared playlist so the listener can look inside before deciding.
struct SharedPlaylistSheet: View {
    @EnvironmentObject private var session: Session
    @EnvironmentObject private var library: LibraryStore
    @Environment(\.dismiss) private var dismiss

    @ObservedObject var store: SharedPlaylistsStore
    let info: SharedPlaylistInfo
    let onAdded: (PlaylistSummary) -> Void

    @State private var busy = false

    private var details: SharedPlaylistDetails? {
        store.details[info.id]
    }

    private var imported: Bool {
        details?.imported ?? info.imported
    }

    private var dismissed: Bool {
        details?.dismissed ?? info.dismissed
    }

    var body: some View {
        ZStack {
            Theme.background.ignoresSafeArea()

            VStack(spacing: 0) {
                JestySheetHeader(title: info.name) {
                    dismiss()
                }

                VStack(alignment: .leading, spacing: 12) {
                    Text("\(info.peerName) · \(details?.availableSongCount ?? info.availableSongCount) of \(info.songCount) songs copied")
                        .font(.caption)
                        .foregroundStyle(Theme.secondary)

                    actions

                    if let error = store.errorMessage {
                        Text(error)
                            .font(.footnote)
                            .foregroundStyle(.red)
                    }

                    Rectangle()
                        .fill(Theme.line)
                        .frame(height: 0.5)

                    tracks
                }
                .padding(.horizontal, 16)
                .padding(.top, 8)
            }
        }
        .presentationDetents([.large])
        .presentationDragIndicator(.hidden)
        .task {
            await store.loadDetails(info.id, session: session)
        }
    }

    @ViewBuilder
    private var actions: some View {
        if imported {
            Label("Already in your playlists", systemImage: "checkmark.circle.fill")
                .font(.footnote.weight(.semibold))
                .foregroundStyle(Theme.accent)
        } else {
            VStack(spacing: 10) {
                JestyPillButton(
                    title: "Add to my library",
                    systemImage: "plus",
                    busy: busy,
                    disabled: (details?.availableSongCount ?? info.availableSongCount) == 0,
                    expands: true
                ) {
                    Task { await add() }
                }

                if dismissed {
                    JestyPillButton(
                        title: "Restore to list",
                        systemImage: "arrow.uturn.backward",
                        kind: .secondary,
                        expands: true
                    ) {
                        Task { await store.restore(info.id, session: session) }
                    }
                } else {
                    JestyPillButton(
                        title: "Not for me",
                        systemImage: "hand.thumbsdown",
                        kind: .secondary,
                        expands: true
                    ) {
                        Task { await store.dismiss(info.id, session: session) }
                    }
                }
            }
        }
    }

    @ViewBuilder
    private var tracks: some View {
        if details == nil {
            ProgressView()
                .tint(Theme.accent)
                .frame(maxWidth: .infinity)
                .padding(.top, 24)
        } else {
            ScrollView {
                LazyVStack(spacing: 0) {
                    ForEach(Array((details?.songs ?? []).enumerated()), id: \.element.id) { index, track in
                        HStack(spacing: 10) {
                            Text("\(index + 1)")
                                .font(.caption.monospacedDigit())
                                .foregroundStyle(Theme.muted)
                                .frame(width: 24, alignment: .trailing)

                            VStack(alignment: .leading, spacing: 1) {
                                Text(track.title)
                                    .font(.subheadline)
                                    .foregroundStyle(Theme.text)
                                    .lineLimit(1)
                                Text(subtitle(track))
                                    .font(.caption)
                                    .foregroundStyle(Theme.secondary)
                                    .lineLimit(1)
                            }

                            Spacer(minLength: 8)

                            if let duration = track.durationSeconds {
                                Text(format(duration))
                                    .font(.caption.monospacedDigit())
                                    .foregroundStyle(Theme.muted)
                            }
                        }
                        .opacity(track.available ? 1 : 0.5)
                        .padding(.vertical, 6)
                    }
                }
            }
        }
    }

    private func add() async {
        guard !busy else { return }
        busy = true
        let summary = await store.add(info.id, session: session)
        if let summary {
            await library.refresh(session: session)
            onAdded(summary)
            dismiss()
        }
        busy = false
    }

    private func subtitle(_ track: SharedPlaylistTrack) -> String {
        var parts: [String] = [track.artist ?? "Unknown artist"]
        if let album = track.album, !album.isEmpty {
            parts.append(album)
        }
        if !track.available {
            parts.append("not copied")
        }
        return parts.joined(separator: " · ")
    }

    private func format(_ seconds: Int) -> String {
        let total = max(0, seconds)
        return "\(total / 60):\(String(format: "%02d", total % 60))"
    }
}
