import Foundation

/// The public face of an account in a chat, mirroring the server contract.
struct MessagePerson: Codable, Identifiable {
    let userId: UUID
    let username: String
    let hasAvatar: Bool
    let isOnline: Bool

    var id: UUID { userId }
}

/// One conversation row: the other account, its last message and unread count.
struct MessageThread: Codable, Identifiable {
    let person: MessagePerson
    let lastMessage: ChatMessage?
    let unreadCount: Int
    let updatedAt: Date

    var id: UUID { person.userId }
}

/// A single chat message: text, or a card for a song, artist, album or playlist.
struct ChatMessage: Codable, Identifiable {
    let id: UUID
    let sender: MessagePerson
    let recipient: MessagePerson
    let kind: String
    let song: Song?
    let artist: String?
    let album: String?
    let albumArtist: String?
    let albumCoverUrl: String?
    let albumUrl: String?
    let playlistId: UUID?
    let playlistName: String?
    let playlistSongCount: Int?
    let text: String?
    let createdAt: Date
    let isRead: Bool

    var isText: Bool { kind == "text" }
    var isSong: Bool { kind == "song" }
    var isAlbum: Bool { kind == "album" }
    var isArtist: Bool { kind == "artist" }
    var isPlaylist: Bool { kind == "playlist" }
}

/// The body of `POST /api/messages`. Optional fields are omitted when nil.
struct SendMessagePayload: Encodable {
    let recipientUserId: UUID
    let kind: String
    var songId: UUID? = nil
    var artist: String? = nil
    var album: String? = nil
    var albumArtist: String? = nil
    var albumCoverUrl: String? = nil
    var albumUrl: String? = nil
    var playlistId: UUID? = nil
    var text: String? = nil
}
