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

            EqualizerCurveGraph(
                gains: activeGains,
                disabled: controlsDisabled,
                onChangeBand: { index, value in
                    changeBand(index, value)
                }
            )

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
                    : "Drag points up or down (double-tap to flatten a band). Adjusting a band switches the preset to Custom."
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

private struct EqualizerCurveGraph: View {
    let gains: [Double]
    let disabled: Bool
    let onChangeBand: (Int, Double) -> Void

    @State private var draggingBand: Int?
    @State private var lastTapBand: Int?
    @State private var lastTapDate: Date = .distantPast

    private let graphHeight: CGFloat = 204
    private let padY: CGFloat = 22
    private let axisWidth: CGFloat = 34
    private let gridSteps: [Double] = [
        EqualizerConstants.gainLimit,
        EqualizerConstants.gainLimit / 2,
        0,
        -EqualizerConstants.gainLimit / 2,
        -EqualizerConstants.gainLimit,
    ]

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack(alignment: .center, spacing: 6) {
                VStack(alignment: .trailing) {
                    Text("+\(Int(EqualizerConstants.gainLimit))")
                    Spacer()
                    Text("0")
                    Spacer()
                    Text("-\(Int(EqualizerConstants.gainLimit))")
                }
                .font(.system(size: 10, weight: .medium).monospacedDigit())
                .foregroundStyle(Theme.muted)
                .padding(.vertical, padY - 6)
                .frame(width: axisWidth, height: graphHeight, alignment: .trailing)

                GeometryReader { proxy in
                    let size = proxy.size
                    let points = bandPoints(in: size)
                    let zeroY = gainToY(0, height: size.height)

                    ZStack {
                        RoundedRectangle(cornerRadius: 12, style: .continuous)
                            .fill(
                                LinearGradient(
                                    colors: [Theme.surfaceElevated, Theme.surface],
                                    startPoint: .top,
                                    endPoint: .bottom
                                )
                            )

                        Canvas { context, canvasSize in
                            let padX = horizontalPadding(for: canvasSize.width)

                            for db in gridSteps {
                                let y = gainToY(db, height: canvasSize.height)
                                var line = Path()
                                line.move(to: CGPoint(x: padX, y: y))
                                line.addLine(to: CGPoint(x: canvasSize.width - padX, y: y))
                                if db == 0 {
                                    context.stroke(
                                        line,
                                        with: .color(Theme.secondary.opacity(0.4)),
                                        style: StrokeStyle(lineWidth: 1, dash: [4, 4])
                                    )
                                } else {
                                    context.stroke(
                                        line,
                                        with: .color(Theme.line.opacity(0.75)),
                                        lineWidth: 0.75
                                    )
                                }
                            }

                            for (index, point) in points.enumerated() {
                                let isActive = draggingBand == index
                                var guide = Path()
                                guide.move(to: CGPoint(x: point.x, y: padY))
                                guide.addLine(to: CGPoint(x: point.x, y: canvasSize.height - padY))
                                context.stroke(
                                    guide,
                                    with: .color(
                                        isActive
                                            ? Theme.accent.opacity(0.35)
                                            : Theme.line.opacity(0.45)
                                    ),
                                    lineWidth: isActive ? 1.25 : 0.75
                                )

                                var stem = Path()
                                stem.move(to: CGPoint(x: point.x, y: zeroY))
                                stem.addLine(to: point)
                                context.stroke(
                                    stem,
                                    with: .color(Theme.accent.opacity(0.38)),
                                    lineWidth: 1.5
                                )
                            }

                            let curve = smoothCurvePath(points: points, height: canvasSize.height)
                            if let first = points.first, let last = points.last {
                                var fillPath = curve
                                let bottomY = canvasSize.height - padY
                                fillPath.addLine(to: CGPoint(x: last.x, y: bottomY))
                                fillPath.addLine(to: CGPoint(x: first.x, y: bottomY))
                                fillPath.closeSubpath()
                                context.fill(
                                    fillPath,
                                    with: .linearGradient(
                                        Gradient(colors: [
                                            Theme.accent.opacity(0.32),
                                            Theme.accent.opacity(0.02),
                                        ]),
                                        startPoint: CGPoint(x: 0, y: padY),
                                        endPoint: CGPoint(x: 0, y: bottomY)
                                    )
                                )
                            }

                            context.stroke(
                                curve,
                                with: .color(Theme.accent),
                                style: StrokeStyle(lineWidth: 2.5, lineCap: .round, lineJoin: .round)
                            )

                            for (index, point) in points.enumerated() {
                                let isActive = draggingBand == index
                                if isActive && !disabled {
                                    let haloRadius: CGFloat = 11
                                    let haloRect = CGRect(
                                        x: point.x - haloRadius,
                                        y: point.y - haloRadius,
                                        width: haloRadius * 2,
                                        height: haloRadius * 2
                                    )
                                    context.fill(
                                        Path(ellipseIn: haloRect),
                                        with: .color(Theme.accent.opacity(0.24))
                                    )
                                }
                                let radius: CGFloat = isActive ? 6.5 : 5.5
                                let dotRect = CGRect(
                                    x: point.x - radius,
                                    y: point.y - radius,
                                    width: radius * 2,
                                    height: radius * 2
                                )
                                context.fill(Path(ellipseIn: dotRect), with: .color(.white))
                                context.stroke(
                                    Path(ellipseIn: dotRect),
                                    with: .color(Theme.accent),
                                    lineWidth: 2.2
                                )
                            }
                        }

                        if let active = draggingBand,
                           !disabled,
                           points.indices.contains(active) {
                            let point = points[active]
                            let gain = gainAt(active)
                            Text(formatEqualizerGain(gain))
                                .font(.system(size: 11, weight: .semibold).monospacedDigit())
                                .foregroundStyle(Theme.background)
                                .padding(.horizontal, 7)
                                .padding(.vertical, 3)
                                .background(Theme.text, in: Capsule())
                                .position(
                                    x: min(max(point.x, 30), max(30, size.width - 30)),
                                    y: max(14, point.y - 24)
                                )
                                .allowsHitTesting(false)
                        }
                    }
                    .clipShape(RoundedRectangle(cornerRadius: 12, style: .continuous))
                    .overlay(
                        RoundedRectangle(cornerRadius: 12, style: .continuous)
                            .stroke(Theme.line, lineWidth: 0.75)
                    )
                    .contentShape(Rectangle())
                    .gesture(
                        DragGesture(minimumDistance: 0)
                            .onChanged { value in
                                guard !disabled else { return }
                                let index: Int
                                if let locked = draggingBand {
                                    index = locked
                                } else {
                                    let picked = bandIndex(forX: value.startLocation.x, width: size.width)
                                    draggingBand = picked
                                    index = picked
                                }
                                let nextGain = yToGain(value.location.y, height: size.height)
                                if gainAt(index) != nextGain {
                                    onChangeBand(index, nextGain)
                                }
                            }
                            .onEnded { value in
                                defer { draggingBand = nil }
                                guard !disabled else { return }
                                let index = draggingBand
                                    ?? bandIndex(forX: value.startLocation.x, width: size.width)
                                let travel = hypot(
                                    value.translation.width,
                                    value.translation.height
                                )
                                let now = Date()
                                if travel < 8,
                                   lastTapBand == index,
                                   now.timeIntervalSince(lastTapDate) < 0.35 {
                                    onChangeBand(index, 0)
                                    lastTapBand = nil
                                    lastTapDate = .distantPast
                                } else if travel < 8 {
                                    lastTapBand = index
                                    lastTapDate = now
                                }
                            }
                    )
                }
                .frame(height: graphHeight)
            }
            .opacity(disabled ? 0.55 : 1)

            HStack(spacing: 0) {
                Spacer().frame(width: axisWidth + 6)
                ForEach(EqualizerBands.all) { band in
                    let gain = gainAt(band.index)
                    let isActive = draggingBand == band.index
                    VStack(spacing: 1) {
                        Text(compactFrequencyLabel(band.frequency))
                            .font(.system(size: 9.5, weight: .medium).monospacedDigit())
                            .foregroundStyle(
                                disabled
                                    ? Theme.muted
                                    : (isActive ? Theme.accent : Theme.secondary)
                            )
                            .lineLimit(1)
                            .minimumScaleFactor(0.75)
                        Text(compactGainLabel(gain))
                            .font(.system(size: 9.5, weight: isActive ? .semibold : .regular).monospacedDigit())
                            .foregroundStyle(isActive && !disabled ? Theme.accent : Theme.muted)
                            .lineLimit(1)
                            .minimumScaleFactor(0.75)
                    }
                    .frame(maxWidth: .infinity)
                }
            }
        }
        .accessibilityElement(children: .ignore)
        .accessibilityLabel("Equalizer curve")
        .accessibilityHint("Drag vertically on any frequency band to adjust gain, or double-tap to reset to 0 decibels.")
    }

    private func gainAt(_ index: Int) -> Double {
        gains.indices.contains(index) ? gains[index] : 0
    }

    private func horizontalPadding(for width: CGFloat) -> CGFloat {
        let count = CGFloat(max(1, EqualizerBands.all.count))
        return width / (count * 2)
    }

    private func bandPoints(in size: CGSize) -> [CGPoint] {
        let count = EqualizerBands.all.count
        let padX = horizontalPadding(for: size.width)
        let usableWidth = max(1, size.width - padX * 2)
        return EqualizerBands.all.map { band in
            let ratio = count > 1 ? CGFloat(band.index) / CGFloat(count - 1) : 0.5
            let x = padX + ratio * usableWidth
            let y = gainToY(gainAt(band.index), height: size.height)
            return CGPoint(x: x, y: y)
        }
    }

    private func gainToY(_ gain: Double, height: CGFloat) -> CGFloat {
        let limit = EqualizerConstants.gainLimit
        let clamped = min(max(gain, -limit), limit)
        let ratio = CGFloat((limit - clamped) / (limit * 2))
        return padY + ratio * max(1, height - padY * 2)
    }

    private func yToGain(_ y: CGFloat, height: CGFloat) -> Double {
        let limit = EqualizerConstants.gainLimit
        let usable = max(1, height - padY * 2)
        let ratio = min(max((y - padY) / usable, 0), 1)
        let raw = limit - Double(ratio) * (limit * 2)
        let snapped = (raw * 2).rounded() / 2
        let clamped = min(max(snapped, -limit), limit)
        return clamped == 0 ? 0 : clamped
    }

    private func bandIndex(forX x: CGFloat, width: CGFloat) -> Int {
        let count = EqualizerBands.all.count
        guard count > 1 else { return 0 }
        let padX = horizontalPadding(for: width)
        let usableWidth = max(1, width - padX * 2)
        let ratio = min(max((x - padX) / usableWidth, 0), 1)
        return Int((ratio * CGFloat(count - 1)).rounded())
    }

    private func smoothCurvePath(points: [CGPoint], height: CGFloat) -> Path {
        var path = Path()
        guard let first = points.first else { return path }
        path.move(to: first)
        guard points.count > 1 else { return path }

        let minY = padY
        let maxY = max(padY, height - padY)
        func clampY(_ value: CGFloat) -> CGFloat {
            min(max(value, minY), maxY)
        }

        for i in 0..<(points.count - 1) {
            let p0 = points[max(0, i - 1)]
            let p1 = points[i]
            let p2 = points[i + 1]
            let p3 = points[min(points.count - 1, i + 2)]
            let cp1 = CGPoint(
                x: p1.x + (p2.x - p0.x) / 6,
                y: clampY(p1.y + (p2.y - p0.y) / 6)
            )
            let cp2 = CGPoint(
                x: p2.x - (p3.x - p1.x) / 6,
                y: clampY(p2.y - (p3.y - p1.y) / 6)
            )
            path.addCurve(to: p2, control1: cp1, control2: cp2)
        }
        return path
    }

    private func compactFrequencyLabel(_ frequency: Double) -> String {
        if frequency >= 1000 {
            let khz = frequency / 1000
            return khz.rounded() == khz ? "\(Int(khz))k" : String(format: "%.1fk", khz)
        }
        return "\(Int(frequency))"
    }

    private func compactGainLabel(_ gain: Double) -> String {
        let normalized = gain == 0 ? 0 : gain
        let prefix = normalized > 0 ? "+" : ""
        if normalized.rounded() == normalized {
            return "\(prefix)\(Int(normalized))"
        }
        return "\(prefix)\(String(format: "%.1f", normalized))"
    }
}
