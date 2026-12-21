package com.jesty.android

import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.buildJsonArray
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.doubleOrNull
import kotlinx.serialization.json.put
import java.util.Locale
import kotlin.math.abs
import kotlin.math.floor
import kotlin.math.pow

const val CUSTOM_PRESET_PREFIX = "custom:"
const val EQUALIZER_SETTINGS_KEY = "jesty-equalizer-settings"

val EQ_BAND_FREQUENCIES: List<Int> = listOf(31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000)
const val EQ_GAIN_LIMIT = 12.0
const val EQ_PREAMP_MIN = -12.0
const val EQ_BAND_Q = 1.41

private val bandNames = listOf(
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
)

fun equalizerFrequencyLabel(frequency: Int): String =
    if (frequency >= 1000) "${frequency / 1000} kHz" else "$frequency Hz"

data class EqualizerBand(
    val frequency: Int,
    val label: String,
    val frequencyLabel: String,
    val index: Int,
)

val EQ_BANDS: List<EqualizerBand> = EQ_BAND_FREQUENCIES.mapIndexed { index, frequency ->
    EqualizerBand(
        frequency = frequency,
        label = bandNames.getOrElse(index) { equalizerFrequencyLabel(frequency) },
        frequencyLabel = equalizerFrequencyLabel(frequency),
        index = index,
    )
}

data class EqualizerPreset(
    val id: String,
    val label: String,
    val gains: List<Double>,
    val preampDb: Double,
)

val equalizerPresets: List<EqualizerPreset> = listOf(
    EqualizerPreset("flat", "Flat", listOf(0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0), 0.0),
    EqualizerPreset("bassBoost", "Bass boost", listOf(5.0, 4.0, 3.0, 1.5, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0), -4.0),
    EqualizerPreset("bassCut", "Bass cut", listOf(-4.0, -3.0, -2.0, -1.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0), 0.0),
    EqualizerPreset("trebleBoost", "Treble boost", listOf(0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 1.0, 2.0, 3.0, 4.0), -3.0),
    EqualizerPreset("vocal", "Vocal", listOf(-2.0, -1.0, 0.0, 1.0, 3.0, 3.0, 2.0, 1.0, 0.0, 0.0), -2.0),
    EqualizerPreset("rock", "Rock", listOf(3.0, 2.5, 1.0, -1.0, -1.0, 0.5, 1.5, 2.5, 3.0, 3.0), -3.0),
    EqualizerPreset("jazz", "Jazz", listOf(3.0, 2.0, 1.0, 2.0, -1.0, -1.0, 0.0, 1.0, 2.0, 3.0), -3.0),
    EqualizerPreset("electronic", "Electronic", listOf(4.0, 3.0, 1.0, 0.0, -1.0, 1.0, 2.0, 3.0, 4.0, 4.0), -4.0),
)

fun flatGains(): List<Double> = List(EQ_BAND_FREQUENCIES.size) { 0.0 }

fun equalizerPresetById(id: String): EqualizerPreset? =
    equalizerPresets.firstOrNull { it.id == id }

fun isBuiltInPresetId(value: String): Boolean = equalizerPresetById(value) != null

data class EqualizerSettings(
    val enabled: Boolean = false,
    val preset: String = "flat",
    val gains: List<Double> = flatGains(),
    val preampDb: Double = 0.0,
)

val defaultEqualizerSettings: EqualizerSettings = EqualizerSettings()

fun defaultEqualizerSettings(): EqualizerSettings = EqualizerSettings(gains = flatGains())

private fun jsRound(value: Double): Double = floor(value + 0.5)

private fun roundHalf(value: Double): Double {
    val sign = when {
        value > 0.0 -> 1.0
        value < 0.0 -> -1.0
        else -> 0.0
    }
    return sign * (jsRound(abs(value) * 2.0) / 2.0)
}

fun normalizeEqualizerGain(value: Double?, fallback: Double = 0.0): Double {
    if (value == null || !value.isFinite()) return fallback
    return roundHalf(value).coerceIn(-EQ_GAIN_LIMIT, EQ_GAIN_LIMIT)
}

fun normalizeEqualizerPreamp(value: Double?, fallback: Double = 0.0): Double {
    if (value == null || !value.isFinite()) return fallback
    return roundHalf(value).coerceIn(EQ_PREAMP_MIN, 0.0)
}

/**
 * Normalizes a settings object. Known presets are authoritative: their curve
 * and preamp always come from the definition, so a stale or tampered stored
 * array cannot drift from the preset name shown in the UI.
 */
fun normalizeEqualizerSettings(
    enabled: Boolean = false,
    preset: String = "",
    gains: List<Double?>? = null,
    preampDb: Double? = null,
): EqualizerSettings {
    val presetDefinition = equalizerPresetById(preset)
    if (presetDefinition != null) {
        return EqualizerSettings(
            enabled = enabled,
            preset = presetDefinition.id,
            gains = presetDefinition.gains.toList(),
            preampDb = presetDefinition.preampDb,
        )
    }
    val normalizedGains = EQ_BAND_FREQUENCIES.indices.map { index ->
        normalizeEqualizerGain(gains?.getOrNull(index))
    }
    val normalizedPreamp = normalizeEqualizerPreamp(preampDb)
    val flat = normalizedGains.all { it == 0.0 } && normalizedPreamp == 0.0
    val keepsCustomId = preset == "custom" || preset.startsWith(CUSTOM_PRESET_PREFIX)
    val storedPreset = when {
        keepsCustomId -> preset
        flat -> "flat"
        else -> "custom"
    }
    return EqualizerSettings(
        enabled = enabled,
        preset = storedPreset,
        gains = normalizedGains,
        preampDb = normalizedPreamp,
    )
}

fun normalizeEqualizerSettings(settings: EqualizerSettings): EqualizerSettings =
    normalizeEqualizerSettings(
        enabled = settings.enabled,
        preset = settings.preset,
        gains = settings.gains,
        preampDb = settings.preampDb,
    )

fun normalizeEqualizerSettings(raw: JsonElement?): EqualizerSettings {
    val obj = raw as? JsonObject ?: return defaultEqualizerSettings()
    val enabled = jsonBoolean(obj["enabled"]) ?: false
    val preset = jsonString(obj["preset"]) ?: ""
    val rawGains = obj["gains"] as? JsonArray
    val gains: List<Double?>? = rawGains?.let { array ->
        EQ_BAND_FREQUENCIES.indices.map { index -> jsonDouble(array.getOrNull(index)) }
    }
    return normalizeEqualizerSettings(
        enabled = enabled,
        preset = preset,
        gains = gains,
        preampDb = jsonDouble(obj["preampDb"]),
    )
}

internal fun jsonString(element: JsonElement?): String? {
    val primitive = element as? JsonPrimitive ?: return null
    if (!primitive.isString) return null
    return primitive.content
}

internal fun jsonBoolean(element: JsonElement?): Boolean? {
    val primitive = element as? JsonPrimitive ?: return null
    if (primitive.isString) return null
    return primitive.booleanOrNull
}

internal fun jsonDouble(element: JsonElement?): Double? {
    val primitive = element as? JsonPrimitive ?: return null
    if (primitive.isString) return null
    if (primitive.booleanOrNull != null) return null
    val value = primitive.doubleOrNull ?: return null
    return value.takeIf { it.isFinite() }
}

private val storageJson = Json { ignoreUnknownKeys = true }

fun equalizerSettingsToJson(settings: EqualizerSettings): JsonObject = buildJsonObject {
    put("enabled", JsonPrimitive(settings.enabled))
    put("preset", JsonPrimitive(settings.preset))
    put(
        "gains",
        buildJsonArray {
            settings.gains.forEach { add(JsonPrimitive(it)) }
        },
    )
    put("preampDb", JsonPrimitive(settings.preampDb))
}

fun encodeEqualizerSettings(settings: EqualizerSettings): String =
    storageJson.encodeToString(JsonElement.serializer(), equalizerSettingsToJson(settings))

fun decodeEqualizerSettings(raw: String?): EqualizerSettings {
    if (raw.isNullOrBlank()) return defaultEqualizerSettings()
    return try {
        normalizeEqualizerSettings(storageJson.parseToJsonElement(raw))
    } catch (_: Exception) {
        defaultEqualizerSettings()
    }
}

interface KeyValueStorage {
    fun getString(key: String): String?
    fun putString(key: String, value: String)
}

fun readEqualizerSettings(storage: KeyValueStorage): EqualizerSettings =
    decodeEqualizerSettings(storage.getString(EQUALIZER_SETTINGS_KEY))

fun writeEqualizerSettings(storage: KeyValueStorage, settings: EqualizerSettings) {
    val normalized = normalizeEqualizerSettings(settings)
    storage.putString(EQUALIZER_SETTINGS_KEY, encodeEqualizerSettings(normalized))
}

fun formatEqualizerGain(value: Double): String {
    val rounded = jsRound(value * 10.0) / 10.0
    if (abs(rounded) < 0.05) return "0 dB"
    val number = if (rounded == rounded.toLong().toDouble()) {
        rounded.toLong().toString()
    } else {
        String.format(Locale.US, "%.1f", rounded).trimEnd('0').trimEnd('.')
    }
    return "${if (rounded > 0.0) "+" else ""}$number dB"
}

data class SliderFill(val start: Double, val end: Double)

/** Maps a ±12 dB band gain to the accent-filled segment of a horizontal slider. */
fun bandFillPercent(gain: Double): SliderFill {
    val percent = ((gain.coerceIn(-EQ_GAIN_LIMIT, EQ_GAIN_LIMIT) + EQ_GAIN_LIMIT)
        / (EQ_GAIN_LIMIT * 2.0)) * 100.0
    return if (gain >= 0.0) SliderFill(50.0, percent) else SliderFill(percent, 50.0)
}

fun preampFillPercent(preampDb: Double): Double =
    ((preampDb.coerceIn(EQ_PREAMP_MIN, 0.0) - EQ_PREAMP_MIN) / -EQ_PREAMP_MIN) * 100.0

/** Effective curve sent to the audio processor. */
data class EqualizerDspConfig(
    val gains: List<Double>,
    val preampDb: Double,
) {
    val isFlat: Boolean
        get() = preampDb == 0.0 && gains.all { it == 0.0 }
}

val flatDspConfig = EqualizerDspConfig(flatGains(), 0.0)

fun preampLinear(preampDb: Double): Double = 10.0.pow(preampDb / 20.0)
