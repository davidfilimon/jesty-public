import AVFoundation
import Foundation

struct AudioOutputDevice: Equatable {
    let id: String?
    let name: String
}

struct DeviceEqualizerProfile: Codable, Equatable {
    var equalizer: EqualizerSettings
    var headphone: HeadphoneCorrectionSettings

    static let `default` = DeviceEqualizerProfile(
        equalizer: .default,
        headphone: .default
    )
}

/// Shared equalizer state for the settings screen and playback. The active
/// output device selects its own persisted profile; every change is written to
/// UserDefaults and mirrored into the lock-protected runtime snapshot read by
/// the audio tap.
@MainActor
final class EqualizerStore: ObservableObject {
    static let shared = EqualizerStore()

    private static let devicesKey = "jesty-equalizer-devices"
    private static let customPresetsKey = "jesty-equalizer-custom-presets"
    private static let fallbackKey = "__global__"

    @Published private(set) var equalizer: EqualizerSettings = .default
    @Published private(set) var headphone: HeadphoneCorrectionSettings = .default
    @Published private(set) var customPresets: [CustomEqualizerPreset] = []
    @Published private(set) var output: AudioOutputDevice?
    @Published private(set) var detectedProfile: HeadphoneProfile?
    @Published private(set) var detectedCandidates: [HeadphoneProfile] = []

    private let defaults = UserDefaults.standard
    private var devices: [String: DeviceEqualizerProfile] = [:]
    private var currentStorageKey: String?
    private var routeObserver: NSObjectProtocol?
    private var presetSequence = 0

    private init() {
        loadPersistedState()
        routeObserver = NotificationCenter.default.addObserver(
            forName: AVAudioSession.routeChangeNotification,
            object: nil,
            queue: .main
        ) { [weak self] _ in
            Task { @MainActor [weak self] in
                self?.refreshOutput()
            }
        }
        refreshOutput()
    }

    deinit {
        if let routeObserver {
            NotificationCenter.default.removeObserver(routeObserver)
        }
    }

    // MARK: - Output device profiles

    static func outputDeviceKey(_ output: AudioOutputDevice?) -> String? {
        guard let output else { return nil }
        let id = output.id?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        if !id.isEmpty { return "id:\(id)" }
        let name = output.name.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        return name.isEmpty ? nil : "name:\(name)"
    }

    /// Reads the current audio route and switches to that device's profile when
    /// it changes. Safe to call from the settings screen as well as the route
    /// change notification.
    func refreshOutput() {
        let measured = currentAudioOutput()
        let key = Self.outputDeviceKey(measured) ?? Self.fallbackKey
        guard measured != output || key != currentStorageKey else { return }

        output = measured
        currentStorageKey = key
        let profile = loadOrCreateProfile(forKey: key)
        equalizer = profile.equalizer
        headphone = profile.headphone

        let match: HeadphoneDeviceMatch
        if let measured {
            match = HeadphoneMatcher.match(deviceName: measured.name)
        } else {
            match = HeadphoneDeviceMatch(profile: nil, candidates: [])
        }
        detectedProfile = match.profile
        detectedCandidates = match.candidates
        applyAutoMatch(match)
        updateRuntimeSnapshot()
    }

    private func currentAudioOutput() -> AudioOutputDevice? {
        let outputs = AVAudioSession.sharedInstance().currentRoute.outputs
        guard let port = outputs.first else { return nil }
        let name = port.portName.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !name.isEmpty else { return nil }
        let uid = port.uid.trimmingCharacters(in: .whitespacesAndNewlines)
        return AudioOutputDevice(id: uid.isEmpty ? nil : uid, name: name)
    }

    private func loadOrCreateProfile(forKey key: String) -> DeviceEqualizerProfile {
        if let existing = devices[key] {
            return existing
        }
        let profile = DeviceEqualizerProfile.default
        devices[key] = profile
        saveDevices()
        return profile
    }

    private func persistCurrentProfile() {
        guard let key = currentStorageKey else { return }
        devices[key] = DeviceEqualizerProfile(equalizer: equalizer, headphone: headphone)
        saveDevices()
    }

    private func applyAutoMatch(_ match: HeadphoneDeviceMatch) {
        guard output != nil else { return }
        guard headphone.profileSource != .manual else { return }
        if let detected = match.profile {
            guard headphone.profileId != detected.id else { return }
            var next = headphone
            next.profileId = detected.id
            next.profileSource = .auto
            headphone = HeadphoneCorrectionSettings.normalize(next)
            persistCurrentProfile()
        } else if headphone.profileId != nil && headphone.profileSource == .auto {
            // A concrete output with no matching model (built-in speakers,
            // generic USB) must not keep applying the previous headphones' curve.
            var next = headphone
            next.profileId = nil
            next.profileSource = .auto
            headphone = HeadphoneCorrectionSettings.normalize(next)
            persistCurrentProfile()
        }
    }

    // MARK: - Settings updates

    var headphoneProfile: HeadphoneProfile? {
        guard let id = headphone.profileId else { return nil }
        return HeadphoneProfiles.byId[id]
    }

    func updateEqualizer(_ transform: (inout EqualizerSettings) -> Void) {
        var next = equalizer
        transform(&next)
        next = EqualizerSettings.normalize(next)
        guard next != equalizer else { return }
        equalizer = next
        persistCurrentProfile()
        updateRuntimeSnapshot()
    }

    func updateHeadphone(_ transform: (inout HeadphoneCorrectionSettings) -> Void) {
        var next = headphone
        transform(&next)
        next = HeadphoneCorrectionSettings.normalize(next)
        guard next != headphone else { return }
        headphone = next
        persistCurrentProfile()
        updateRuntimeSnapshot()
    }

    // MARK: - Custom presets (global, stored separately from devices)

    func saveCustomPreset(name: String, gains: [Double], preampDb: Double) -> CustomPresetSaveResult {
        let trimmed = String(
            name
                .trimmingCharacters(in: .whitespacesAndNewlines)
                .prefix(EqualizerConstants.customPresetNameLimit)
        )
        if trimmed.isEmpty { return .emptyName }
        if EqualizerPresets.isBuiltInName(trimmed) { return .builtInName }

        let normalizedGains = (0..<EqualizerConstants.bandCount).map { index in
            EqualizerNormalization.gain(gains.indices.contains(index) ? gains[index] : nil)
        }
        let normalizedPreamp = EqualizerNormalization.preamp(preampDb)

        var presets = customPresets
        if let index = presets.firstIndex(where: { $0.name.lowercased() == trimmed.lowercased() }) {
            let existingId = presets[index].id
            presets[index] = CustomEqualizerPreset(
                id: existingId,
                name: trimmed,
                gains: normalizedGains,
                preampDb: normalizedPreamp
            )
            customPresets = Self.sortCustomPresets(presets)
            saveCustomPresets()
            return .success(existingId)
        }

        var id: String
        repeat {
            presetSequence += 1
            let stamp = String(Int(Date().timeIntervalSince1970 * 1000), radix: 36)
            id = "custom-\(stamp)-\(presetSequence)"
        } while presets.contains { $0.id == id }
        presets.append(
            CustomEqualizerPreset(
                id: id,
                name: trimmed,
                gains: normalizedGains,
                preampDb: normalizedPreamp
            )
        )
        customPresets = Self.sortCustomPresets(presets)
        saveCustomPresets()
        return .success(id)
    }

    func deleteCustomPreset(id: String) {
        guard customPresets.contains(where: { $0.id == id }) else { return }
        customPresets.removeAll { $0.id == id }
        saveCustomPresets()
    }

    // MARK: - Runtime snapshot

    private func updateRuntimeSnapshot() {
        if headphone.enabled, let profile = headphoneProfile {
            let gains = (0..<EqualizerConstants.bandCount).map { index in
                profile.gains.indices.contains(index) ? profile.gains[index] : 0
            }
            EqualizerRuntime.shared.update(
                enabled: true,
                gains: gains,
                preampDb: profile.preampDb
            )
        } else if equalizer.enabled {
            EqualizerRuntime.shared.update(
                enabled: true,
                gains: equalizer.gains,
                preampDb: equalizer.preampDb
            )
        } else {
            EqualizerRuntime.shared.update(
                enabled: false,
                gains: Array(repeating: 0, count: EqualizerConstants.bandCount),
                preampDb: 0
            )
        }
    }

    // MARK: - Persistence

    private func loadPersistedState() {
        if let data = defaults.data(forKey: Self.devicesKey),
           let decoded = try? JSONDecoder().decode([String: DeviceEqualizerProfile].self, from: data) {
            devices = decoded
        }
        if let data = defaults.data(forKey: Self.customPresetsKey),
           let decoded = try? JSONDecoder().decode([CustomEqualizerPreset].self, from: data) {
            customPresets = Self.normalizeLoadedCustomPresets(decoded)
        }
    }

    private func saveDevices() {
        do {
            let data = try JSONEncoder().encode(devices)
            defaults.set(data, forKey: Self.devicesKey)
        } catch {
            // UserDefaults refuses only in rare storage failures; keep the
            // change for this session rather than breaking playback.
        }
    }

    private func saveCustomPresets() {
        do {
            let data = try JSONEncoder().encode(customPresets)
            defaults.set(data, forKey: Self.customPresetsKey)
        } catch {
            // See saveDevices.
        }
    }

    private static func sortCustomPresets(_ presets: [CustomEqualizerPreset]) -> [CustomEqualizerPreset] {
        presets.sorted { $0.name.localizedCaseInsensitiveCompare($1.name) == .orderedAscending }
    }

    private static func normalizeLoadedCustomPresets(
        _ presets: [CustomEqualizerPreset]
    ) -> [CustomEqualizerPreset] {
        var seen = Set<String>()
        var result: [CustomEqualizerPreset] = []
        for preset in presets {
            guard !preset.id.isEmpty, !preset.name.isEmpty else { continue }
            guard seen.insert(preset.id).inserted else { continue }
            result.append(preset)
        }
        return sortCustomPresets(result)
    }
}
