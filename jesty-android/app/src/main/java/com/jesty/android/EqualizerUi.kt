package com.jesty.android

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.ArrowDropDown
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.OutlinedTextFieldDefaults
import androidx.compose.material3.Slider
import androidx.compose.material3.SliderDefaults
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.PathEffect
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.StrokeJoin
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.onSizeChanged
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.IntSize
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import kotlin.math.hypot
import kotlin.math.roundToInt

private const val HEADPHONE_RESULT_LIMIT = 60

@Composable
private fun eqFieldColors() = OutlinedTextFieldDefaults.colors(
    focusedContainerColor = JestyColors.Background,
    unfocusedContainerColor = JestyColors.Surface,
    focusedBorderColor = JestyColors.Accent,
    unfocusedBorderColor = JestyColors.Line,
    focusedTextColor = JestyColors.Text,
    unfocusedTextColor = JestyColors.Text,
    cursorColor = JestyColors.Accent,
    focusedLabelColor = JestyColors.Accent,
    unfocusedLabelColor = JestyColors.Secondary,
    focusedPlaceholderColor = JestyColors.Muted,
    unfocusedPlaceholderColor = JestyColors.Muted,
)

@Composable
private fun eqSwitchColors() = SwitchDefaults.colors(
    checkedThumbColor = Color.White,
    checkedTrackColor = JestyColors.Accent,
)

@Composable
private fun eqSliderColors() = SliderDefaults.colors(
    thumbColor = JestyColors.Text,
    activeTrackColor = JestyColors.Accent,
    inactiveTrackColor = JestyColors.Line,
)

@Composable
fun EqualizerSection() {
    val context = LocalContext.current
    var state by remember { mutableStateOf(EqualizerRuntime.state()) }

    LaunchedEffect(Unit) {
        EqualizerRuntime.initialize(context)
        EqualizerRuntime.refreshOutputDevice()
        state = EqualizerRuntime.state()
    }
    DisposableEffect(Unit) {
        val listener: () -> Unit = { state = EqualizerRuntime.state() }
        EqualizerRuntime.addListener(listener)
        state = EqualizerRuntime.state()
        onDispose { EqualizerRuntime.removeListener(listener) }
    }

    val settings = state.equalizer
    val headphoneSettings = state.headphone
    val selectedProfile = state.selectedProfile
    val detectedDevice = state.output?.name
    val detectedProfile = state.detectedProfile
    val detectedCandidates = state.detectedCandidates
    val customPresets = state.customPresets
    val catalog = state.catalog

    val activeProfile = if (headphoneSettings.enabled) selectedProfile else null
    val headphoneActive = activeProfile != null
    val enabled = settings.enabled || headphoneActive
    val controlsDisabled = !enabled || headphoneActive
    val activeGains = activeProfile?.gains ?: settings.gains
    val activePreamp = activeProfile?.preampDb ?: settings.preampDb
    val canToggleHeadphone = selectedProfile != null || headphoneSettings.enabled

    var headphoneQuery by remember { mutableStateOf("") }
    var presetFormOpen by remember { mutableStateOf(false) }
    var presetName by remember { mutableStateOf("") }
    var presetError by remember { mutableStateOf("") }
    var presetMenuOpen by remember { mutableStateOf(false) }

    val headphoneMatches = remember(headphoneQuery, catalog) { catalog.filter(headphoneQuery) }
    val visibleHeadphones = headphoneMatches.take(HEADPHONE_RESULT_LIMIT)

    val selectedCustomPreset = customPresets.firstOrNull {
        customPresetValue(it.id) == settings.preset
    }
    val staleCustomPreset = customPresetIdFromValue(settings.preset) != null &&
        selectedCustomPreset == null
    val graphicPresetValue = if (staleCustomPreset) "custom" else settings.preset
    val options = if (activeProfile != null) {
        listOf("headphone" to "Headphone: ${activeProfile.name}")
    } else {
        buildList {
            equalizerPresets.forEach { add(it.id to it.label) }
            customPresets.forEach { add(customPresetValue(it.id) to it.name) }
            if (graphicPresetValue == "custom") add("custom" to "Custom")
        }
    }
    val presetValue = if (headphoneActive) "headphone" else graphicPresetValue
    val presetLabel = options.firstOrNull { it.first == presetValue }?.second
        ?: options.firstOrNull()?.second
        ?: "Flat"

    fun selectPreset(value: String) {
        if (headphoneActive) return
        val customId = customPresetIdFromValue(value)
        if (customId != null) {
            val preset = customPresets.firstOrNull { it.id == customId } ?: return
            EqualizerRuntime.updateEqualizer {
                it.copy(
                    preset = customPresetValue(preset.id),
                    gains = preset.gains.toList(),
                    preampDb = preset.preampDb,
                )
            }
            return
        }
        val preset = equalizerPresetById(value) ?: return
        EqualizerRuntime.updateEqualizer {
            it.copy(
                preset = preset.id,
                gains = preset.gains.toList(),
                preampDb = preset.preampDb,
            )
        }
    }

    fun changeEnabled(next: Boolean) {
        if (headphoneActive) return
        EqualizerRuntime.updateEqualizer { it.copy(enabled = next) }
    }

    fun changeHeadphoneEnabled(next: Boolean) {
        if (next && selectedProfile == null) return
        EqualizerRuntime.updateHeadphone { it.copy(enabled = next) }
        if (next) EqualizerRuntime.updateEqualizer { it.copy(enabled = true) }
    }

    fun chooseHeadphone(profile: HeadphoneProfile) {
        EqualizerRuntime.updateHeadphone {
            it.copy(
                profileId = profile.id,
                profileSource = HeadphoneProfileSource.MANUAL,
            )
        }
    }

    fun applyDetectedHeadphone(profile: HeadphoneProfile) {
        EqualizerRuntime.updateHeadphone {
            it.copy(
                profileId = profile.id,
                profileSource = HeadphoneProfileSource.AUTO,
            )
        }
    }

    fun changeBand(index: Int, value: Double) {
        if (controlsDisabled) return
        val rounded = value.coerceIn(-EQ_GAIN_LIMIT, EQ_GAIN_LIMIT)
        if (settings.gains.getOrNull(index) == rounded) return
        val gains = settings.gains.toMutableList()
        while (gains.size < EQ_BAND_FREQUENCIES.size) gains.add(0.0)
        gains[index] = rounded
        EqualizerRuntime.updateEqualizer { it.copy(gains = gains, preset = "custom") }
    }

    fun changePreamp(value: Double) {
        if (controlsDisabled) return
        val rounded = value.coerceIn(EQ_PREAMP_MIN, 0.0)
        if (settings.preampDb == rounded) return
        EqualizerRuntime.updateEqualizer { it.copy(preampDb = rounded, preset = "custom") }
    }

    fun reset() {
        if (controlsDisabled) return
        val flat = equalizerPresetById("flat") ?: return
        EqualizerRuntime.updateEqualizer {
            it.copy(
                enabled = settings.enabled,
                preset = flat.id,
                gains = flat.gains.toList(),
                preampDb = flat.preampDb,
            )
        }
    }

    fun openPresetForm() {
        if (headphoneActive) return
        presetName = selectedCustomPreset?.name ?: ""
        presetError = ""
        presetFormOpen = true
    }

    fun submitPresetForm() {
        if (headphoneActive) return
        val name = presetName.trim()
        if (name.isEmpty()) {
            presetError = "Give the preset a name."
            return
        }
        if (isBuiltInPresetName(name)) {
            presetError = "That name is used by a built-in preset."
            return
        }
        val id = EqualizerRuntime.saveCustomPreset(name, settings.gains, settings.preampDb)
        if (id == null) {
            presetError = "Could not save this preset."
            return
        }
        EqualizerRuntime.updateEqualizer { it.copy(preset = customPresetValue(id)) }
        presetFormOpen = false
        presetName = ""
        presetError = ""
    }

    fun removeSelectedCustomPreset() {
        val preset = selectedCustomPreset ?: return
        EqualizerRuntime.deleteCustomPreset(preset.id)
        EqualizerRuntime.updateEqualizer { it.copy(preset = "custom") }
    }

    val alreadyFlat = !headphoneActive && settings.preset == "flat" && settings.preampDb == 0.0

    ProfileSectionBlock("Equalizer") {
        Text(
            text = "Shape the tone of playback on this device. Each audio output keeps its own curve and headphone profile. Internet radio and crossfades use the same audio path.",
            color = JestyColors.Secondary,
            fontSize = 12.sp,
        )
        Row(
            modifier = Modifier.fillMaxWidth(),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Column(Modifier.weight(1f)) {
                Text(
                    "Enable equalizer",
                    color = if (headphoneActive) JestyColors.Muted else JestyColors.Text,
                    fontSize = 14.sp,
                )
                Text(
                    "Applies to music and internet radio.",
                    color = JestyColors.Secondary,
                    fontSize = 12.sp,
                )
            }
            Switch(
                checked = enabled,
                onCheckedChange = { changeEnabled(it) },
                enabled = !headphoneActive,
                colors = eqSwitchColors(),
            )
        }
        if (activeProfile != null) {
            Text(
                text = "Headphone correction is active — showing the measured curve for ${activeProfile.name}. Turn it off to use the graphic equalizer.",
                color = JestyColors.Secondary,
                fontSize = 12.sp,
            )
        }
    }

    ProfileSectionBlock("Headphone correction") {
        Text(
            text = "Use a measured correction curve for your headphones instead of the graphic equalizer. Profiles come from AutoEq (oratory1990, Rtings).",
            color = JestyColors.Secondary,
            fontSize = 12.sp,
        )
        Row(
            modifier = Modifier.fillMaxWidth(),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Text(
                "Use headphone correction",
                color = if (canToggleHeadphone) JestyColors.Text else JestyColors.Muted,
                fontSize = 14.sp,
                modifier = Modifier.weight(1f),
            )
            Switch(
                checked = headphoneSettings.enabled,
                onCheckedChange = { changeHeadphoneEnabled(it) },
                enabled = canToggleHeadphone,
                colors = eqSwitchColors(),
            )
        }
        if (!canToggleHeadphone) {
            Text(
                text = if (detectedDevice != null && detectedProfile == null) {
                    "The current output name did not uniquely match a profile. Choose your headphones below, then flip this switch to compare."
                } else {
                    "Choose your headphones below, or connect them so they can be detected automatically, then flip this switch to compare."
                },
                color = JestyColors.Muted,
                fontSize = 12.sp,
            )
        }

        Row(
            modifier = Modifier.fillMaxWidth(),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Text(
                text = "Current output: ${detectedDevice ?: "not detected"}",
                color = JestyColors.Secondary,
                fontSize = 12.sp,
                modifier = Modifier.weight(1f),
            )
            if (detectedProfile != null && detectedProfile.id != headphoneSettings.profileId) {
                TextButton(onClick = { applyDetectedHeadphone(detectedProfile) }) {
                    Text(
                        text = "Use ${detectedProfile.name}",
                        color = JestyColors.Accent,
                        fontSize = 12.sp,
                        fontWeight = FontWeight.SemiBold,
                    )
                }
            }
        }

        if (detectedCandidates.isNotEmpty()) {
            Text(
                text = "Possible matches for this output:",
                color = JestyColors.Secondary,
                fontSize = 12.sp,
            )
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .horizontalScroll(rememberScrollState()),
                horizontalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                detectedCandidates.take(8).forEach { profile ->
                    PillButton(
                        text = profile.name,
                        onClick = { chooseHeadphone(profile) },
                        secondary = true,
                    )
                }
            }
        }

        OutlinedTextField(
            value = headphoneQuery,
            onValueChange = { headphoneQuery = it },
            modifier = Modifier.fillMaxWidth(),
            label = { Text("Search headphones") },
            placeholder = {
                Text("Search ${catalog.profiles.size} models…", color = JestyColors.Muted)
            },
            singleLine = true,
            colors = eqFieldColors(),
            shape = RoundedCornerShape(8.dp),
        )
        if (selectedProfile != null) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(
                    text = "Selected: ${selectedProfile.name}",
                    color = JestyColors.Secondary,
                    fontSize = 12.sp,
                    modifier = Modifier.weight(1f),
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
                Spacer(Modifier.width(8.dp))
                Text(
                    text = headphoneTypeLabel(selectedProfile.type).uppercase(),
                    color = JestyColors.Muted,
                    fontSize = 10.sp,
                    fontWeight = FontWeight.Medium,
                )
            }
        }
        Box(
            modifier = Modifier
                .fillMaxWidth()
                .height(220.dp)
                .clip(RoundedCornerShape(8.dp))
                .background(JestyColors.Surface),
        ) {
            LazyColumn(Modifier.fillMaxSize()) {
                items(visibleHeadphones, key = { it.id }) { profile ->
                    val selected = profile.id == headphoneSettings.profileId
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .background(
                                if (selected) JestyColors.Accent.copy(alpha = 0.16f)
                                else Color.Transparent,
                            )
                            .clickable { chooseHeadphone(profile) }
                            .padding(horizontal = 10.dp, vertical = 8.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Text(
                            text = profile.name,
                            color = if (selected) JestyColors.Accent else JestyColors.Text,
                            fontSize = 13.sp,
                            modifier = Modifier.weight(1f),
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                        )
                        Spacer(Modifier.width(8.dp))
                        Text(
                            text = headphoneTypeLabel(profile.type).uppercase(),
                            color = if (selected) JestyColors.Accent else JestyColors.Muted,
                            fontSize = 10.sp,
                            fontWeight = FontWeight.Medium,
                        )
                    }
                    HorizontalDivider(color = JestyColors.Line)
                }
            }
        }
        Text(
            text = when {
                headphoneMatches.isEmpty() -> "No headphones match that search."
                headphoneMatches.size > visibleHeadphones.size ->
                    "Showing ${visibleHeadphones.size} of ${headphoneMatches.size} — keep typing to narrow the list."
                else -> "${headphoneMatches.size} model${if (headphoneMatches.size == 1) "" else "s"}"
            },
            color = JestyColors.Muted,
            fontSize = 11.sp,
        )
    }

    ProfileSectionBlock("Graphic equalizer") {
        Row(
            modifier = Modifier.fillMaxWidth(),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Text(
                text = "Preset",
                color = if (controlsDisabled) JestyColors.Muted else JestyColors.Text,
                fontSize = 13.sp,
                fontWeight = FontWeight.Medium,
                modifier = Modifier.width(64.dp),
            )
            Box(Modifier.weight(1f)) {
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .clip(RoundedCornerShape(8.dp))
                        .background(
                            if (controlsDisabled) JestyColors.Background else JestyColors.Surface,
                        )
                        .clickable(enabled = !controlsDisabled) { presetMenuOpen = true }
                        .padding(horizontal = 12.dp, vertical = 10.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text(
                        text = presetLabel,
                        color = if (controlsDisabled) JestyColors.Muted else JestyColors.Text,
                        fontSize = 13.sp,
                        modifier = Modifier.weight(1f),
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                    )
                    Icon(
                        imageVector = Icons.Default.ArrowDropDown,
                        contentDescription = "Equalizer preset",
                        tint = if (controlsDisabled) JestyColors.Muted else JestyColors.Secondary,
                    )
                }
                DropdownMenu(
                    expanded = presetMenuOpen,
                    onDismissRequest = { presetMenuOpen = false },
                    containerColor = JestyColors.SurfaceElevated,
                ) {
                    options.forEach { (value, label) ->
                        DropdownMenuItem(
                            text = {
                                Text(
                                    text = label,
                                    color = if (value == presetValue) JestyColors.Accent else JestyColors.Text,
                                    fontSize = 13.sp,
                                )
                            },
                            onClick = {
                                presetMenuOpen = false
                                selectPreset(value)
                            },
                            enabled = !controlsDisabled,
                        )
                    }
                }
            }
        }
        if (selectedCustomPreset != null && !headphoneActive) {
            TextButton(onClick = { removeSelectedCustomPreset() }) {
                Text(
                    text = "Delete preset",
                    color = JestyColors.Accent,
                    fontSize = 12.sp,
                    fontWeight = FontWeight.SemiBold,
                )
            }
        }

        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Text(
                text = "Preamp",
                color = if (controlsDisabled) JestyColors.Muted else JestyColors.Text,
                fontSize = 13.sp,
                fontWeight = FontWeight.Medium,
            )
            Text(
                text = formatEqualizerGain(activePreamp),
                color = JestyColors.Secondary,
                fontSize = 13.sp,
            )
        }
        Slider(
            value = activePreamp.toFloat().coerceIn(EQ_PREAMP_MIN.toFloat(), 0f),
            onValueChange = { changePreamp((it * 2f).roundToInt() / 2.0) },
            valueRange = EQ_PREAMP_MIN.toFloat()..0f,
            enabled = !controlsDisabled,
            colors = eqSliderColors(),
        )
        Text(
            text = "Lower the preamp if boosted bands distort on loud tracks.",
            color = JestyColors.Muted,
            fontSize = 11.sp,
        )

        EqualizerCurveGraph(
            gains = activeGains,
            disabled = controlsDisabled,
            onChangeBand = { index, value -> changeBand(index, value) },
        )

        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.spacedBy(8.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            PillButton(
                text = "Reset to flat",
                onClick = { reset() },
                secondary = true,
                enabled = !controlsDisabled && !alreadyFlat,
            )
            if (!headphoneActive) {
                PillButton(
                    text = if (selectedCustomPreset != null) "Save preset" else "Save as preset",
                    onClick = { openPresetForm() },
                    secondary = true,
                )
            }
        }
        Text(
            text = if (headphoneActive) {
                "Headphone correction replaces the graphic curve while it is enabled."
            } else {
                "Drag points up or down (double-tap to flatten a band). Adjusting a band switches the preset to Custom."
            },
            color = JestyColors.Muted,
            fontSize = 11.sp,
        )

        if (presetFormOpen && !headphoneActive) {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                OutlinedTextField(
                    value = presetName,
                    onValueChange = {
                        presetName = it.take(MAX_CUSTOM_PRESET_NAME_LENGTH)
                        presetError = ""
                    },
                    modifier = Modifier.fillMaxWidth(),
                    label = { Text("Preset name") },
                    placeholder = { Text("Preset name", color = JestyColors.Muted) },
                    singleLine = true,
                    colors = eqFieldColors(),
                    shape = RoundedCornerShape(8.dp),
                )
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    PillButton(
                        text = "Save",
                        onClick = { submitPresetForm() },
                        enabled = presetName.trim().isNotEmpty(),
                    )
                    PillButton(
                        text = "Cancel",
                        onClick = {
                            presetFormOpen = false
                            presetError = ""
                        },
                        secondary = true,
                    )
                }
                if (presetError.isNotEmpty()) {
                    Text(
                        text = presetError,
                        color = JestyColors.Accent,
                        fontSize = 12.sp,
                    )
                }
            }
        }
    }
}

@Composable
private fun EqualizerCurveGraph(
    gains: List<Double>,
    disabled: Boolean,
    onChangeBand: (Int, Double) -> Unit,
) {
    val density = LocalDensity.current
    val graphHeight = 204.dp
    val padYDp = 22.dp
    val padYPx = with(density) { padYDp.toPx() }
    val tapSlopPx = with(density) { 12.dp.toPx() }
    val axisWidth = 34.dp
    val axisGap = 6.dp

    var draggingBand by remember { mutableStateOf<Int?>(null) }
    var canvasSize by remember { mutableStateOf(IntSize.Zero) }
    var lastTapBand by remember { mutableStateOf<Int?>(null) }
    var lastTapMs by remember { mutableStateOf(0L) }

    val currentOnChange by rememberUpdatedState(onChangeBand)
    val gridLevels = remember {
        listOf(
            EQ_GAIN_LIMIT,
            EQ_GAIN_LIMIT / 2.0,
            0.0,
            -EQ_GAIN_LIMIT / 2.0,
            -EQ_GAIN_LIMIT,
        )
    }

    fun gainAt(index: Int): Double = gains.getOrElse(index) { 0.0 }

    fun gainToY(gain: Double, height: Float): Float {
        val clamped = gain.coerceIn(-EQ_GAIN_LIMIT, EQ_GAIN_LIMIT)
        val ratio = ((EQ_GAIN_LIMIT - clamped) / (EQ_GAIN_LIMIT * 2.0)).toFloat()
        return padYPx + ratio * (height - padYPx * 2f).coerceAtLeast(1f)
    }

    fun yToGain(y: Float, height: Float): Double {
        val usable = (height - padYPx * 2f).coerceAtLeast(1f)
        val ratio = ((y - padYPx) / usable).coerceIn(0f, 1f)
        val raw = EQ_GAIN_LIMIT - ratio * (EQ_GAIN_LIMIT * 2.0)
        val snapped = (raw * 2.0).roundToInt() / 2.0
        val clamped = snapped.coerceIn(-EQ_GAIN_LIMIT, EQ_GAIN_LIMIT)
        return if (clamped == 0.0) 0.0 else clamped
    }

    fun bandIndexForX(x: Float, width: Float): Int {
        val count = EQ_BANDS.size
        if (count <= 1) return 0
        val padX = width / (count * 2f)
        val usable = (width - padX * 2f).coerceAtLeast(1f)
        val ratio = ((x - padX) / usable).coerceIn(0f, 1f)
        return (ratio * (count - 1)).roundToInt().coerceIn(0, count - 1)
    }

    Column(
        modifier = Modifier.fillMaxWidth(),
        verticalArrangement = Arrangement.spacedBy(6.dp),
    ) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .height(graphHeight)
                .alpha(if (disabled) 0.55f else 1f),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Column(
                modifier = Modifier
                    .width(axisWidth)
                    .fillMaxHeight()
                    .padding(vertical = 16.dp),
                verticalArrangement = Arrangement.SpaceBetween,
                horizontalAlignment = Alignment.End,
            ) {
                Text("+${EQ_GAIN_LIMIT.toInt()}", color = JestyColors.Muted, fontSize = 10.sp)
                Text("0", color = JestyColors.Muted, fontSize = 10.sp)
                Text("-${EQ_GAIN_LIMIT.toInt()}", color = JestyColors.Muted, fontSize = 10.sp)
            }

            Spacer(Modifier.width(axisGap))

            val shape = RoundedCornerShape(12.dp)
            Box(
                modifier = Modifier
                    .weight(1f)
                    .fillMaxHeight()
                    .clip(shape)
                    .background(
                        Brush.verticalGradient(
                            colors = listOf(JestyColors.SurfaceElevated, JestyColors.Surface),
                        ),
                    )
                    .border(1.dp, JestyColors.Line, shape)
                    .onSizeChanged { canvasSize = it }
                    .pointerInput(disabled) {
                        if (disabled) return@pointerInput
                        awaitEachGesture {
                            val down = awaitFirstDown(requireUnconsumed = false)
                            val w = size.width.toFloat().coerceAtLeast(1f)
                            val h = size.height.toFloat().coerceAtLeast(1f)
                            val band = bandIndexForX(down.position.x, w)
                            val startPos = down.position
                            var maxTravel = 0f
                            draggingBand = band
                            currentOnChange(band, yToGain(down.position.y, h))
                            down.consume()

                            while (true) {
                                val event = awaitPointerEvent()
                                val change = event.changes.firstOrNull { it.id == down.id }
                                    ?: event.changes.firstOrNull()
                                    ?: break
                                if (!change.pressed) {
                                    change.consume()
                                    break
                                }
                                val travel = hypot(
                                    change.position.x - startPos.x,
                                    change.position.y - startPos.y,
                                )
                                if (travel > maxTravel) maxTravel = travel
                                currentOnChange(band, yToGain(change.position.y, h))
                                change.consume()
                            }

                            val now = System.currentTimeMillis()
                            if (maxTravel < tapSlopPx) {
                                if (lastTapBand == band && now - lastTapMs < 350L) {
                                    currentOnChange(band, 0.0)
                                    lastTapBand = null
                                    lastTapMs = 0L
                                } else {
                                    lastTapBand = band
                                    lastTapMs = now
                                }
                            }
                            draggingBand = null
                        }
                    },
            ) {
                Canvas(modifier = Modifier.fillMaxSize()) {
                    val count = EQ_BANDS.size
                    val padX = size.width / (count * 2f)
                    val usableWidth = (size.width - padX * 2f).coerceAtLeast(1f)
                    val zeroY = gainToY(0.0, size.height)
                    val bottomY = size.height - padYPx
                    val dashPx = 4.dp.toPx()

                    gridLevels.forEach { db ->
                        val y = gainToY(db, size.height)
                        if (db == 0.0) {
                            drawLine(
                                color = JestyColors.Secondary.copy(alpha = 0.42f),
                                start = Offset(padX, y),
                                end = Offset(size.width - padX, y),
                                strokeWidth = 1.dp.toPx(),
                                pathEffect = PathEffect.dashPathEffect(floatArrayOf(dashPx, dashPx)),
                            )
                        } else {
                            drawLine(
                                color = JestyColors.Line.copy(alpha = 0.75f),
                                start = Offset(padX, y),
                                end = Offset(size.width - padX, y),
                                strokeWidth = 0.75.dp.toPx(),
                            )
                        }
                    }

                    val points = EQ_BANDS.map { band ->
                        val ratio = if (count > 1) band.index.toFloat() / (count - 1) else 0.5f
                        Offset(
                            x = padX + ratio * usableWidth,
                            y = gainToY(gainAt(band.index), size.height),
                        )
                    }

                    points.forEachIndexed { index, point ->
                        val isActive = draggingBand == index
                        drawLine(
                            color = if (isActive) {
                                JestyColors.Accent.copy(alpha = 0.35f)
                            } else {
                                JestyColors.Line.copy(alpha = 0.45f)
                            },
                            start = Offset(point.x, padYPx),
                            end = Offset(point.x, bottomY),
                            strokeWidth = if (isActive) 1.25.dp.toPx() else 0.75.dp.toPx(),
                        )
                        drawLine(
                            color = JestyColors.Accent.copy(alpha = 0.38f),
                            start = Offset(point.x, zeroY),
                            end = point,
                            strokeWidth = 1.5.dp.toPx(),
                        )
                    }

                    if (points.isNotEmpty()) {
                        val minY = padYPx
                        val maxY = bottomY.coerceAtLeast(padYPx)
                        val curvePath = Path().apply {
                            moveTo(points.first().x, points.first().y)
                            for (i in 0 until points.size - 1) {
                                val p0 = points[(i - 1).coerceAtLeast(0)]
                                val p1 = points[i]
                                val p2 = points[i + 1]
                                val p3 = points[(i + 2).coerceAtMost(points.size - 1)]
                                val cp1x = p1.x + (p2.x - p0.x) / 6f
                                val cp1y = (p1.y + (p2.y - p0.y) / 6f).coerceIn(minY, maxY)
                                val cp2x = p2.x - (p3.x - p1.x) / 6f
                                val cp2y = (p2.y - (p3.y - p1.y) / 6f).coerceIn(minY, maxY)
                                cubicTo(cp1x, cp1y, cp2x, cp2y, p2.x, p2.y)
                            }
                        }

                        val fillPath = Path().apply {
                            addPath(curvePath)
                            lineTo(points.last().x, bottomY)
                            lineTo(points.first().x, bottomY)
                            close()
                        }

                        drawPath(
                            path = fillPath,
                            brush = Brush.verticalGradient(
                                colors = listOf(
                                    JestyColors.Accent.copy(alpha = 0.34f),
                                    JestyColors.Accent.copy(alpha = 0.02f),
                                ),
                                startY = padYPx,
                                endY = bottomY,
                            ),
                        )

                        drawPath(
                            path = curvePath,
                            color = JestyColors.Accent,
                            style = Stroke(
                                width = 2.5.dp.toPx(),
                                cap = StrokeCap.Round,
                                join = StrokeJoin.Round,
                            ),
                        )
                    }

                    points.forEachIndexed { index, point ->
                        val isActive = draggingBand == index
                        if (isActive && !disabled) {
                            drawCircle(
                                color = JestyColors.Accent.copy(alpha = 0.24f),
                                radius = 11.dp.toPx(),
                                center = point,
                            )
                        }
                        val radius = if (isActive) 6.5.dp.toPx() else 5.5.dp.toPx()
                        drawCircle(
                            color = Color.White,
                            radius = radius,
                            center = point,
                        )
                        drawCircle(
                            color = JestyColors.Accent,
                            radius = radius,
                            center = point,
                            style = Stroke(width = 2.2.dp.toPx()),
                        )
                    }
                }

                val active = draggingBand
                if (active != null && !disabled && canvasSize.width > 0 && canvasSize.height > 0) {
                    val count = EQ_BANDS.size
                    val w = canvasSize.width.toFloat()
                    val h = canvasSize.height.toFloat()
                    val padX = w / (count * 2f)
                    val ratio = if (count > 1) active.toFloat() / (count - 1) else 0.5f
                    val pointX = padX + ratio * (w - padX * 2f)
                    val pointY = gainToY(gainAt(active), h)
                    val tooltipHalfWidth = with(density) { 30.dp.toPx() }
                    val tooltipOffsetY = with(density) { 32.dp.toPx() }
                    val clampedX = (pointX - tooltipHalfWidth)
                        .coerceIn(4f, (w - tooltipHalfWidth * 2f - 4f).coerceAtLeast(4f))
                    val clampedY = (pointY - tooltipOffsetY).coerceAtLeast(4f)

                    Box(
                        modifier = Modifier
                            .offset { IntOffset(clampedX.roundToInt(), clampedY.roundToInt()) }
                            .clip(CircleShape)
                            .background(JestyColors.Text)
                            .padding(horizontal = 7.dp, vertical = 2.dp),
                    ) {
                        Text(
                            text = formatEqualizerGain(gainAt(active)),
                            color = JestyColors.Background,
                            fontSize = 10.sp,
                            fontWeight = FontWeight.SemiBold,
                            maxLines = 1,
                        )
                    }
                }
            }
        }

        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(start = axisWidth + axisGap),
        ) {
            EQ_BANDS.forEach { band ->
                val gain = gainAt(band.index)
                val isActive = draggingBand == band.index
                Column(
                    modifier = Modifier.weight(1f),
                    horizontalAlignment = Alignment.CenterHorizontally,
                ) {
                    Text(
                        text = compactEqualizerFrequency(band.frequency),
                        color = when {
                            disabled -> JestyColors.Muted
                            isActive -> JestyColors.Accent
                            else -> JestyColors.Secondary
                        },
                        fontSize = 9.5.sp,
                        fontWeight = FontWeight.Medium,
                        maxLines = 1,
                        textAlign = TextAlign.Center,
                    )
                    Text(
                        text = compactEqualizerGain(gain),
                        color = if (isActive && !disabled) JestyColors.Accent else JestyColors.Muted,
                        fontSize = 9.5.sp,
                        fontWeight = if (isActive) FontWeight.SemiBold else FontWeight.Normal,
                        maxLines = 1,
                        textAlign = TextAlign.Center,
                    )
                }
            }
        }
    }
}

private fun compactEqualizerFrequency(frequency: Int): String =
    if (frequency >= 1000) "${frequency / 1000}k" else "$frequency"

private fun compactEqualizerGain(gain: Double): String {
    val normalized = if (gain == 0.0) 0.0 else gain
    val prefix = if (normalized > 0.0) "+" else ""
    return if (normalized == normalized.roundToInt().toDouble()) {
        "$prefix${normalized.toInt()}"
    } else {
        "$prefix$normalized"
    }
}
