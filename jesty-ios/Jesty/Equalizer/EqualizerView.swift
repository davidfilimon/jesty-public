import SwiftUI

@MainActor
struct EqualizerView: View {
    private struct PresetOption: Identifiable {
        let value: String
        let label: String
        var id: String { value }
    }

    @ObservedObject private var store = EqualizerStore.shared

    @State private var headphoneQuery = ""
    @State private var presetFormOpen = false
    @State private var presetName = ""
    @State private var presetError = ""

    private static let headphoneResultLimit = 60

    // MARK: - Derived state

    private var headphoneProfile: HeadphoneProfile? {
        store.headphoneProfile
    }

    private var headphoneActive: Bool {
        store.headphone.enabled && headphoneProfile != nil
    }

    private var enabled: Bool {
        store.equalizer.enabled || headphoneActive
    }

    private var controlsDisabled: Bool {
        !enabled || headphoneActive
    }

    private var activeGains: [Double] {
        if headphoneActive, let headphoneProfile {
            return headphoneProfile.gains
        }
        return store.equalizer.gains
    }

    private var activePreamp: Double {
        if headphoneActive, let headphoneProfile {
            return headphoneProfile.preampDb
        }
        return store.equalizer.preampDb
    }

    private var canToggleHeadphone: Bool {
        headphoneProfile != nil || store.headphone.enabled
    }

    private var headphoneMatches: [HeadphoneProfile] {
        HeadphoneMatcher.filter(query: headphoneQuery)
    }

    private var visibleHeadphones: [HeadphoneProfile] {
        Array(headphoneMatches.prefix(Self.headphoneResultLimit))
    }

    private var selectedCustomPreset: CustomEqualizerPreset? {
        guard let id = customPresetId(from: store.equalizer.preset) else { return nil }
        return store.customPresets.first { $0.id == id }
    }

    private var staleCustomPreset: Bool {
        customPresetId(from: store.equalizer.preset) != nil && selectedCustomPreset == nil
    }

    private var graphicPresetValue: String {
        staleCustomPreset ? "custom" : store.equalizer.preset
    }

    private var presetValue: String {
        headphoneActive ? "headphone" : graphicPresetValue
    }

    private var presetOptions: [PresetOption] {
        if headphoneActive, let headphoneProfile {
            return [PresetOption(value: "headphone", label: "Headphone: \(headphoneProfile.name)")]
        }
        var options = EqualizerPresets.all.map {
            PresetOption(value: $0.id, label: $0.label)
        }
        options += store.customPresets.map {
            PresetOption(value: customPresetValue(for: $0.id), label: $0.name)
        }
        if graphicPresetValue == "custom" {
            options.append(PresetOption(value: "custom", label: "Custom"))
        }
        return options
    }

    private var presetLabel: String {
        presetOptions.first { $0.value == presetValue }?.label ?? "Custom"
    }

    private var alreadyFlat: Bool {
        !headphoneActive && store.equalizer.preset == "flat" && store.equalizer.preampDb == 0
    }

    // MARK: - Body

    var body: some View {
        JestySection("Equalizer") {
            VStack(alignment: .leading, spacing: 16) {
                Text("Shape the tone of your music. Each output device keeps its own curve and headphone profile on this phone.")
                    .font(.caption)
                    .foregroundStyle(Theme.secondary)
                    .fixedSize(horizontal: false, vertical: true)

                Toggle(
                    "Enable equalizer",
                    isOn: Binding(
                        get: { enabled },
                        set: { changeEnabled($0) }
                    )
                )
                .tint(Theme.accent)
                .disabled(headphoneActive)

                if headphoneActive, let headphoneProfile {
                    Text("Headphone correction is active — showing the measured curve for \(headphoneProfile.name). Turn it off to use the graphic equalizer.")
                        .font(.caption)
                        .foregroundStyle(Theme.secondary)
                        .padding(10)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .background(Theme.surface, in: RoundedRectangle(cornerRadius: 8, style: .continuous))
                        .overlay(
                            RoundedRectangle(cornerRadius: 8, style: .continuous)
                                .stroke(Theme.line, lineWidth: 0.5)
                        )
                }

                sectionDivider
                headphoneSection
                sectionDivider
                graphicSection
            }
            .frame(maxWidth: .infinity, alignment: .leading)
        }
        .onAppear {
            store.refreshOutput()
        }
    }

    private var sectionDivider: some View {
        Rectangle()
            .fill(Theme.line)
            .frame(height: 0.5)
    }

    // MARK: - Headphone correction

    private var headphoneSection: some View {
        VStack(alignment: .leading, spacing: 12) {
            VStack(alignment: .leading, spacing: 3) {
                Text("Headphone correction")
                    .font(.subheadline.weight(.semibold))
                    .foregroundStyle(Theme.text)
                Text("Use a measured correction curve for your headphones instead of the graphic equalizer. Profiles come from AutoEq (oratory1990 and Rtings measurements).")
                    .font(.caption)
                    .foregroundStyle(Theme.secondary)
                    .fixedSize(horizontal: false, vertical: true)
            }

            Toggle(
                "Use headphone correction",
                isOn: Binding(
                    get: { store.headphone.enabled },
                    set: { changeHeadphoneEnabled($0) }
                )
            )
            .tint(Theme.accent)
            .disabled(!canToggleHeadphone)

            if !canToggleHeadphone {
                Text(
                    store.output != nil && store.detectedProfile == nil
                        ? "The current output name did not uniquely match a profile. Choose your headphones below, then flip this switch to compare."
                        : "Choose your headphones below, or connect them so they can be detected automatically, then flip this switch to compare."
                )
                .font(.caption)
                .foregroundStyle(Theme.muted)
                .fixedSize(horizontal: false, vertical: true)
            }

            VStack(alignment: .leading, spacing: 6) {
                HStack(alignment: .firstTextBaseline, spacing: 6) {
                    Text("Current output:")
                        .font(.caption)
                        .foregroundStyle(Theme.secondary)
                    if let output = store.output {
                        Text(output.name)
                            .font(.caption.weight(.semibold))
                            .foregroundStyle(Theme.text)
                            .lineLimit(1)
                    } else {
                        Text("not detected")
                            .font(.caption)
                            .foregroundStyle(Theme.muted)
                    }
                }
                if let detected = store.detectedProfile,
                   detected.id != store.headphone.profileId {
                    Button("Use \(detected.name)") {
                        applyDetectedHeadphone(detected)
                    }
                    .font(.caption.weight(.semibold))
                    .foregroundStyle(Theme.accent)
                    .buttonStyle(.plain)
                }
            }

            if !store.detectedCandidates.isEmpty {
                VStack(alignment: .leading, spacing: 6) {
                    Text("Possible matches for this output:")
                        .font(.caption)
                        .foregroundStyle(Theme.secondary)
                    LazyVGrid(
                        columns: [GridItem(.adaptive(minimum: 120), spacing: 6)],
                        alignment: .leading,
                        spacing: 6
                    ) {
                        ForEach(Array(store.detectedCandidates.prefix(8))) { profile in
                            Button {
                                chooseHeadphone(profile)
                            } label: {
                                Text(profile.name)
                                    .font(.caption.weight(.medium))
                                    .foregroundStyle(Theme.text)
                                    .lineLimit(1)
                                    .padding(.horizontal, 9)
                                    .padding(.vertical, 5)
                                    .background(Theme.surfaceElevated, in: Capsule())
                                    .overlay(
                                        Capsule().stroke(Theme.line, lineWidth: 0.5)
                                    )
                            }
                            .buttonStyle(.plain)
                        }
                    }
                }
            }

            headphonePicker
        }
    }

    private var headphonePicker: some View {
        VStack(alignment: .leading, spacing: 8) {
            Text("Search headphones")
                .font(.caption.weight(.medium))
                .foregroundStyle(Theme.secondary)

            JestySearchField(
                placeholder: "Search \(HeadphoneProfiles.all.count) models…",
                text: $headphoneQuery
            )

            if let headphoneProfile {
                HStack(alignment: .firstTextBaseline, spacing: 8) {
                    Text("Selected:")
                        .font(.caption)
                        .foregroundStyle(Theme.secondary)
                    Text(headphoneProfile.name)
                        .font(.caption.weight(.semibold))
                        .foregroundStyle(Theme.text)
                        .lineLimit(2)
                    Spacer(minLength: 4)
                    Text(headphoneProfile.typeLabel)
                        .font(.caption2.weight(.semibold))
                        .foregroundStyle(Theme.muted)
                        .textCase(.uppercase)
                }
            }

            ScrollView {
                LazyVStack(spacing: 0) {
                    ForEach(visibleHeadphones) { profile in
                        let selected = profile.id == store.headphone.profileId
                        Button {
                            chooseHeadphone(profile)
                        } label: {
                            HStack(spacing: 10) {
                                Text(profile.name)
                                    .font(.footnote.weight(selected ? .semibold : .regular))
                                    .foregroundStyle(selected ? Theme.accent : Theme.text)
                                    .multilineTextAlignment(.leading)
                                Spacer(minLength: 8)
                                Text(profile.typeLabel)
                                    .font(.caption2.weight(.semibold))
                                    .foregroundStyle(selected ? Theme.accent : Theme.muted)
                                    .textCase(.uppercase)
                            }
                            .padding(.horizontal, 10)
                            .padding(.vertical, 8)
                            .frame(maxWidth: .infinity, alignment: .leading)
                            .background(selected ? Theme.accent.opacity(0.14) : Color.clear)
                        }
                        .buttonStyle(.plain)
                        Divider().overlay(Theme.line)
                    }
                }
            }
            .frame(maxHeight: 220)
            .background(Theme.surface, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
            .overlay(
                RoundedRectangle(cornerRadius: 10, style: .continuous)
                    .stroke(Theme.line, lineWidth: 0.5)
            )

            Text(headphoneCountText)
                .font(.caption2)
                .foregroundStyle(Theme.muted)
        }
    }

    private var headphoneCountText: String {
        if headphoneMatches.isEmpty {
            return "No headphones match that search."
        }
        if headphoneMatches.count > visibleHeadphones.count {
            return "Showing \(visibleHeadphones.count) of \(headphoneMatches.count) — keep typing to narrow the list."
        }
        let count = headphoneMatches.count
        return "\(count) model\(count == 1 ? "" : "s")"
    }

    // MARK: - Graphic equalizer

    private var graphicSection: some View {
        VStack(alignment: .leading, spacing: 14) {
            HStack(alignment: .center, spacing: 12) {
                Text("Preset")
                    .font(.subheadline.weight(.medium))
                    .foregroundStyle(Theme.text)
                Spacer(minLength: 4)
                presetMenu
            }

            if selectedCustomPreset != nil && !headphoneActive {
                Button("Delete preset") {
                    removeSelectedCustomPreset()
                }
                .font(.caption.weight(.semibold))
                .foregroundStyle(Theme.accent)
                .buttonStyle(.plain)
            }

            preampControl

            VStack(alignment: .leading, spacing: 10) {
                ForEach(EqualizerBands.all) { band in
                    bandRow(band)
                }
            }

            footerControls

            if presetFormOpen && !headphoneActive {
                presetForm
            }
        }
    }

    private var presetMenu: some View {
        Menu {
            ForEach(presetOptions) { option in
                Button {
                    selectPreset(option.value)
                } label: {
                    if option.value == presetValue {
                        Label(option.label, systemImage: "checkmark")
                    } else {
                        Text(option.label)
                    }
                }
            }
        } label: {
            HStack(spacing: 8) {
                Text(presetLabel)
                    .font(.subheadline.weight(.medium))
                    .foregroundStyle(controlsDisabled ? Theme.muted : Theme.text)
                    .lineLimit(1)
                Spacer(minLength: 4)
                Image(systemName: "chevron.up.chevron.down")
                    .font(.system(size: 11, weight: .semibold))
                    .foregroundStyle(Theme.muted)
            }
            .padding(.horizontal, 12)
            .frame(width: 190, height: 40)
            .background(Theme.surface, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
            .overlay(
                RoundedRectangle(cornerRadius: 10, style: .continuous)
                    .stroke(Theme.line, lineWidth: 0.5)
            )
        }
        .disabled(controlsDisabled)
    }

    private var preampControl: some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack {
                Text("Preamp")
                    .font(.subheadline.weight(.medium))
                    .foregroundStyle(controlsDisabled ? Theme.muted : Theme.text)
                Spacer()
                Text(formatEqualizerGain(activePreamp))
                    .font(.caption.weight(.medium))
                    .foregroundStyle(controlsDisabled ? Theme.muted : Theme.secondary)
                    .monospacedDigit()
            }
            Slider(
                value: Binding(
                    get: { max(EqualizerConstants.preampMin, activePreamp) },
                    set: { changePreamp($0) }
                ),
                in: EqualizerConstants.preampMin...0,
                step: 0.5
            )
            .tint(Theme.accent)
            .disabled(controlsDisabled)
            Text("Lower the preamp if boosted bands distort on loud tracks.")
                .font(.caption2)
                .foregroundStyle(Theme.muted)
        }
    }

    private func bandRow(_ band: EqualizerBand) -> some View {
        let gain = activeGains.indices.contains(band.index) ? activeGains[band.index] : 0
        return HStack(spacing: 12) {
            VStack(alignment: .leading, spacing: 1) {
                Text(band.label)
                    .font(.footnote.weight(.medium))
                    .foregroundStyle(controlsDisabled ? Theme.muted : Theme.text)
                Text(band.frequencyLabel)
                    .font(.caption2)
                    .foregroundStyle(Theme.muted)
                    .monospacedDigit()
            }
            .frame(width: 92, alignment: .leading)

            Slider(
                value: Binding(
                    get: {
                        activeGains.indices.contains(band.index) ? activeGains[band.index] : 0
                    },
                    set: { changeBand(band.index, $0) }
                ),
                in: (-EqualizerConstants.gainLimit)...EqualizerConstants.gainLimit,
                step: 0.5
            )
            .tint(Theme.accent)
            .disabled(controlsDisabled)

            Text(formatEqualizerGain(gain))
                .font(.caption.weight(.medium))
                .foregroundStyle(controlsDisabled ? Theme.muted : Theme.secondary)
                .monospacedDigit()
                .frame(width: 54, alignment: .trailing)
        }
    }

    private var footerControls: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack(spacing: 10) {
                JestyPillButton(
                    title: "Reset to flat",
                    kind: .secondary,
                    disabled: controlsDisabled || alreadyFlat
                ) {
                    resetToFlat()
                }
                if !headphoneActive {
                    JestyPillButton(
                        title: selectedCustomPreset != nil ? "Save preset" : "Save as preset",
                        kind: .secondary
                    ) {
                        openPresetForm()
                    }
                }
            }
            Text(
                headphoneActive
                    ? "Headphone correction replaces the graphic curve while it is enabled."
                    : "Adjusting a band switches the preset to Custom."
            )
            .font(.caption2)
            .foregroundStyle(Theme.muted)
        }
    }

    private var presetForm: some View {
        VStack(alignment: .leading, spacing: 10) {
            JestyField(
                label: "Preset name",
                placeholder: "Preset name",
                text: $presetName
            )
            HStack(spacing: 10) {
                JestyPillButton(
                    title: "Save",
                    kind: .secondary,
                    disabled: presetName.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
                ) {
                    submitPresetForm()
                }
                JestyPillButton(title: "Cancel", kind: .secondary) {
                    presetFormOpen = false
                    presetError = ""
                }
            }
            if !presetError.isEmpty {
                Text(presetError)
                    .font(.caption)
                    .foregroundStyle(.red)
            }
        }
        .onChange(of: presetName) { _, value in
            if value.count > EqualizerConstants.customPresetNameLimit {
                presetName = String(value.prefix(EqualizerConstants.customPresetNameLimit))
            }
            presetError = ""
        }
        .padding(12)
        .background(Theme.surface, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
        .overlay(
            RoundedRectangle(cornerRadius: 10, style: .continuous)
                .stroke(Theme.line, lineWidth: 0.5)
        )
    }

    // MARK: - Actions

    private func selectPreset(_ value: String) {
        guard !headphoneActive else { return }
        if let customId = customPresetId(from: value) {
            guard let preset = store.customPresets.first(where: { $0.id == customId }) else { return }
            store.updateEqualizer { settings in
                settings.preset = customPresetValue(for: preset.id)
                settings.gains = preset.gains
                settings.preampDb = preset.preampDb
            }
            return
        }
        guard let preset = EqualizerPresets.preset(id: value) else { return }
        store.updateEqualizer { settings in
            settings.preset = preset.id
            settings.gains = preset.gains
            settings.preampDb = preset.preampDb
        }
    }

    private func openPresetForm() {
        guard !headphoneActive else { return }
        presetName = selectedCustomPreset?.name ?? ""
        presetError = ""
        presetFormOpen = true
    }

    private func submitPresetForm() {
        let name = presetName.trimmingCharacters(in: .whitespacesAndNewlines)
        if name.isEmpty {
            presetError = "Give the preset a name."
            return
        }
        if EqualizerPresets.isBuiltInName(name) {
            presetError = "That name is used by a built-in preset."
            return
        }
        let result = store.saveCustomPreset(
            name: name,
            gains: store.equalizer.gains,
            preampDb: store.equalizer.preampDb
        )
        switch result {
        case .success(let id):
            store.updateEqualizer { settings in
                settings.preset = customPresetValue(for: id)
            }
            presetFormOpen = false
            presetName = ""
            presetError = ""
        case .emptyName:
            presetError = "Give the preset a name."
        case .builtInName:
            presetError = "That name is used by a built-in preset."
        }
    }

    private func removeSelectedCustomPreset() {
        guard let selectedCustomPreset else { return }
        store.deleteCustomPreset(id: selectedCustomPreset.id)
        store.updateEqualizer { settings in
            settings.preset = "custom"
        }
    }

    private func changeBand(_ index: Int, _ value: Double) {
        guard !controlsDisabled else { return }
        store.updateEqualizer { settings in
            var gains = settings.gains
            while gains.count < EqualizerConstants.bandCount {
                gains.append(0)
            }
            gains[index] = value
            settings.gains = gains
            settings.preset = "custom"
        }
    }

    private func changePreamp(_ value: Double) {
        guard !controlsDisabled else { return }
        store.updateEqualizer { settings in
            settings.preampDb = value
            settings.preset = "custom"
        }
    }

    private func changeEnabled(_ nextEnabled: Bool) {
        guard !headphoneActive else { return }
        store.updateEqualizer { settings in
            settings.enabled = nextEnabled
        }
    }

    private func changeHeadphoneEnabled(_ nextEnabled: Bool) {
        if nextEnabled && headphoneProfile == nil { return }
        store.updateHeadphone { settings in
            settings.enabled = nextEnabled
        }
        if nextEnabled {
            store.updateEqualizer { settings in
                settings.enabled = true
            }
        }
    }

    private func chooseHeadphone(_ profile: HeadphoneProfile) {
        store.updateHeadphone { settings in
            settings.profileId = profile.id
            settings.profileSource = .manual
        }
    }

    private func applyDetectedHeadphone(_ profile: HeadphoneProfile) {
        store.updateHeadphone { settings in
            settings.profileId = profile.id
            settings.profileSource = .auto
        }
    }

    private func resetToFlat() {
        guard !controlsDisabled else { return }
        guard let flat = EqualizerPresets.preset(id: "flat") else { return }
        store.updateEqualizer { settings in
            settings.preset = flat.id
            settings.gains = flat.gains
            settings.preampDb = flat.preampDb
        }
    }
}
