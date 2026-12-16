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

private struct PlaylistPLSRecord {
    var file: String?
    var title: String?
    var artist: String?
    var album: String?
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

    /// Reads a file written by `serialize` (JSON), a CSV export (Exportify and
    /// similar), an M3U/M3U8 or PLS playlist, or a plain-text list of songs (one
    /// per line, "Artist - Title" or the title alone). Only metadata is read;
    /// matching against the library happens in `match`.
    static func parse(_ data: Data, fallbackName: String) throws -> PlaylistFile {
        guard let text = String(data: data, encoding: .utf8) else {
            throw PlaylistFileError.invalid
        }
        let raw = text
            .replacingOccurrences(of: "\u{FEFF}", with: "")
            .trimmingCharacters(in: .whitespacesAndNewlines)
        guard !raw.isEmpty else { throw PlaylistFileError.empty }

        if looksLikePLS(raw) {
            return try parsePLS(raw, fallbackName: fallbackName)
        }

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

        if looksLikeM3U(raw) {
            return try parseM3U(raw, fallbackName: fallbackName)
        }
        if let csv = try parseCSV(raw, fallbackName: fallbackName) {
            return csv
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

    private static let audioExtensions: Set<String> = [
        "mp3", "flac", "m4a", "aac", "ogg", "opus", "wav", "wma", "aiff", "aif", "ape", "alac", "mp4",
    ]

    private static func headerKey(_ value: String) -> String {
        value.lowercased()
            .components(separatedBy: CharacterSet.alphanumerics.inverted)
            .filter { !$0.isEmpty }
            .joined(separator: " ")
    }

    private static func looksLikePLS(_ text: String) -> Bool {
        text.components(separatedBy: .newlines).contains { line in
            line.trimmingCharacters(in: .whitespaces).lowercased() == "[playlist]"
        }
    }

    private static func looksLikeM3U(_ text: String) -> Bool {
        text.components(separatedBy: .newlines).contains { line in
            let trimmed = line.trimmingCharacters(in: .whitespaces).uppercased()
            return trimmed.hasPrefix("#EXTM3U") || trimmed.hasPrefix("#EXTINF:")
        }
    }

    private static func parseDelimitedRows(_ text: String, delimiter: Character) -> [[String]] {
        var rows: [[String]] = []
        var row: [String] = []
        var field = ""
        var quoted = false
        let characters = Array(text)
        var index = 0
        while index < characters.count {
            let character = characters[index]
            if quoted {
                if character == "\"" {
                    if index + 1 < characters.count, characters[index + 1] == "\"" {
                        field.append("\"")
                        index += 1
                    } else {
                        quoted = false
                    }
                } else {
                    field.append(character)
                }
            } else if character == "\"" {
                quoted = true
            } else if character == delimiter {
                row.append(field)
                field = ""
            } else if character == "\n" || character == "\r" {
                if character == "\r", index + 1 < characters.count, characters[index + 1] == "\n" {
                    index += 1
                }
                row.append(field)
                field = ""
                if row.contains(where: { !$0.trimmingCharacters(in: .whitespaces).isEmpty }) {
                    rows.append(row)
                }
                row = []
            } else {
                field.append(character)
            }
            index += 1
        }
        row.append(field)
        if row.contains(where: { !$0.trimmingCharacters(in: .whitespaces).isEmpty }) {
            rows.append(row)
        }
        return rows
    }

    private static func parseCSV(_ text: String, fallbackName: String) throws -> PlaylistFile? {
        let firstLine = text.components(separatedBy: .newlines).first {
            !$0.trimmingCharacters(in: .whitespaces).isEmpty
        } ?? ""
        let delimiter: Character
        if firstLine.contains(",") {
            delimiter = ","
        } else if firstLine.contains(";") {
            delimiter = ";"
        } else if firstLine.contains("\t") {
            delimiter = "\t"
        } else {
            return nil
        }

        let rows = parseDelimitedRows(text, delimiter: delimiter)
        guard let headerRow = rows.first else { return nil }
        let header = headerRow.map(headerKey)
        let titleHeaders = ["track name", "title", "song", "song title", "track", "name"]
        let artistHeaders = ["artist name s", "artist names", "artist name", "artists", "artist s", "artist"]
        let albumHeaders = ["album name", "album", "release name", "release"]
        guard let titleIndex = header.firstIndex(where: { titleHeaders.contains($0) }) else {
            return nil
        }
        let artistIndex = header.firstIndex(where: { artistHeaders.contains($0) })
        let albumIndex = header.firstIndex(where: { albumHeaders.contains($0) })

        var entries: [PlaylistFileEntry] = []
        for row in rows.dropFirst() {
            guard titleIndex < row.count, let title = clean(row[titleIndex]) else { continue }
            let artist: String? = artistIndex.flatMap { index in
                index < row.count ? clean(row[index]) : nil
            }
            let album: String? = albumIndex.flatMap { index in
                index < row.count ? clean(row[index]) : nil
            }
            entries.append(PlaylistFileEntry(title: title, artist: artist, album: album))
        }
        guard !entries.isEmpty else { throw PlaylistFileError.noSongs }
        return PlaylistFile(name: fallbackName, songs: entries)
    }

    private static func entryFromDisplay(_ display: String) -> PlaylistFileEntry? {
        let trimmed = display.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return nil }
        let parts = trimmed
            .components(separatedBy: " - ")
            .map { $0.trimmingCharacters(in: .whitespaces) }
            .filter { !$0.isEmpty }
        if parts.count >= 2 {
            return PlaylistFileEntry(
                title: parts.dropFirst().joined(separator: " - "),
                artist: parts[0],
                album: nil
            )
        }
        return PlaylistFileEntry(title: trimmed, artist: nil, album: nil)
    }

    private static func entryFromPath(_ line: String) -> PlaylistFileEntry? {
        var name = line.trimmingCharacters(in: .whitespacesAndNewlines)
        if let cut = name.firstIndex(where: { $0 == "?" || $0 == "#" }) {
            name = String(name[..<cut])
        }
        name = (name as NSString).lastPathComponent
        if let decoded = name.removingPercentEncoding {
            name = decoded
        }
        if let dot = name.lastIndex(of: "."), dot > name.startIndex {
            let ext = String(name[name.index(after: dot)...]).lowercased()
            if audioExtensions.contains(ext) {
                name = String(name[..<dot])
            }
        }
        name = name
            .replacingOccurrences(
                of: "^[0-9]+\\s*[-._]\\s*",
                with: "",
                options: .regularExpression
            )
            .trimmingCharacters(in: .whitespaces)
        return entryFromDisplay(name)
    }

    private static func parseM3U(_ text: String, fallbackName: String) throws -> PlaylistFile {
        var entries: [PlaylistFileEntry] = []
        var name = fallbackName
        var pending: PlaylistFileEntry?

        func pushPending() {
            if let pending {
                entries.append(pending)
            }
            pending = nil
        }

        for rawLine in text.components(separatedBy: .newlines) {
            let line = rawLine.trimmingCharacters(in: .whitespaces)
            if line.isEmpty { continue }
            if line.hasPrefix("#") {
                let upper = line.uppercased()
                if upper.hasPrefix("#PLAYLIST:") {
                    let candidate = clean(String(line.dropFirst("#PLAYLIST:".count)))
                    if let candidate {
                        name = candidate
                    }
                } else if upper.hasPrefix("#EXTINF:") {
                    pushPending()
                    let body = String(line.dropFirst("#EXTINF:".count))
                    let display: String
                    if let comma = body.firstIndex(of: ",") {
                        display = String(body[body.index(after: comma)...])
                    } else {
                        display = body.replacingOccurrences(
                            of: "^-?[0-9]+(?:\\.[0-9]+)?\\s*",
                            with: "",
                            options: .regularExpression
                        )
                    }
                    pending = entryFromDisplay(display)
                }
                continue
            }
            if let current = pending {
                var merged = current
                if merged.artist == nil || merged.album == nil {
                    let fromPath = entryFromPath(line)
                    merged = PlaylistFileEntry(
                        title: merged.title.isEmpty ? (fromPath?.title ?? merged.title) : merged.title,
                        artist: merged.artist ?? fromPath?.artist,
                        album: merged.album
                    )
                }
                pending = merged
                pushPending()
                continue
            }
            if let entry = entryFromPath(line) {
                entries.append(entry)
            }
        }
        pushPending()
        guard !entries.isEmpty else { throw PlaylistFileError.noSongs }
        return PlaylistFile(name: name, songs: entries)
    }

    private static func parsePLS(_ text: String, fallbackName: String) throws -> PlaylistFile {
        var records: [Int: PlaylistPLSRecord] = [:]
        var inPlaylist = false
        for rawLine in text.components(separatedBy: .newlines) {
            let line = rawLine.trimmingCharacters(in: .whitespaces)
            if line.isEmpty || line.hasPrefix(";") || line.hasPrefix("#") { continue }
            if line.hasPrefix("[") && line.hasSuffix("]") {
                inPlaylist = line.lowercased() == "[playlist]"
                continue
            }
            guard inPlaylist, let equals = line.firstIndex(of: "=") else { continue }
            let key = String(line[..<equals]).trimmingCharacters(in: .whitespaces).lowercased()
            let value = String(line[line.index(after: equals)...])
                .trimmingCharacters(in: .whitespaces)
            let field = String(key.prefix { !$0.isNumber })
            let digits = String(key.drop { !$0.isNumber })
            guard ["file", "title", "artist", "album"].contains(field),
                  let index = Int(digits) else { continue }
            var record = records[index] ?? PlaylistPLSRecord()
            switch field {
            case "file": record.file = value
            case "title": record.title = value
            case "artist": record.artist = value
            default: record.album = value
            }
            records[index] = record
        }

        var entries: [PlaylistFileEntry] = []
        for index in records.keys.sorted() {
            guard let record = records[index] else { continue }
            let derived = record.title == nil ? record.file.flatMap(entryFromPath) : nil
            guard let title = clean(record.title) ?? derived?.title else { continue }
            var artist = clean(record.artist) ?? derived?.artist
            var finalTitle = title
            if artist == nil, let split = entryFromDisplay(title), let splitArtist = split.artist {
                artist = splitArtist
                finalTitle = split.title
            }
            entries.append(PlaylistFileEntry(
                title: finalTitle,
                artist: artist,
                album: clean(record.album)
            ))
        }
        guard !entries.isEmpty else { throw PlaylistFileError.noSongs }
        return PlaylistFile(name: fallbackName, songs: entries)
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
