import SwiftUI

/// Pick one or more friends and send a card (song, artist, album or playlist) with
/// an optional note, mirroring the web share dialog.
struct SendToFriendSheet: View {
    let request: ShareRequest

    @EnvironmentObject private var session: Session
    @Environment(\.dismiss) private var dismiss

    @State private var query = ""
    @State private var results: [UserSearchResult] = []
    @State private var selected: [UserSearchResult] = []
    @State private var note = ""
    @State private var isSending = false
    @State private var sent = false
    @State private var errorMessage: String?
    @State private var playlistFileURL: URL?
    @State private var playlistFileError: String?

    private var noteText: String? {
        let trimmed = note.trimmingCharacters(in: .whitespacesAndNewlines)
        return trimmed.isEmpty ? nil : trimmed
    }

    var body: some View {
        VStack(spacing: 0) {
            JestySheetHeader(
                title: "Send to a friend",
                subtitle: "Everyone you pick gets a card."
            ) {
                dismiss()
            }

            ScrollView {
                VStack(alignment: .leading, spacing: 14) {
                    previewCard

                    if case .playlist(_, _, _) = request.content {
                        playlistFileRow
                    }

                    if !selected.isEmpty {
                        chosenChips
                    }

                    searchField

                    if !results.isEmpty {
                        resultsList
                    } else if query.trimmingCharacters(in: .whitespacesAndNewlines).count >= 2 {
                        Text("No account matches that name.")
                            .font(.caption)
                            .foregroundStyle(Theme.muted)
                    }

                    TextField("Add a note (optional)", text: $note, axis: .vertical)
                        .lineLimit(1...3)
                        .textFieldStyle(.plain)
                        .padding(.horizontal, 14)
                        .padding(.vertical, 10)
                        .background(
                            RoundedRectangle(cornerRadius: 12, style: .continuous)
                                .fill(Theme.surface)
                        )
                        .foregroundStyle(Theme.text)

                    if let errorMessage {
                        Text(errorMessage)
                            .font(.caption)
                            .foregroundStyle(Theme.accent)
                    }

                    Button {
                        Task { await send() }
                    } label: {
                        HStack {
                            Spacer()
                            if isSending {
                                ProgressView().tint(.white)
                            } else {
                                Text(sent ? "Sent!" : sendTitle)
                                    .font(.subheadline.weight(.semibold))
                            }
                            Spacer()
                        }
                        .padding(.vertical, 12)
                        .background(
                            Capsule().fill(canSend ? Theme.accent : Theme.surfaceElevated)
                        )
                        .foregroundStyle(canSend ? .white : Theme.muted)
                    }
                    .buttonStyle(.plain)
                    .disabled(!canSend)
                }
                .padding(20)
            }
        }
        .background(Theme.background.ignoresSafeArea())
        .presentationDetents([.large])
        .presentationDragIndicator(.hidden)
        .task(id: query) { await search() }
        .task { await preparePlaylistFile() }
    }

    /// A playlist can also travel as a file: the other server imports the songs
    /// it has and skips the rest.
    @ViewBuilder
    private var playlistFileRow: some View {
        if let playlistFileURL {
            ShareLink(item: playlistFileURL) {
                Label("Save playlist file", systemImage: "doc.badge.arrow.up")
                    .font(.caption.weight(.semibold))
                    .foregroundStyle(Theme.accent)
                    .frame(maxWidth: .infinity)
                    .padding(.vertical, 10)
                    .background(
                        RoundedRectangle(cornerRadius: 12, style: .continuous).fill(Theme.surface)
                    )
            }
            .buttonStyle(.plain)
        } else if let playlistFileError {
            Text(playlistFileError)
                .font(.caption)
                .foregroundStyle(Theme.accent)
        }
    }

    private func preparePlaylistFile() async {
        guard case .playlist(let id, _, _) = request.content, playlistFileURL == nil else {
            return
        }
        do {
            let details = try await session.authorized { api, token in
                try await api.playlist(id: id, token: token)
            }
            playlistFileURL = try PlaylistFiles.writeTemporaryFile(
                name: details.name,
                songs: details.songs
            )
        } catch {
            playlistFileError = "Could not prepare the playlist file. \(error.localizedDescription)"
        }
    }

    private var canSend: Bool {
        !selected.isEmpty && !isSending && !sent
    }

    private var sendTitle: String {
        selected.count > 1 ? "Send to \(selected.count)" : "Send"
    }

    private var previewCard: some View {
        HStack(spacing: 12) {
            cover
            VStack(alignment: .leading, spacing: 2) {
                Text(title)
                    .font(.subheadline.weight(.semibold))
                    .foregroundStyle(Theme.text)
                    .lineLimit(1)
                Text(subtitle)
                    .font(.caption)
                    .foregroundStyle(Theme.secondary)
                    .lineLimit(1)
            }
            Spacer(minLength: 0)
        }
        .padding(10)
        .background(
            RoundedRectangle(cornerRadius: 12, style: .continuous).fill(Theme.surface)
        )
    }

    @ViewBuilder
    private var cover: some View {
        if let albumCoverUrl, let url = URL(string: albumCoverUrl) {
            AsyncImage(url: url) { phase in
                if let image = phase.image {
                    image.resizable().scaledToFill()
                } else {
                    Color.clear
                }
            }
            .frame(width: 52, height: 52)
            .clipShape(RoundedRectangle(cornerRadius: 8, style: .continuous))
        } else if let coverSong {
            ArtworkView(songId: coverSong.id, size: 52)
        } else {
            RoundedRectangle(cornerRadius: 8, style: .continuous)
                .fill(Theme.surfaceElevated)
                .frame(width: 52, height: 52)
                .overlay {
                    Image(systemName: "music.note")
                        .foregroundStyle(Theme.muted)
                }
        }
    }

    private var searchField: some View {
        HStack(spacing: 8) {
            Image(systemName: "magnifyingglass")
                .foregroundStyle(Theme.secondary)
            TextField("Search a friend by username", text: $query)
                .textFieldStyle(.plain)
                .autocapitalization(.none)
                .foregroundStyle(Theme.text)
        }
        .padding(.horizontal, 14)
        .padding(.vertical, 10)
        .background(
            RoundedRectangle(cornerRadius: 999, style: .continuous).fill(Theme.surface)
        )
    }

    private var chosenChips: some View {
        ScrollView(.horizontal, showsIndicators: false) {
            HStack(spacing: 8) {
                ForEach(selected) { person in
                    HStack(spacing: 6) {
                        AvatarView(
                            userId: person.userId,
                            hasAvatar: person.hasAvatar,
                            size: 22
                        )
                        Text(person.username)
                            .font(.caption.weight(.semibold))
                            .foregroundStyle(Theme.text)
                        Button {
                            selected.removeAll { $0.userId == person.userId }
                        } label: {
                            Image(systemName: "xmark.circle.fill")
                                .font(.system(size: 13))
                                .foregroundStyle(Theme.muted)
                        }
                        .buttonStyle(.plain)
                        .accessibilityLabel("Remove \(person.username)")
                    }
                    .padding(.horizontal, 8)
                    .padding(.vertical, 5)
                    .background(Capsule().fill(Theme.surface))
                }
            }
        }
    }

    private var resultsList: some View {
        VStack(spacing: 0) {
            ForEach(availableResults) { person in
                Button {
                    add(person)
                } label: {
                    HStack(spacing: 10) {
                        AvatarView(
                            userId: person.userId,
                            hasAvatar: person.hasAvatar,
                            size: 32,
                            isOnline: person.isOnline
                        )
                        VStack(alignment: .leading, spacing: 1) {
                            Text(person.username)
                                .font(.subheadline.weight(.semibold))
                                .foregroundStyle(Theme.text)
                            Text(person.isOnline ? "Online" : "Offline")
                                .font(.caption)
                                .foregroundStyle(Theme.secondary)
                        }
                        Spacer(minLength: 0)
                        Image(systemName: "plus.circle")
                            .foregroundStyle(Theme.accent)
                    }
                    .padding(.vertical, 8)
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
            }
        }
    }

    private var availableResults: [UserSearchResult] {
        results.filter { row in !selected.contains { $0.userId == row.userId } }
    }

    private var title: String {
        switch request.content {
        case .song(let song): return song.title
        case .artist(let name): return name
        case .album(let name, _, _, _, _): return name
        case .playlist(_, let name, _): return name
        }
    }

    private var subtitle: String {
        switch request.content {
        case .song(let song): return song.artist ?? "Song"
        case .artist: return "Artist"
        case .album(_, let artist, _, _, _): return artist ?? "Album"
        case .playlist: return "Playlist"
        }
    }

    private var coverSong: Song? {
        switch request.content {
        case .song(let song): return song
        case .album(_, _, let cover, _, _): return cover
        case .playlist(_, _, let cover): return cover
        case .artist: return nil
        }
    }

    private var albumCoverUrl: String? {
        if case .album(_, _, _, let url, _) = request.content {
            return url
        }
        return nil
    }

    private func add(_ person: UserSearchResult) {
        guard !selected.contains(where: { $0.userId == person.userId }) else { return }
        selected.append(person)
    }

    private func search() async {
        let term = query.trimmingCharacters(in: .whitespacesAndNewlines)
        guard term.count >= 2 else {
            results = []
            return
        }
        try? await Task.sleep(for: .milliseconds(250))
        guard !Task.isCancelled else { return }
        do {
            let rows = try await session.authorized { api, token in
                try await api.searchUsers(query: term, token: token)
            }
            let me = session.tokens?.userId
            results = rows.filter { $0.userId != me }
            errorMessage = nil
        } catch {
            errorMessage = error.localizedDescription
        }
    }

    private func send() async {
        guard !selected.isEmpty, !isSending else { return }
        isSending = true
        var failed: [UserSearchResult] = []
        for person in selected {
            do {
                _ = try await session.authorized { api, token in
                    try await api.sendMessage(payload(for: person), token: token)
                }
            } catch {
                failed.append(person)
            }
        }
        if failed.isEmpty {
            sent = true
            errorMessage = nil
            try? await Task.sleep(for: .milliseconds(700))
            dismiss()
        } else {
            selected = failed
            errorMessage = "Could not send to \(failed.map(\.username).joined(separator: ", "))."
        }
        isSending = false
    }

    private func payload(for person: UserSearchResult) -> SendMessagePayload {
        switch request.content {
        case .song(let song):
            return SendMessagePayload(
                recipientUserId: person.userId,
                kind: "song",
                songId: song.id,
                text: noteText
            )
        case .artist(let name):
            return SendMessagePayload(
                recipientUserId: person.userId,
                kind: "artist",
                artist: name,
                text: noteText
            )
        case .album(let name, let artist, let cover, let coverUrl, let deezerUrl):
            return SendMessagePayload(
                recipientUserId: person.userId,
                kind: "album",
                songId: cover?.id,
                album: name,
                albumArtist: artist,
                albumCoverUrl: coverUrl,
                albumUrl: deezerUrl,
                text: noteText
            )
        case .playlist(let id, _, _):
            return SendMessagePayload(
                recipientUserId: person.userId,
                kind: "playlist",
                playlistId: id,
                text: noteText
            )
        }
    }
}
