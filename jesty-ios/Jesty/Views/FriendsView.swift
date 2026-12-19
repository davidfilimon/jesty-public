import SwiftUI
import UIKit

/// What the Friends screen's message sheet is showing: the conversation list or
/// one chat opened straight from a friend row.
private enum ChatRoute: Identifiable {
    case list
    case person(MessagePerson)

    var id: String {
        switch self {
        case .list: return "list"
        case .person(let person): return person.userId.uuidString
        }
    }
}

struct FriendsView: View {
    @EnvironmentObject private var session: Session
    @EnvironmentObject private var messages: MessagesStore
    @EnvironmentObject private var store: FriendsStore
    @ObservedObject private var push = PushRegistration.shared
    @State private var selected: ActivityUser?
    @State private var chatRoute: ChatRoute?

    var body: some View {
        NavigationStack {
            VStack(spacing: 0) {
                JestyPageHeader(title: "Friends", subtitle: onlineSubtitle) {
                    Button {
                        chatRoute = .list
                    } label: {
                        ZStack(alignment: .topTrailing) {
                            Image(systemName: "bubble.left.and.bubble.right")
                                .font(.system(size: 16, weight: .semibold))
                                .foregroundStyle(Theme.text)
                                .frame(width: 36, height: 36)
                                .background(Circle().fill(Theme.surface))
                                .overlay(Circle().stroke(Theme.line, lineWidth: 0.5))
                            if messages.unreadTotal > 0 {
                                Text("\(messages.unreadTotal)")
                                    .font(.caption2.weight(.bold))
                                    .foregroundStyle(.white)
                                    .padding(.horizontal, 5)
                                    .padding(.vertical, 1)
                                    .background(Capsule().fill(Theme.accent))
                                    .offset(x: 8, y: -8)
                            }
                        }
                    }
                    .buttonStyle(.plain)
                    .accessibilityLabel("Messages")
                    JestyIconButton(systemName: "arrow.clockwise", help: "Refresh") {
                        Task { await store.load(session: session) }
                    }
                    JestyProfileButton()
                }

                content
            }
            .background(Theme.background.ignoresSafeArea())
            .toolbar(.hidden, for: .navigationBar)
            .sheet(item: $selected) { user in
                PublicProfileSheet(user: user)
                    .environmentObject(session)
            }
            .task {
                // The server only reports listeners seen in the last two
                // minutes, so refresh on the same cadence as the web panel.
                while !Task.isCancelled {
                    if UIApplication.shared.applicationState != .background {
                        await store.load(session: session)
                        await messages.load(session: session)
                    }
                    try? await Task.sleep(for: .seconds(15))
                }
            }
        }
        .sheet(item: $chatRoute) { route in
            switch route {
            case .list:
                MessagesSheet()
            case .person(let person):
                ConversationView(person: person)
            }
        }
        .onAppear {
            openPendingChat(push.pendingChat)
        }
        .onChange(of: push.pendingChat) { _, chat in
            openPendingChat(chat)
        }
    }

    private func openPendingChat(_ chat: PushRegistration.PendingChat?) {
        guard let chat else { return }
        let person = store.users
            .first(where: { $0.userId == chat.userId })
            .map { messagePerson($0) }
            ?? MessagePerson(
                userId: chat.userId,
                username: chat.username,
                hasAvatar: false,
                isOnline: false
            )
        _ = push.consumeChat()
        chatRoute = .person(person)
    }

    private func messagePerson(_ user: ActivityUser) -> MessagePerson {
        MessagePerson(
            userId: user.userId,
            username: user.username,
            hasAvatar: user.hasAvatar,
            isOnline: user.songTitle != nil
        )
    }

    private var onlineSubtitle: String {
        let count = store.users.count
        return count == 1 ? "1 listener online" : "\(count) listeners online"
    }

    @ViewBuilder
    private var content: some View {
        if store.users.isEmpty {
            if store.isLoading {
                ProgressView()
                    .tint(Theme.accent)
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else if let error = store.errorMessage {
                EmptyStateView(
                    icon: "wifi.exclamationmark",
                    title: "Could not load your friends",
                    message: error
                )
                .frame(maxHeight: .infinity)
            } else {
                EmptyStateView(
                    icon: "person.2",
                    title: "Nobody else is online",
                    message: "When you open Jesty on another device, everyone listening shows up here."
                )
                .frame(maxHeight: .infinity)
            }
        } else {
            ScrollView {
                LazyVStack(spacing: 0) {
                    ForEach(store.users) { user in
                        HStack(spacing: 4) {
                            Button {
                                if user.userId == session.tokens?.userId {
                                    selected = user
                                } else {
                                    chatRoute = .person(messagePerson(user))
                                }
                            } label: {
                                FriendRow(
                                    user: user,
                                    isCurrentUser: user.userId == session.tokens?.userId,
                                    unreadCount: messages.unreadCount(for: user.userId)
                                )
                            }
                            .buttonStyle(.plain)

                            if user.userId != session.tokens?.userId {
                                Button {
                                    selected = user
                                } label: {
                                    Image(systemName: "person.crop.circle")
                                        .font(.system(size: 18))
                                        .foregroundStyle(Theme.secondary)
                                        .frame(width: 34, height: 44)
                                        .contentShape(Rectangle())
                                }
                                .buttonStyle(.plain)
                                .accessibilityLabel("View \(user.username)'s profile")
                            }
                        }

                        Rectangle()
                            .fill(Theme.line)
                            .frame(height: 0.5)
                            .padding(.leading, 68)
                    }
                }
                .padding(.horizontal, 16)
                .padding(.vertical, 4)
            }
            .refreshable {
                await store.load(session: session)
            }
        }
    }
}

private struct FriendRow: View {
    let user: ActivityUser
    let isCurrentUser: Bool
    var version = 0
    var unreadCount = 0

    private var statusText: String {
        guard let title = user.songTitle else {
            return "Idle"
        }
        guard let artist = user.songArtist, !artist.isEmpty else {
            return title
        }
        return "\(title) · \(artist)"
    }

    var body: some View {
        HStack(spacing: 12) {
            AvatarView(
                userId: user.userId,
                hasAvatar: user.hasAvatar,
                size: 44,
                isOnline: user.songTitle != nil,
                version: version
            )

            VStack(alignment: .leading, spacing: 3) {
                HStack(spacing: 6) {
                    Text(user.username)
                        .font(.subheadline.weight(.semibold))
                        .foregroundStyle(Theme.text)
                        .lineLimit(1)
                    if isCurrentUser {
                        Text("You")
                            .font(.caption2.weight(.bold))
                            .foregroundStyle(Theme.secondary)
                            .padding(.horizontal, 6)
                            .padding(.vertical, 1)
                            .background(Capsule().fill(Theme.surfaceElevated))
                    }
                    if unreadCount > 0 {
                        Text("\(unreadCount)")
                            .font(.caption2.weight(.bold))
                            .foregroundStyle(.white)
                            .padding(.horizontal, 6)
                            .padding(.vertical, 1)
                            .background(Capsule().fill(Theme.accent))
                    }
                }
                HStack(spacing: 6) {
                    Circle()
                        .fill(user.songTitle != nil ? Theme.accent : Theme.muted)
                        .frame(width: 6, height: 6)
                    Text(statusText)
                        .font(.caption)
                        .foregroundStyle(user.songTitle != nil ? Theme.secondary : Theme.muted)
                        .lineLimit(1)
                }
            }

            Spacer(minLength: 8)

            Image(systemName: "chevron.right")
                .font(.caption.weight(.semibold))
                .foregroundStyle(Theme.muted)
        }
        .padding(.vertical, 9)
        .contentShape(Rectangle())
    }
}

struct PublicProfileSheet: View {
    let userId: UUID
    let username: String
    let role: String
    let hasAvatar: Bool
    let isOnline: Bool

    init(user: ActivityUser) {
        userId = user.userId
        username = user.username
        role = user.role
        hasAvatar = user.hasAvatar
        isOnline = user.songTitle != nil
    }

    init(result: UserSearchResult) {
        userId = result.userId
        username = result.username
        role = result.role
        hasAvatar = result.hasAvatar
        isOnline = result.isOnline
    }

    @EnvironmentObject private var session: Session
    @EnvironmentObject private var library: LibraryStore
    @EnvironmentObject private var player: PlayerModel
    @Environment(\.dismiss) private var dismiss

    @State private var profile: PublicUserProfile?
    @State private var isLoading = true
    @State private var errorMessage: String?
    @State private var artistTarget: ArtistTarget?

    var body: some View {
        ZStack {
            Theme.background.ignoresSafeArea()

            VStack(spacing: 0) {
                JestySheetHeader(title: "Profile", subtitle: username) {
                    dismiss()
                }

                ScrollView {
                    VStack(alignment: .leading, spacing: 22) {
                        header

                    if isLoading && profile == nil {
                        ProgressView()
                            .tint(Theme.accent)
                            .frame(maxWidth: .infinity)
                            .padding(.top, 24)
                    } else if let errorMessage, profile == nil {
                        Text(errorMessage)
                            .font(.footnote)
                            .foregroundStyle(Theme.accent)
                            .frame(maxWidth: .infinity)
                            .padding(.top, 24)
                    } else if let profile {
                        stats(profile)

                        if let song = profile.currentSong {
                            section("Listening now") {
                                SongRow(song: song, isCurrent: false)
                            }
                        }

                        if !profile.playlists.isEmpty {
                            section("Playlists") {
                                VStack(spacing: 0) {
                                    ForEach(profile.playlists) { playlist in
                                        HStack(spacing: 10) {
                                            Text(playlist.name)
                                                .font(.subheadline)
                                                .foregroundStyle(Theme.text)
                                                .lineLimit(1)
                                            Spacer()
                                            Text("\(playlist.songCount)")
                                                .font(.caption.monospacedDigit())
                                                .foregroundStyle(Theme.muted)
                                            if playlist.isOwner != true,
                                               userId != session.tokens?.userId {
                                                Button {
                                                    Task {
                                                        await library.copyPlaylist(
                                                            playlist,
                                                            ownerUserId: profile.userId,
                                                            session: session
                                                        )
                                                    }
                                                } label: {
                                                    Image(systemName: "plus.circle")
                                                        .font(.system(size: 16))
                                                        .foregroundStyle(Theme.accent)
                                                }
                                                .buttonStyle(.plain)
                                                .help("Save to my library")
                                            }
                                        }
                                        .padding(.vertical, 7)
                                    }
                                }
                            }
                        }

                        if !profile.recentPlays.isEmpty {
                            section("Recently played") {
                                VStack(spacing: 0) {
                                    ForEach(profile.recentPlays.prefix(10)) { play in
                                        HStack(spacing: 10) {
                                            ArtworkView(songId: play.song.id, size: 36)
                                            VStack(alignment: .leading, spacing: 1) {
                                                Text(play.song.title)
                                                    .font(.caption.weight(.semibold))
                                                    .foregroundStyle(Theme.text)
                                                    .lineLimit(1)
                                                Text(play.song.artist ?? "Unknown artist")
                                                    .font(.caption2)
                                                    .foregroundStyle(Theme.secondary)
                                                    .lineLimit(1)
                                            }
                                            Spacer(minLength: 4)
                                        }
                                        .padding(.vertical, 5)
                                    }
                                }
                            }
                        }

                        if !profile.favoriteArtists.isEmpty {
                            section("Top artists") {
                                FlexibleWrap(items: profile.favoriteArtists) { artist in
                                    Button {
                                        artistTarget = ArtistTarget(
                                            name: ArtistMatching.primary(artist.name)
                                        )
                                    } label: {
                                        Text(artist.name)
                                            .font(.caption.weight(.semibold))
                                            .foregroundStyle(Theme.secondary)
                                            .padding(.horizontal, 10)
                                            .padding(.vertical, 5)
                                            .background(Capsule().fill(Theme.surfaceElevated))
                                    }
                                    .buttonStyle(.plain)
                                    .accessibilityLabel("Open \(artist.name)")
                                }
                            }
                        }
                    }
                    }
                    .padding(20)
                }
            }
        }
        .presentationDragIndicator(.hidden)
        .sheet(item: $artistTarget) { target in
            ArtistView(artist: target.name)
                .environmentObject(session)
                .environmentObject(player)
                .environmentObject(library)
        }
        .task {
            ArtworkStore.shared.clearAvatar(userId)
            await load()
        }
    }

    private var header: some View {
        HStack(spacing: 14) {
            AvatarView(
                userId: userId,
                hasAvatar: hasAvatar,
                size: 68,
                isOnline: isOnline
            )
            VStack(alignment: .leading, spacing: 4) {
                Text(username)
                    .font(.title3.weight(.bold))
                    .foregroundStyle(Theme.text)
                HStack(spacing: 6) {
                    Circle()
                        .fill(isOnline ? Theme.accent : Theme.muted)
                        .frame(width: 7, height: 7)
                    Text(isOnline ? "Listening now" : "Idle")
                        .font(.footnote)
                        .foregroundStyle(Theme.secondary)
                }
                Text(role.capitalized)
                    .font(.caption2.weight(.semibold))
                    .foregroundStyle(Theme.muted)
            }
            Spacer(minLength: 0)
        }
    }

    private func stats(_ profile: PublicUserProfile) -> some View {
        HStack(spacing: 10) {
            stat("\(profile.playCount)", "Plays")
            stat("\(profile.likedSongCount)", "Liked")
            stat("\(profile.playlistCount)", "Playlists")
        }
    }

    private func stat(_ value: String, _ label: String) -> some View {
        VStack(spacing: 2) {
            Text(value)
                .font(.headline.monospacedDigit())
                .foregroundStyle(Theme.text)
            Text(label)
                .font(.caption2)
                .foregroundStyle(Theme.muted)
        }
        .frame(maxWidth: .infinity)
        .padding(.vertical, 12)
        .background(RoundedRectangle(cornerRadius: 12, style: .continuous).fill(Theme.surface))
    }

    private func section<Content: View>(
        _ title: String,
        @ViewBuilder content: () -> Content
    ) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            Text(title)
                .font(.headline)
                .foregroundStyle(Theme.text)
            content()
        }
    }

    private func load() async {
        isLoading = true
        do {
            let fetched = try await session.authorized { api, token in
                try await api.profile(userId: userId, token: token)
            }
            profile = fetched
            errorMessage = nil
        } catch {
            errorMessage = error.localizedDescription
        }
        isLoading = false
    }
}

/// Minimal wrapping layout for chips (top artists).
private struct FlexibleWrap<Item: Hashable, Content: View>: View {
    let items: [Item]
    @ViewBuilder let content: (Item) -> Content

    var body: some View {
        FlowLayout(spacing: 8) {
            ForEach(items, id: \.self) { item in
                content(item)
            }
        }
    }
}

private struct FlowLayout: Layout {
    var spacing: CGFloat = 8

    func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) -> CGSize {
        let width = proposal.width ?? .infinity
        var x: CGFloat = 0
        var y: CGFloat = 0
        var rowHeight: CGFloat = 0

        for subview in subviews {
            let size = subview.sizeThatFits(.unspecified)
            if x + size.width > width, x > 0 {
                x = 0
                y += rowHeight + spacing
                rowHeight = 0
            }
            x += size.width + spacing
            rowHeight = max(rowHeight, size.height)
        }

        return CGSize(width: proposal.width ?? x, height: y + rowHeight)
    }

    func placeSubviews(
        in bounds: CGRect,
        proposal: ProposedViewSize,
        subviews: Subviews,
        cache: inout ()
    ) {
        var x = bounds.minX
        var y = bounds.minY
        var rowHeight: CGFloat = 0

        for subview in subviews {
            let size = subview.sizeThatFits(.unspecified)
            if x + size.width > bounds.maxX, x > bounds.minX {
                x = bounds.minX
                y += rowHeight + spacing
                rowHeight = 0
            }
            subview.place(
                at: CGPoint(x: x, y: y),
                anchor: .topLeading,
                proposal: ProposedViewSize(size)
            )
            x += size.width + spacing
            rowHeight = max(rowHeight, size.height)
        }
    }
}
