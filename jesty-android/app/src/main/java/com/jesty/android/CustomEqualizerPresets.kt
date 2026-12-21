package com.jesty.android

import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.buildJsonArray
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put
import java.util.concurrent.atomic.AtomicLong

const val CUSTOM_EQUALIZER_PRESETS_KEY = "jesty-equalizer-custom-presets"
const val MAX_CUSTOM_PRESET_NAME_LENGTH = 40

data class CustomEqualizerPreset(
    val id: String,
    val name: String,
    val gains: List<Double>,
    val preampDb: Double,
)

private val presetSequence = AtomicLong(0)
private val customPresetJson = Json { ignoreUnknownKeys = true }

private fun createPresetId(): String {
    val sequence = presetSequence.incrementAndGet()
    return "custom-${System.currentTimeMillis().toString(36)}-$sequence"
}

fun customPresetValue(id: String): String = "$CUSTOM_PRESET_PREFIX$id"

fun customPresetIdFromValue(value: String): String? =
    if (value.startsWith(CUSTOM_PRESET_PREFIX)) value.removePrefix(CUSTOM_PRESET_PREFIX) else null

private fun normalizeCustomPreset(value: JsonElement?): CustomEqualizerPreset? {
    val obj = value as? JsonObject ?: return null
    val id = jsonString(obj["id"])?.trim().orEmpty()
    val name = jsonString(obj["name"])?.trim()?.take(MAX_CUSTOM_PRESET_NAME_LENGTH).orEmpty()
    if (id.isEmpty() || name.isEmpty()) return null
    val rawGains = obj["gains"] as? JsonArray
    val gains = EQ_BAND_FREQUENCIES.indices.map { index ->
        normalizeEqualizerGain(rawGains?.let { jsonDouble(it.getOrNull(index)) })
    }
    return CustomEqualizerPreset(
        id = id,
        name = name,
        gains = gains,
        preampDb = normalizeEqualizerPreamp(jsonDouble(obj["preampDb"])),
    )
}

fun normalizeCustomEqualizerPresets(value: JsonElement?): List<CustomEqualizerPreset> {
    val array = value as? JsonArray ?: return emptyList()
    val seen = HashSet<String>()
    val presets = ArrayList<CustomEqualizerPreset>()
    for (item in array) {
        val preset = normalizeCustomPreset(item) ?: continue
        if (!seen.add(preset.id)) continue
        presets.add(preset)
    }
    return presets.sortedWith(
        Comparator { left, right ->
            val primary = left.name.compareTo(right.name, ignoreCase = true)
            if (primary != 0) primary else left.name.compareTo(right.name)
        },
    )
}

fun readCustomEqualizerPresets(storage: KeyValueStorage): List<CustomEqualizerPreset> {
    val raw = storage.getString(CUSTOM_EQUALIZER_PRESETS_KEY) ?: return emptyList()
    return try {
        normalizeCustomEqualizerPresets(customPresetJson.parseToJsonElement(raw))
    } catch (_: Exception) {
        emptyList()
    }
}

private fun customPresetToJson(preset: CustomEqualizerPreset): JsonObject = buildJsonObject {
    put("id", JsonPrimitive(preset.id))
    put("name", JsonPrimitive(preset.name))
    put(
        "gains",
        buildJsonArray {
            preset.gains.forEach { add(JsonPrimitive(it)) }
        },
    )
    put("preampDb", JsonPrimitive(preset.preampDb))
}

fun writeCustomEqualizerPresets(storage: KeyValueStorage, presets: List<CustomEqualizerPreset>) {
    val array = buildJsonArray {
        presets.forEach { preset ->
            add(
                customPresetToJson(
                    CustomEqualizerPreset(
                        id = preset.id.trim(),
                        name = preset.name.trim().take(MAX_CUSTOM_PRESET_NAME_LENGTH),
                        gains = EQ_BAND_FREQUENCIES.indices.map { index ->
                            normalizeEqualizerGain(preset.gains.getOrNull(index))
                        },
                        preampDb = normalizeEqualizerPreamp(preset.preampDb),
                    ),
                ),
            )
        }
    }
    // Reuse normalization so invalid/duplicate entries never reach storage.
    val normalized = normalizeCustomEqualizerPresets(array)
    val jsonArray = buildJsonArray {
        normalized.forEach { add(customPresetToJson(it)) }
    }
    storage.putString(
        CUSTOM_EQUALIZER_PRESETS_KEY,
        customPresetJson.encodeToString(JsonElement.serializer(), jsonArray),
    )
}

fun saveCustomEqualizerPreset(
    storage: KeyValueStorage,
    name: String,
    gains: List<Double>,
    preampDb: Double,
): String? {
    val trimmed = name.trim().take(MAX_CUSTOM_PRESET_NAME_LENGTH)
    if (trimmed.isEmpty()) return null
    if (isBuiltInPresetName(trimmed)) return null
    val presets = readCustomEqualizerPresets(storage).toMutableList()
    val normalizedGains = EQ_BAND_FREQUENCIES.indices.map { index ->
        normalizeEqualizerGain(gains.getOrNull(index))
    }
    val normalizedPreamp = normalizeEqualizerPreamp(preampDb)
    val existingIndex = presets.indexOfFirst { it.name.equals(trimmed, ignoreCase = true) }
    if (existingIndex >= 0) {
        val existing = presets[existingIndex]
        presets[existingIndex] = existing.copy(
            name = trimmed,
            gains = normalizedGains,
            preampDb = normalizedPreamp,
        )
        writeCustomEqualizerPresets(storage, presets)
        return existing.id
    }
    val id = createPresetId()
    presets.add(
        CustomEqualizerPreset(
            id = id,
            name = trimmed,
            gains = normalizedGains,
            preampDb = normalizedPreamp,
        ),
    )
    writeCustomEqualizerPresets(storage, presets)
    return id
}

fun deleteCustomEqualizerPreset(storage: KeyValueStorage, id: String) {
    val remaining = readCustomEqualizerPresets(storage).filter { it.id != id }
    writeCustomEqualizerPresets(storage, remaining)
}

fun isBuiltInPresetName(name: String): Boolean {
    val normalized = name.trim().lowercase()
    return equalizerPresets.any { it.label.lowercase() == normalized }
}

