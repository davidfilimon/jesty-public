import Foundation

struct HeadphoneProfile: Codable, Identifiable, Hashable {
    let id: String
    let name: String
    let type: String
    let source: String
    let preampDb: Double
    let gains: [Double]

    var typeLabel: String {
        switch type {
        case "over-ear": return "Over-ear"
        case "in-ear": return "In-ear"
        case "earbud": return "Earbud"
        default: return type
        }
    }
}

enum HeadphoneProfiles {
    static let all: [HeadphoneProfile] = load()

    static let byId: [String: HeadphoneProfile] = Dictionary(
        uniqueKeysWithValues: all.map { ($0.id, $0) }
    )

    static func decode(_ data: Data) -> [HeadphoneProfile] {
        (try? JSONDecoder().decode([HeadphoneProfile].self, from: data)) ?? []
    }

    private static func load() -> [HeadphoneProfile] {
        guard
            let url = Bundle.main.url(forResource: "headphone_profiles", withExtension: "json"),
            let data = try? Data(contentsOf: url)
        else {
            return []
        }
        return decode(data)
    }
}

enum HeadphoneProfileSource: String, Codable {
    case auto
    case manual
}

struct HeadphoneCorrectionSettings: Codable, Equatable {
    var enabled: Bool
    var profileId: String?
    var profileSource: HeadphoneProfileSource

    static let `default` = HeadphoneCorrectionSettings(
        enabled: false,
        profileId: nil,
        profileSource: .auto
    )

    init(enabled: Bool, profileId: String?, profileSource: HeadphoneProfileSource) {
        self.enabled = enabled
        self.profileId = profileId
        self.profileSource = profileSource
    }

    init(from decoder: Decoder) throws {
        let container = try decoder.container(keyedBy: CodingKeys.self)
        let enabled = (try? container.decode(Bool.self, forKey: .enabled)) ?? false
        let profileId: String? = (try? container.decodeIfPresent(String.self, forKey: .profileId)) ?? nil
        let source = (try? container.decode(HeadphoneProfileSource.self, forKey: .profileSource)) ?? .auto
        self = HeadphoneCorrectionSettings.normalize(
            HeadphoneCorrectionSettings(
                enabled: enabled,
                profileId: profileId,
                profileSource: source
            )
        )
    }

    static func normalize(_ raw: HeadphoneCorrectionSettings) -> HeadphoneCorrectionSettings {
        let profileId: String?
        if let rawId = raw.profileId, HeadphoneProfiles.byId[rawId] != nil {
            profileId = rawId
        } else {
            profileId = nil
        }
        return HeadphoneCorrectionSettings(
            // A removed or unknown profile must not leave the correction stuck on.
            enabled: profileId != nil && raw.enabled,
            profileId: profileId,
            profileSource: raw.profileSource == .manual ? .manual : .auto
        )
    }
}

struct HeadphoneDeviceMatch {
    /// Present only when a single model clearly wins.
    let profile: HeadphoneProfile?
    /// Top-scoring models when the output name is ambiguous (e.g. generations).
    let candidates: [HeadphoneProfile]
}

/// Device-name matching and profile search ported from the desktop
/// `headphoneCorrection.ts` so both clients suggest the same models.
enum HeadphoneMatcher {
    private struct ProfileEntry {
        let profile: HeadphoneProfile
        let variants: [(tokens: [String], penalty: Int)]
    }

    private static let brandTokens: Set<String> = [
        "1more", "64", "7hz", "abyss", "adam", "advanced", "aiaiai", "akg", "amazon",
        "anker", "apple", "astro", "audio", "audioquest", "audeze", "aune", "bang",
        "beats", "beyerdynamic", "blon", "bose", "bowers", "brainwavz", "campfire",
        "creative", "dan", "clark", "drop", "dunu", "epos", "etymotic", "fiio",
        "final", "focal", "fostex", "grado", "hifiman", "huawei", "hyperx", "jabra",
        "jaybird", "jbl", "koss", "kz", "lg", "logitech", "marshall", "massdrop",
        "mee", "meze", "microsoft", "moondrop", "motorola", "noble", "olufsen",
        "onkyo", "oppo", "panasonic", "philips", "pioneer", "plantronics", "qdc",
        "razer", "samsung", "sennheiser", "shure", "skullcandy", "sony",
        "soundmagic", "status", "steelseries", "superlux", "tanchjim", "technica",
        "technics", "thieaudio", "tin", "topping", "truthear", "ultimate", "verum",
        "westone", "wilkins", "xiaomi", "yamaha", "zmf",
    ]

    private static let genericTokens: Set<String> = [
        "audio", "bluetooth", "earbud", "earbuds", "earphone", "earphones",
        "generation", "gen", "headphone", "headphones", "headset", "headsets",
        "speaker", "speakers", "stereo", "usb", "wired", "wireless",
    ]

    private static let ordinalTokens: [String: String] = [
        "1st": "1",
        "2nd": "2",
        "3rd": "3",
        "4th": "4",
    ]

    private static let possessiveRegex = try! NSRegularExpression(pattern: "['’]s\\b")
    private static let ordinalRegex = try! NSRegularExpression(pattern: "\\b(1st|2nd|3rd|4th)\\b")
    private static let letterDigitRegex = try! NSRegularExpression(pattern: "([a-z])(\\d)")
    private static let digitLetterRegex = try! NSRegularExpression(pattern: "(\\d)([a-z])")
    private static let parentheticalRegex = try! NSRegularExpression(pattern: "\\s*\\([^)]*\\)\\s*")
    private static let nonAlphanumericRegex = try! NSRegularExpression(pattern: "[^a-z0-9]+")

    private static let profileEntries: [ProfileEntry] = HeadphoneProfiles.all.map(profileEntry)

    private static let searchEntries: [(profile: HeadphoneProfile, haystack: String)] =
        HeadphoneProfiles.all.map { profile in
            (profile, compactSearchText("\(profile.name) \(profile.type)"))
        }

    private static func profileEntry(_ profile: HeadphoneProfile) -> ProfileEntry {
        let fullTokens = tokenize(profile.name)
        let baseTokens = tokenize(stripParenthetical(profile.name))
        var variants: [(tokens: [String], penalty: Int)] = [(fullTokens, 0)]
        if baseTokens.joined(separator: " ") != fullTokens.joined(separator: " ") {
            variants.append((baseTokens, 5))
        }
        return ProfileEntry(profile: profile, variants: variants)
    }

    private static func replacing(
        _ regex: NSRegularExpression,
        in text: String,
        with template: String
    ) -> String {
        let range = NSRange(text.startIndex..<text.endIndex, in: text)
        return regex.stringByReplacingMatches(
            in: text,
            options: [],
            range: range,
            withTemplate: template
        )
    }

    private static func stripDiacriticsAndLowercase(_ value: String) -> String {
        let scalars = value.decomposedStringWithCanonicalMapping.unicodeScalars.filter { scalar in
            !(0x0300...0x036F).contains(scalar.value)
        }
        return String(String.UnicodeScalarView(scalars)).lowercased()
    }

    private static func replaceOrdinals(_ text: String) -> String {
        let nsText = text as NSString
        let matches = ordinalRegex.matches(
            in: text,
            range: NSRange(location: 0, length: nsText.length)
        )
        guard !matches.isEmpty else { return text }
        var result = ""
        var location = 0
        for match in matches {
            if match.range.location > location {
                result += nsText.substring(
                    with: NSRange(location: location, length: match.range.location - location)
                )
            }
            let token = nsText.substring(with: match.range)
            result += ordinalTokens[token] ?? token
            location = match.range.location + match.range.length
        }
        if location < nsText.length {
            result += nsText.substring(with: NSRange(location: location, length: nsText.length - location))
        }
        return result
    }

    static func tokenize(_ value: String) -> [String] {
        var text = stripDiacriticsAndLowercase(value)
        // Drop possessive owner labels such as "David's AirPods Pro".
        text = replacing(possessiveRegex, in: text, with: " ")
        // Normalise ordinals before splitting digit/letter boundaries.
        text = replaceOrdinals(text)
        // Keep model suffixes consistent: "Pro2" and "Pro 2", "WH-1000XM5"
        // and "WH1000XM5" all produce the same tokens.
        text = replacing(letterDigitRegex, in: text, with: "$1 $2")
        text = replacing(digitLetterRegex, in: text, with: "$1 $2")
        text = replacing(nonAlphanumericRegex, in: text, with: " ")
        text = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !text.isEmpty else { return [] }

        var tokens: [String] = []
        for raw in text.split(whereSeparator: \.isWhitespace).map(String.init) {
            let token = ordinalTokens[raw] ?? raw
            if genericTokens.contains(token) { continue }
            tokens.append(token)
        }
        return tokens
    }

    private static func stripParenthetical(_ value: String) -> String {
        replacing(parentheticalRegex, in: value, with: " ")
            .trimmingCharacters(in: .whitespacesAndNewlines)
    }

    private static func scoreTokenSets(device: Set<String>, profile: Set<String>) -> Int {
        if device.isEmpty || profile.isEmpty { return 0 }
        var common = 0
        for token in profile where device.contains(token) {
            common += 1
        }
        if common == 0 { return 0 }
        if common == profile.count && common == device.count { return 100 }
        // A single generic token (e.g. "Pro") is too weak to identify
        // headphones, but a distinctive family token such as "AirPods" still
        // identifies the model family when the OS adds an owner nickname.
        if common < 2 {
            if common == 1 && profile.count == 1, let token = profile.first, token.count >= 4 {
                return 60
            }
            return 0
        }
        if common == profile.count { return 90 - (device.count - profile.count) * 2 }
        if common == device.count { return 80 - (profile.count - device.count) * 3 }
        let union = device.count + profile.count - common
        let jaccard = Double(common) / Double(union)
        if common >= 2 && jaccard >= 0.75 {
            return 50 + Int((jaccard * 20).rounded())
        }
        return 0
    }

    static func match(deviceName: String) -> HeadphoneDeviceMatch {
        match(deviceName: deviceName, entries: profileEntries)
    }

    static func match(deviceName: String, profiles: [HeadphoneProfile]) -> HeadphoneDeviceMatch {
        match(deviceName: deviceName, entries: profiles.map(profileEntry))
    }

    private static func match(deviceName: String, entries: [ProfileEntry]) -> HeadphoneDeviceMatch {
        let deviceFull = tokenize(deviceName)
        guard !deviceFull.isEmpty else {
            return HeadphoneDeviceMatch(profile: nil, candidates: [])
        }
        let deviceCore = deviceFull.filter { !brandTokens.contains($0) }
        var deviceSets: [Set<String>] = [Set(deviceFull)]
        let coreSet = Set(deviceCore)
        if !coreSet.isEmpty && !deviceSets.contains(coreSet) {
            deviceSets.append(coreSet)
        }

        var bestScore = 0
        var top: [HeadphoneProfile] = []
        var topIds = Set<String>()
        for entry in entries {
            for variant in entry.variants {
                var sets: [Set<String>] = []
                let fullSet = Set(variant.tokens)
                if !fullSet.isEmpty { sets.append(fullSet) }
                let profileCore = Set(variant.tokens.filter { !brandTokens.contains($0) })
                if !profileCore.isEmpty && !sets.contains(profileCore) {
                    sets.append(profileCore)
                }
                for deviceSet in deviceSets {
                    for profileSet in sets {
                        let score = scoreTokenSets(device: deviceSet, profile: profileSet) - variant.penalty
                        if score <= 0 { continue }
                        if score > bestScore {
                            bestScore = score
                            top = [entry.profile]
                            topIds = [entry.profile.id]
                        } else if score == bestScore && !topIds.contains(entry.profile.id) {
                            top.append(entry.profile)
                            topIds.insert(entry.profile.id)
                        }
                    }
                }
            }
        }

        if bestScore <= 0 {
            return HeadphoneDeviceMatch(profile: nil, candidates: [])
        }
        // Equal best scores usually mean the OS name omits the generation or
        // variant (e.g. "AirPods" could be gen 1, 2 or 3). Let the user pick
        // rather than silently applying a different model's curve.
        if top.count == 1 {
            return HeadphoneDeviceMatch(profile: top[0], candidates: [])
        }
        return HeadphoneDeviceMatch(profile: nil, candidates: top)
    }

    private static func compactSearchText(_ value: String) -> String {
        var text = stripDiacriticsAndLowercase(value)
        text = replacing(possessiveRegex, in: text, with: "")
        let allowed = CharacterSet(charactersIn: "abcdefghijklmnopqrstuvwxyz0123456789")
        return String(String.UnicodeScalarView(text.unicodeScalars.filter { allowed.contains($0) }))
    }

    static func filter(query: String) -> [HeadphoneProfile] {
        filter(query: query, entries: searchEntries)
    }

    static func filter(query: String, profiles: [HeadphoneProfile]) -> [HeadphoneProfile] {
        let entries = profiles.map { profile in
            (profile, compactSearchText("\(profile.name) \(profile.type)"))
        }
        return filter(query: query, entries: entries)
    }

    private static func filter(
        query: String,
        entries: [(profile: HeadphoneProfile, haystack: String)]
    ) -> [HeadphoneProfile] {
        let terms = query
            .split(whereSeparator: \.isWhitespace)
            .map { compactSearchText(String($0)) }
            .filter { !$0.isEmpty }
        if terms.isEmpty { return entries.map(\.profile) }
        return entries.compactMap { entry in
            terms.allSatisfy { entry.haystack.contains($0) } ? entry.profile : nil
        }
    }
}
