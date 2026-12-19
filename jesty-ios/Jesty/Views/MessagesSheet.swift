import SwiftUI
import UIKit

/// The list of conversations, opened from the Friends screen. Tapping a row opens
/// the conversation with that person.
struct MessagesSheet: View {
    @EnvironmentObject private var session: Session
    @EnvironmentObject private var messages: MessagesStore
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        NavigationStack {
            VStack(spacing: 0) {
                JestySheetHeader(title: "Messages", subtitle: "Chat with your friends") {
                    dismiss()
                }
                content
            }
            .background(Theme.background.ignoresSafeArea())
            .toolbar(.hidden, for: .navigationBar)
            .task { await messages.load(session: session) }
        }
    }

    @ViewBuilder
    private var content: some View {
        if messages.threads.isEmpty {
            if messages.isLoading {
                ProgressView()
                    .tint(Theme.accent)
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else if let error = messages.errorMessage {
                EmptyStateView(
                    icon: "wifi.exclamationmark",
                    title: "Could not load messages",
                    message: error
                )
                .frame(maxHeight: .infinity)
            } else {
                EmptyStateView(
                    icon: "bubble.left.and.bubble.right",
                    title: "No messages yet",
                    message: "Send a card from the web or desktop app, or open a friend to say hello."
                )
                .frame(maxHeight: .infinity)
            }
        } else {
            ScrollView {
                LazyVStack(spacing: 0) {
                    ForEach(messages.threads) { thread in
                        NavigationLink {
                            ConversationView(person: thread.person)
                        } label: {
                            ThreadRow(thread: thread)
                        }
                        .buttonStyle(.plain)

                        Rectangle()
                            .fill(Theme.line)
                            .frame(height: 0.5)
                            .padding(.leading, 70)
                    }
                }
                .padding(.horizontal, 16)
                .padding(.vertical, 4)
            }
            .refreshable { await messages.load(session: session) }
        }
    }
}

/// One conversation in a sheet, used both from the messages list and as a quick
/// chat opened straight from a friend.
struct ConversationView: View {
    let person: MessagePerson

    @EnvironmentObject private var session: Session
    @EnvironmentObject private var player: PlayerModel
    @EnvironmentObject private var library: LibraryStore
    @EnvironmentObject private var messages: MessagesStore
    @Environment(\.dismiss) private var dismiss

    @State private var chatMessages: [ChatMessage] = []
    @State private var composer = ""
    @State private var isLoading = true
    @State private var isSending = false
    @State private var errorMessage: String?

    private var currentUserId: UUID? { session.tokens?.userId }
    private var canSend: Bool {
        !composer.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
    }

    var body: some View {
        VStack(spacing: 0) {
            JestySheetHeader(
                title: person.username,
                subtitle: person.isOnline ? "Online" : "Offline"
            ) {
                dismiss()
            }

            ScrollViewReader { proxy in
                ScrollView {
                    LazyVStack(spacing: 10) {
                        if isLoading && chatMessages.isEmpty {
                            ProgressView()
                                .tint(Theme.accent)
                                .padding(.top, 30)
                        } else if chatMessages.isEmpty {
                            Text("Say hello, or send a song card.")
                                .font(.footnote)
                                .foregroundStyle(Theme.secondary)
                                .padding(.top, 30)
                        }
                        ForEach(chatMessages) { message in
                            MessageBubble(message: message, currentUserId: currentUserId)
                                .id(message.id)
                        }
                        Color.clear.frame(height: 1).id("bottom")
                    }
                    .padding(.horizontal, 16)
                    .padding(.vertical, 12)
                }
                .onChange(of: chatMessages.count) { _, _ in
                    withAnimation { proxy.scrollTo("bottom", anchor: .bottom) }
                }
            }

            if let errorMessage {
                Text(errorMessage)
                    .font(.caption)
                    .foregroundStyle(Theme.accent)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .padding(.horizontal, 16)
                    .padding(.bottom, 4)
            }

            composerBar
        }
        .background(Theme.background.ignoresSafeArea())
        .toolbar(.hidden, for: .navigationBar)
        .task { await load() }
        .task {
            while !Task.isCancelled {
                try? await Task.sleep(for: .seconds(10))
                guard !Task.isCancelled else { return }
                if UIApplication.shared.applicationState != .background {
                    await load(silent: true)
                }
            }
        }
    }

    private var composerBar: some View {
        HStack(spacing: 10) {
            TextField("Message \(person.username)", text: $composer, axis: .vertical)
                .lineLimit(1...4)
                .textFieldStyle(.plain)
                .padding(.horizontal, 14)
                .padding(.vertical, 9)
                .background(
                    RoundedRectangle(cornerRadius: 18, style: .continuous)
                        .fill(Theme.surface)
                )
                .foregroundStyle(Theme.text)
            Button {
                Task { await send() }
            } label: {
                Image(systemName: "arrow.up.circle.fill")
                    .font(.system(size: 30))
                    .foregroundStyle(canSend ? Theme.accent : Theme.muted)
            }
            .buttonStyle(.plain)
            .disabled(!canSend || isSending)
            .accessibilityLabel("Send")
        }
        .padding(.horizontal, 16)
        .padding(.vertical, 10)
        .background(Theme.background)
        .overlay(alignment: .top) {
            Rectangle().fill(Theme.line).frame(height: 0.5)
        }
    }

    private func load(silent: Bool = false) async {
        if !silent {
            isLoading = true
        }
        do {
            let rows = try await session.authorized { api, token in
                try await api.conversation(withUserId: person.userId, token: token)
            }
            chatMessages = rows
            errorMessage = nil
            if let currentUserId,
               rows.contains(where: { $0.recipient.userId == currentUserId && !$0.isRead }) {
                try? await session.authorized { api, token in
                    try await api.markMessagesRead(withUserId: person.userId, token: token)
                }
                await messages.load(session: session)
            }
        } catch {
            if chatMessages.isEmpty {
                errorMessage = error.localizedDescription
            }
        }
        isLoading = false
    }

    private func send() async {
        let text = composer.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !text.isEmpty, !isSending else { return }
        isSending = true
        do {
            let payload = SendMessagePayload(
                recipientUserId: person.userId,
                kind: "text",
                text: text
            )
            let message = try await session.authorized { api, token in
                try await api.sendMessage(payload, token: token)
            }
            chatMessages.append(message)
            composer = ""
            await messages.load(session: session)
        } catch {
            errorMessage = error.localizedDescription
        }
        isSending = false
    }
}

private struct ThreadRow: View {
    let thread: MessageThread

    var body: some View {
        HStack(spacing: 12) {
            AvatarView(
                userId: thread.person.userId,
                hasAvatar: thread.person.hasAvatar,
                size: 46,
                isOnline: thread.person.isOnline
            )

            VStack(alignment: .leading, spacing: 3) {
                Text(thread.person.username)
                    .font(.subheadline.weight(.semibold))
                    .foregroundStyle(Theme.text)
                    .lineLimit(1)
                Text(preview)
                    .font(.caption)
                    .foregroundStyle(Theme.secondary)
                    .lineLimit(1)
            }

            Spacer(minLength: 8)

            VStack(alignment: .trailing, spacing: 4) {
                Text(thread.updatedAt.formatted(date: .omitted, time: .shortened))
                    .font(.caption2)
                    .foregroundStyle(Theme.muted)
                if thread.unreadCount > 0 {
                    Text("\(thread.unreadCount)")
                        .font(.caption2.weight(.bold))
                        .foregroundStyle(.white)
                        .padding(.horizontal, 6)
                        .padding(.vertical, 1)
                        .background(Capsule().fill(Theme.accent))
                }
            }
        }
        .padding(.vertical, 9)
        .contentShape(Rectangle())
    }

    private var preview: String {
        guard let message = thread.lastMessage else {
            return "No messages yet"
        }
        switch message.kind {
        case "song": return "🎵 \(message.song?.title ?? "A song")"
        case "album": return "💿 \(message.album ?? "An album")"
        case "artist": return "🎤 \(message.artist ?? "An artist")"
        case "playlist": return "📃 \(message.playlistName ?? "A playlist")"
        default: return message.text ?? "Message"
        }
    }
}

private struct MessageBubble: View {
    let message: ChatMessage
    let currentUserId: UUID?

    @EnvironmentObject private var session: Session
    @EnvironmentObject private var player: PlayerModel
    @EnvironmentObject private var library: LibraryStore

    private var mine: Bool { message.sender.userId == currentUserId }

    var body: some View {
        HStack {
            if mine {
                Spacer(minLength: 32)
            }
            VStack(alignment: .leading, spacing: 6) {
                card
                if let text = message.text, !text.isEmpty, !message.isText {
                    Text(text)
                        .font(.subheadline)
                        .foregroundStyle(Theme.text)
                        .fixedSize(horizontal: false, vertical: true)
                }
                Text(message.createdAt.formatted(date: .omitted, time: .shortened))
                    .font(.caption2)
                    .foregroundStyle(Theme.muted)
            }
            .padding(10)
            .background(
                RoundedRectangle(cornerRadius: 14, style: .continuous)
                    .fill(mine ? Theme.accent.opacity(0.16) : Theme.surface)
            )
            if !mine {
                Spacer(minLength: 32)
            }
        }
    }

    @ViewBuilder
    private var card: some View {
        if message.isText {
            Text(message.text ?? "")
                .font(.subheadline)
                .foregroundStyle(Theme.text)
                .fixedSize(horizontal: false, vertical: true)
        } else if message.isSong, let song = message.song {
            songCard(song)
        } else if message.isAlbum {
            albumCard
        } else if message.isArtist {
            HStack(spacing: 10) {
                Image(systemName: "music.mic")
                    .font(.system(size: 20))
                    .foregroundStyle(Theme.secondary)
                    .frame(width: 44, height: 44)
                    .background(
                        RoundedRectangle(cornerRadius: 7, style: .continuous)
                            .fill(Theme.surfaceElevated)
                    )
                VStack(alignment: .leading, spacing: 1) {
                    Text(message.artist ?? "Artist")
                        .font(.subheadline.weight(.semibold))
                        .foregroundStyle(Theme.text)
                        .lineLimit(1)
                    Text("Artist")
                        .font(.caption)
                        .foregroundStyle(Theme.secondary)
                }
            }
        } else if message.isPlaylist {
            playlistCard
        }
    }

    private func songCard(_ song: Song) -> some View {
        HStack(spacing: 10) {
            ArtworkView(songId: song.id, size: 44)
            VStack(alignment: .leading, spacing: 1) {
                Text(song.title)
                    .font(.subheadline.weight(.semibold))
                    .foregroundStyle(Theme.text)
                    .lineLimit(1)
                Text(song.artist ?? "Unknown artist")
                    .font(.caption)
                    .foregroundStyle(Theme.secondary)
                    .lineLimit(1)
            }
            Spacer(minLength: 6)
            Button {
                Task { await player.play(song, in: [song], session: session) }
            } label: {
                Image(systemName: "play.circle.fill")
                    .font(.system(size: 26))
                    .foregroundStyle(Theme.accent)
            }
            .buttonStyle(.plain)
            .accessibilityLabel("Play \(song.title)")
        }
    }

    private var albumCard: some View {
        HStack(spacing: 10) {
            albumArt
            VStack(alignment: .leading, spacing: 1) {
                Text(message.album ?? "Album")
                    .font(.subheadline.weight(.semibold))
                    .foregroundStyle(Theme.text)
                    .lineLimit(1)
                Text(message.albumArtist ?? "Album")
                    .font(.caption)
                    .foregroundStyle(Theme.secondary)
                    .lineLimit(1)
            }
            Spacer(minLength: 6)
            if let urlString = message.albumUrl,
               let url = URL(string: urlString),
               isWebURL(url) {
                Link(destination: url) {
                    Text("Deezer")
                        .font(.caption.weight(.semibold))
                        .foregroundStyle(Theme.accent)
                }
            }
        }
    }

    private func isWebURL(_ url: URL) -> Bool {
        guard let scheme = url.scheme?.lowercased() else { return false }
        return scheme == "http" || scheme == "https"
    }

    @ViewBuilder
    private var albumArt: some View {
        if let urlString = message.albumCoverUrl,
           let url = URL(string: urlString),
           isWebURL(url) {
            AsyncImage(url: url) { phase in
                if let image = phase.image {
                    image
                        .resizable()
                        .scaledToFill()
                } else {
                    Color.clear
                }
            }
            .frame(width: 44, height: 44)
            .clipShape(RoundedRectangle(cornerRadius: 7, style: .continuous))
        } else if let song = message.song {
            ArtworkView(songId: song.id, size: 44)
        } else {
            RoundedRectangle(cornerRadius: 7, style: .continuous)
                .fill(Theme.surfaceElevated)
                .frame(width: 44, height: 44)
                .overlay {
                    Image(systemName: "square.stack")
                        .foregroundStyle(Theme.muted)
                }
        }
    }

    private var playlistCard: some View {
        HStack(spacing: 10) {
            if let song = message.song {
                ArtworkView(songId: song.id, size: 44)
            } else {
                RoundedRectangle(cornerRadius: 7, style: .continuous)
                    .fill(Theme.surfaceElevated)
                    .frame(width: 44, height: 44)
                    .overlay {
                        Image(systemName: "music.note.list")
                            .foregroundStyle(Theme.muted)
                    }
            }
            VStack(alignment: .leading, spacing: 1) {
                Text(message.playlistName ?? "Playlist")
                    .font(.subheadline.weight(.semibold))
                    .foregroundStyle(Theme.text)
                    .lineLimit(1)
                Text("Playlist · \(message.playlistSongCount ?? 0) songs")
                    .font(.caption)
                    .foregroundStyle(Theme.secondary)
                    .lineLimit(1)
            }
            Spacer(minLength: 6)
            Button("Play") {
                Task { await playSharedPlaylist() }
            }
            .font(.caption.weight(.semibold))
            .buttonStyle(.bordered)
            .tint(Theme.accent)
            Button("Save") {
                Task { await saveSharedPlaylist() }
            }
            .font(.caption.weight(.semibold))
            .buttonStyle(.bordered)
            .tint(Theme.secondary)
        }
    }

    private func playSharedPlaylist() async {
        do {
            let details = try await session.authorized { api, token in
                try await api.messagePlaylist(messageId: message.id, token: token)
            }
            guard let first = details.songs.first else { return }
            await player.play(first, in: details.songs, session: session)
        } catch {
            // The card simply stays; the next tap retries.
        }
    }

    private func saveSharedPlaylist() async {
        do {
            _ = try await session.authorized { api, token in
                try await api.copyMessagePlaylist(messageId: message.id, token: token)
            }
            await library.refresh(session: session)
        } catch {
            // Ignore: the notice stays on the next attempt.
        }
    }
}
