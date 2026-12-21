import Foundation

enum EqualizerConstants {
    static let bandCount = 10
    static let gainLimit: Double = 12
    static let preampMin: Double = -12
    static let customPresetPrefix = "custom:"
    static let customPresetNameLimit = 40
}

/// Fixed 10-band graphic layout matching the desktop equalizer. The label is
/// the descriptive band name shown in the UI and the frequency label is the
/// technical hint beneath it.
struct EqualizerBand: Identifiable, Hashable {
    let index: Int
    let frequency: Double
    let label: String
    let frequencyLabel: String

    var id: Int { index }
}

enum EqualizerBands {
    static let frequencies: [Double] = [31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000]

    private static let names: [String] = [
        "Sub-bass",
        "Bass",
        "Upper bass",
        "Low mids",
        "Mids",
        "High mids",
        "Presence",
        "Clarity",
        "Brilliance",
        "Air",
    ]

    static let all: [EqualizerBand] = frequencies.enumerated().map { index, frequency in
        EqualizerBand(
            index: index,
            frequency: frequency,
            label: names[index],
            frequencyLabel: frequencyLabel(frequency)
        )
    }

    static func frequencyLabel(_ frequency: Double) -> String {
        if frequency >= 1000 {
            return "\(formatNumber(frequency / 1000)) kHz"
        }
        return "\(formatNumber(frequency)) Hz"
    }

    private static func formatNumber(_ value: Double) -> String {
        if value == value.rounded() {
            return String(Int(value))
        }
        return String(format: "%.1f", value)
    }
}

struct EqualizerPreset: Identifiable, Hashable {
    let id: String
    let label: String
    let gains: [Double]
    let preampDb: Double
}

enum EqualizerPresets {
    static let all: [EqualizerPreset] = [
        EqualizerPreset(
            id: "flat",
            label: "Flat",
            gains: [0, 0, 0, 0, 0, 0, 0, 0, 0, 0],
            preampDb: 0
        ),
        EqualizerPreset(
            id: "bassBoost",
            label: "Bass boost",
            gains: [5, 4, 3, 1.5, 0, 0, 0, 0, 0, 0],
            preampDb: -4
        ),
        EqualizerPreset(
            id: "bassCut",
            label: "Bass cut",
            gains: [-4, -3, -2, -1, 0, 0, 0, 0, 0, 0],
            preampDb: 0
        ),
        EqualizerPreset(
            id: "trebleBoost",
            label: "Treble boost",
            gains: [0, 0, 0, 0, 0, 0, 1, 2, 3, 4],
            preampDb: -3
        ),
        EqualizerPreset(
            id: "vocal",
            label: "Vocal",
            gains: [-2, -1, 0, 1, 3, 3, 2, 1, 0, 0],
            preampDb: -2
        ),
        EqualizerPreset(
            id: "rock",
            label: "Rock",
            gains: [3, 2.5, 1, -1, -1, 0.5, 1.5, 2.5, 3, 3],
            preampDb: -3
        ),
        EqualizerPreset(
            id: "jazz",
            label: "Jazz",
            gains: [3, 2, 1, 2, -1, -1, 0, 1, 2, 3],
            preampDb: -3
        ),
        EqualizerPreset(
            id: "electronic",
            label: "Electronic",
            gains: [4, 3, 1, 0, -1, 1, 2, 3, 4, 4],
            preampDb: -4
        ),
    ]

    static let byId: [String: EqualizerPreset] = Dictionary(
        uniqueKeysWithValues: all.map { ($0.id, $0) }
    )

    static func preset(id: String) -> EqualizerPreset? {
        byId[id]
    }

    static func isBuiltInName(_ name: String) -> Bool {
        let normalized = name.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        return all.contains { $0.label.lowercased() == normalized }
    }
}

enum EqualizerNormalization {
    static func roundHalf(_ value: Double) -> Double {
        let sign = value < 0 ? -1.0 : 1.0
        return sign * (abs(value) * 2).rounded() / 2
    }

    static func gain(_ value: Double?, fallback: Double = 0) -> Double {
        guard let value, value.isFinite else { return fallback }
        return min(EqualizerConstants.gainLimit, max(-EqualizerConstants.gainLimit, roundHalf(value)))
    }

    static func preamp(_ value: Double?, fallback: Double = 0) -> Double {
        guard let value, value.isFinite else { return fallback }
        return min(0, max(EqualizerConstants.preampMin, roundHalf(value)))
    }
}

struct EqualizerSettings: Codable, Equatable {
    var enabled: Bool
    var preset: String
    var gains: [Double]
    var preampDb: Double

    static let `default` = EqualizerSettings(
        enabled: false,
        preset: "flat",
        gains: Array(repeating: 0, count: EqualizerConstants.bandCount),
        preampDb: 0
    )

    init(enabled: Bool, preset: String, gains: [Double], preampDb: Double) {
        self.enabled = enabled
        self.preset = preset
        self.gains = gains
        self.preampDb = preampDb
    }

    init(from decoder: Decoder) throws {
        let container = try decoder.container(keyedBy: CodingKeys.self)
        let enabled = (try? container.decode(Bool.self, forKey: .enabled)) ?? false
        let preset = (try? container.decode(String.self, forKey: .preset)) ?? ""
        let gains = (try? container.decode([Double].self, forKey: .gains)) ?? []
        let preampDb = (try? container.decode(Double.self, forKey: .preampDb)) ?? 0
        self = EqualizerSettings.normalize(
            EqualizerSettings(enabled: enabled, preset: preset, gains: gains, preampDb: preampDb)
        )
    }

    /// Known built-in presets are authoritative so a stale or tampered stored
    /// curve cannot drift from the preset name shown in the UI.
    static func normalize(_ raw: EqualizerSettings) -> EqualizerSettings {
        if let preset = EqualizerPresets.byId[raw.preset] {
            return EqualizerSettings(
                enabled: raw.enabled,
                preset: preset.id,
                gains: preset.gains,
                preampDb: preset.preampDb
            )
        }

        let gains = (0..<EqualizerConstants.bandCount).map { index in
            EqualizerNormalization.gain(raw.gains.indices.contains(index) ? raw.gains[index] : nil)
        }
        let preampDb = EqualizerNormalization.preamp(raw.preampDb)
        let flat = gains.allSatisfy { $0 == 0 } && preampDb == 0
        let keepsCustomId = raw.preset == "custom" || raw.preset.hasPrefix(EqualizerConstants.customPresetPrefix)
        let preset: String
        if keepsCustomId {
            preset = raw.preset
        } else {
            preset = flat ? "flat" : "custom"
        }
        return EqualizerSettings(
            enabled: raw.enabled,
            preset: preset,
            gains: gains,
            preampDb: preampDb
        )
    }
}

struct CustomEqualizerPreset: Codable, Identifiable, Equatable {
    let id: String
    var name: String
    var gains: [Double]
    var preampDb: Double

    init(id: String, name: String, gains: [Double], preampDb: Double) {
        self.id = id
        self.name = name
        self.gains = gains
        self.preampDb = preampDb
    }

    init(from decoder: Decoder) throws {
        let container = try decoder.container(keyedBy: CodingKeys.self)
        let rawId = (try? container.decode(String.self, forKey: .id)) ?? ""
        let rawName = (try? container.decode(String.self, forKey: .name)) ?? ""
        let rawGains = (try? container.decode([Double].self, forKey: .gains)) ?? []
        let rawPreamp = (try? container.decode(Double.self, forKey: .preampDb)) ?? 0
        self.id = rawId.trimmingCharacters(in: .whitespacesAndNewlines)
        self.name = String(
            rawName
                .trimmingCharacters(in: .whitespacesAndNewlines)
                .prefix(EqualizerConstants.customPresetNameLimit)
        )
        self.gains = (0..<EqualizerConstants.bandCount).map { index in
            EqualizerNormalization.gain(rawGains.indices.contains(index) ? rawGains[index] : nil)
        }
        self.preampDb = EqualizerNormalization.preamp(rawPreamp)
    }
}

enum CustomPresetSaveResult: Equatable {
    case success(String)
    case emptyName
    case builtInName
}

func customPresetId(from value: String) -> String? {
    guard value.hasPrefix(EqualizerConstants.customPresetPrefix) else { return nil }
    return String(value.dropFirst(EqualizerConstants.customPresetPrefix.count))
}

func customPresetValue(for id: String) -> String {
    "\(EqualizerConstants.customPresetPrefix)\(id)"
}

func formatEqualizerGain(_ value: Double) -> String {
    let rounded = (value * 10).rounded() / 10
    guard abs(rounded) >= 0.05 else { return "0 dB" }
    let magnitude = abs(rounded)
    let text: String
    if magnitude == magnitude.rounded() {
        text = String(Int(magnitude))
    } else {
        text = String(format: "%.1f", magnitude)
    }
    return "\(rounded > 0 ? "+" : "-")\(text) dB"
}
