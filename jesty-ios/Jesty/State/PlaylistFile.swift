import Foundation

/// One track in a portable playlist file: plain text, no ids or paths.
struct PlaylistFileEntry: Codable, Equatable {
    var title: String
    var artist: String?
    var album: String?
}

struct PlaylistFile: Codable, Equatable {
    var name: String
    var songs: [PlaylistFileEntry]
}

struct PlaylistFileMatch {
    /// Library songs that matched, in the order the file lists them.
    let songs: [Song]
    /// Entries the local library does not have.
    let missing: [PlaylistFileEntry]
}

enum PlaylistFileError: LocalizedError {
    case empty
    case invalid
    case noSongs

    var errorDescription: String? {
        switch self {
        case .empty: return "The file is empty."
        case .invalid: return "The file does not look like a playlist."
        case .noSongs: return "The file does not list any songs."
        }
    }
}

/// Reads and writes the portable playlist files the web and desktop apps share,
/// so a playlist can travel between servers as plain JSON or text.
enum PlaylistFiles {
    /// A safe download name for a playlist file.
    static func fileName(for name: String) -> String {
        let folded = name
            .folding(options: [.diacriticInsensitive], locale: .current)
            .lowercased()
            .replacingOccurrences(of: "[^a-z0-9]+", with: "-", options: .regularExpression)
            .trimmingCharacters(in: CharacterSet(charactersIn: "-"))
        return "\(folded.isEmpty ? "playlist" : folded).jesty-playlist.json"
    }

    /// Writes the playlist as portable JSON another server can import.
    static func serialize(name: String, songs: [Song]) throws -> Data {
        let file = PlaylistFile(
            name: name,
            songs: songs.map { PlaylistFileEntry(title: $0.title, artist: $0.artist, album: $0.album) }
        )
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
        return try encoder.encode(file)
    }

    /// Writes the playlist into a temporary file and returns its URL for sharing.
    static func writeTemporaryFile(name: String, songs: [Song]) throws -> URL {
        let folder = FileManager.default.temporaryDirectory
            .appendingPathComponent("jesty-playlists", isDirectory: true)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        let url = folder.appendingPathComponent(fileName(for: name))
        try serialize(name: name, songs: songs).write(to: url, options: .atomic)
        return url
    }

    /// Reads a file written by `serialize` or a plain-text list of songs (one
    /// per line, "Artist - Title" or the title alone).
    static func parse(_ data: Data, fallbackName: String) throws -> PlaylistFile {
        guard let text = String(data: data, encoding: .utf8) else {
            throw PlaylistFileError.invalid
        }
        let raw = text
            .replacingOccurrences(of: "\u{FEFF}", with: "")
            .trimmingCharacters(in: .whitespacesAndNewlines)
        guard !raw.isEmpty else { throw PlaylistFileError.empty }

        if raw.hasPrefix("{") || raw.hasPrefix("[") {
            guard let parsed = try? JSONSerialization.jsonObject(
                with: Data(raw.utf8),
                options: [.fragmentsAllowed]
            ) else {
                throw PlaylistFileError.invalid
            }
            let record: [String: Any]
            if let object = parsed as? [String: Any] {
                record = object
            } else if let array = parsed as? [Any] {
                record = ["songs": array]
            } else {
                throw PlaylistFileError.invalid
            }
            var entries: [PlaylistFileEntry] = []
            for item in record["songs"] as? [Any] ?? [] {
                if let title = clean(item as? String) {
                    entries.append(PlaylistFileEntry(title: title, artist: nil, album: nil))
                } else if let object = item as? [String: Any],
                          let title = clean(object["title"] as? String) {
                    entries.append(PlaylistFileEntry(
                        title: title,
                        artist: clean(object["artist"] as? String),
                        album: clean(object["album"] as? String)
                    ))
                }
            }
            guard !entries.isEmpty else { throw PlaylistFileError.noSongs }
            return PlaylistFile(
                name: clean(record["name"] as? String) ?? fallbackName,
                songs: entries
            )
        }

        var entries: [PlaylistFileEntry] = []
        for line in raw.split(whereSeparator: \.isNewline) {
            let trimmed = line.trimmingCharacters(in: .whitespaces)
            if trimmed.isEmpty { continue }
            let parts = trimmed
                .components(separatedBy: " - ")
                .map { $0.trimmingCharacters(in: .whitespaces) }
                .filter { !$0.isEmpty }
            if parts.count >= 2 {
                entries.append(PlaylistFileEntry(
                    title: parts.dropFirst().joined(separator: " - "),
                    artist: parts[0],
                    album: nil
                ))
            } else {
                entries.append(PlaylistFileEntry(title: trimmed, artist: nil, album: nil))
            }
        }
        guard !entries.isEmpty else { throw PlaylistFileError.noSongs }
        return PlaylistFile(name: fallbackName, songs: entries)
    }

    /// Pairs the file with the songs this server has. Anything missing is left
    /// out instead of failing the import, so a playlist can travel between libraries.
    static func match(_ file: PlaylistFile, library: [Song]) -> PlaylistFileMatch {
        var byPair: [String: Song] = [:]
        var byTitle: [String: [Song]] = [:]
        func pairKey(_ title: String, _ artist: String?) -> String {
            "\(normalize(title))|\(normalize(artist ?? ""))"
        }
        for song in library {
            let key = pairKey(song.title, song.artist)
            if byPair[key] == nil { byPair[key] = song }
            byTitle[normalize(song.title), default: []].append(song)
        }

        var songs: [Song] = []
        var missing: [PlaylistFileEntry] = []
        for entry in file.songs {
            var match = byPair[pairKey(entry.title, entry.artist)]
            if match == nil, let artist = entry.artist, entry.album == nil {
                // A plain-text line written as "Title - Artist" is read as
                // "Artist - Title"; try the other way around before giving up.
                match = byPair[pairKey(artist, entry.title)]
            }
            if match == nil, entry.artist == nil {
                let candidates = byTitle[normalize(entry.title)] ?? []
                if candidates.count == 1 { match = candidates[0] }
            }
            if let match {
                songs.append(match)
            } else {
                missing.append(entry)
            }
        }
        return PlaylistFileMatch(songs: songs, missing: missing)
    }

    private static func clean(_ value: String?) -> String? {
        guard let trimmed = value?.trimmingCharacters(in: .whitespacesAndNewlines),
              !trimmed.isEmpty else {
            return nil
        }
        return trimmed
    }

    /// The form used to pair a file entry with a library song, ignoring case and accents.
    private static func normalize(_ value: String) -> String {
        value
            .folding(options: [.diacriticInsensitive, .caseInsensitive], locale: .current)
            .replacingOccurrences(of: "[^a-z0-9]+", with: " ", options: .regularExpression)
            .trimmingCharacters(in: .whitespaces)
    }
}
