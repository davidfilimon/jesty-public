import Foundation

/// Splits a credit such as "A feat. B" into the artists it names, so a track is
/// credited to both the lead and the guest. Only the explicit feature markers
/// split: a band like "Simon & Garfunkel" stays one act.
enum ArtistMatching {
    private static let featurePattern = "\\s+(?:feat\\.?|ft\\.?|featuring|with)\\s+"
    // Comma-separated credits are collaborators, apart from a tiny list of
    // stage names that genuinely contain a comma (otherwise "Travis Scott,
    // The Weeknd, Future" would show up as one artist profile in search).
    private static let commaBandNames: Set<String> = [
        "tyler, the creator",
        "earth, wind & fire",
        "crosby, stills & nash",
        "crosby, stills, nash & young",
        "emerson, lake & palmer",
        "blood, sweat & tears",
        "peter, paul and mary",
    ]

    static func names(_ credit: String?) -> [String] {
        guard let raw = credit?.trimmingCharacters(in: .whitespacesAndNewlines),
              !raw.isEmpty else {
            return []
        }

        guard let regex = try? NSRegularExpression(
            pattern: featurePattern,
            options: [.caseInsensitive]
        ) else {
            return [raw]
        }

        var names: [String] = []
        var cursor = raw.startIndex
        let fullRange = NSRange(raw.startIndex..<raw.endIndex, in: raw)
        for match in regex.matches(in: raw, range: fullRange) {
            guard let range = Range(match.range, in: raw) else { continue }
            let piece = raw[cursor..<range.lowerBound]
                .trimmingCharacters(in: .whitespacesAndNewlines)
            if !piece.isEmpty {
                names.append(piece)
            }
            cursor = range.upperBound
        }

        let tail = raw[cursor...].trimmingCharacters(in: .whitespacesAndNewlines)
        if !tail.isEmpty {
            names.append(tail)
        }

        return names.isEmpty ? [raw] : names
    }

    /// A comparison key that ignores case, accents and punctuation.
    static func key(_ name: String) -> String {
        name
            .folding(
                options: [.diacriticInsensitive, .caseInsensitive, .widthInsensitive],
                locale: .current
            )
            .unicodeScalars
            .filter { CharacterSet.alphanumerics.contains($0) }
            .map(String.init)
            .joined()
    }

    /// True when the credit names this artist, as the lead or as a guest.
    static func matches(_ credit: String?, artist: String) -> Bool {
        let wanted = key(artist)
        guard !wanted.isEmpty else { return false }
        return names(credit).contains { key($0) == wanted }
    }

    /// True when this artist is the lead credit. Guest spots are shown as text on
    /// the lead's page instead of creating a page that holds a single track.
    static func isLead(_ credit: String?, artist: String) -> Bool {
        let wanted = key(artist)
        return !wanted.isEmpty && key(primary(credit)) == wanted
    }

    /// The artist a page or a search should open: the lead credit. A credit can
    /// join acts with a comma as well as "feat.", but a band name can carry a
    /// comma or an ampersand too, so those stay whole.
    static func primary(_ credit: String?) -> String {
        guard let raw = credit?.trimmingCharacters(in: .whitespacesAndNewlines),
              !raw.isEmpty else {
            return ""
        }

        // The lead act is what comes before an explicit feature marker.
        let lead = (names(raw).first ?? raw)
            .trimmingCharacters(in: .whitespacesAndNewlines)
        if lead.isEmpty {
            return raw
        }

        // A connector (&, +, "and") without commas keeps one band name whole
        // ("Simon & Garfunkel"). With commas it is a co-credit list and the
        // page belongs to the first name, even when a later act contains a
        // connector ("The Weeknd, Travis Scott, Florence + The Machine" ->
        // "The Weeknd"). The few comma stage names stay whole.
        let normalizedLead = lead
            .replacingOccurrences(of: "\\s+", with: " ", options: .regularExpression)
            .trimmingCharacters(in: .whitespacesAndNewlines)
            .lowercased()
        if commaBandNames.contains(normalizedLead) {
            return lead
        }

        let segments = lead
            .components(separatedBy: CharacterSet(charactersIn: ",;"))
            .map { $0.trimmingCharacters(in: .whitespacesAndNewlines) }
            .filter { !$0.isEmpty }
        return segments.first ?? lead
    }
}
