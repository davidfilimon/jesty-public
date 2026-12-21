package com.jesty.android

import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonNull
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put
import kotlinx.serialization.json.putJsonObject

const val EQUALIZER_DEVICES_KEY = "jesty-equalizer-devices"
const val HEADPHONE_CORRECTION_KEY = "jesty-headphone-correction"

enum class HeadphoneProfileSource(val value: String) {
    AUTO("auto"),
    MANUAL("manual"),
}

data class HeadphoneCorrectionSettings(
    val enabled: Boolean = false,
    val profileId: String? = null,
    val profileSource: HeadphoneProfileSource = HeadphoneProfileSource.AUTO,
)

data class AudioOutputDevice(
    val id: String?,
    val name: String,
)

data class DeviceEqualizerProfile(
    val equalizer: EqualizerSettings = EqualizerSettings(),
    val headphone: HeadphoneCorrectionSettings = HeadphoneCorrectionSettings(),
)

data class DeviceEqualizerStore(
    val migrated: Boolean = false,
    val devices: Map<String, DeviceEqualizerProfile> = emptyMap(),
)

fun defaultDeviceProfile(): DeviceEqualizerProfile = DeviceEqualizerProfile(
    equalizer = defaultEqualizerSettings(),
    headphone = HeadphoneCorrectionSettings(),
)

fun outputDeviceKey(output: AudioOutputDevice?): String? {
    if (output == null) return null
    val id = output.id?.trim().orEmpty()
    if (id.isNotEmpty()) return "id:$id"
    val name = output.name.trim().lowercase()
    return if (name.isNotEmpty()) "name:$name" else null
}

fun normalizeHeadphoneCorrectionSettings(
    enabled: Boolean = false,
    profileId: String? = null,
    profileSource: HeadphoneProfileSource = HeadphoneProfileSource.AUTO,
    catalog: HeadphoneProfileCatalog,
): HeadphoneCorrectionSettings {
    val validProfileId = profileId?.takeIf { catalog.contains(it) }
    return HeadphoneCorrectionSettings(
        // A removed/renamed profile must not leave the correction silently stuck on.
        enabled = validProfileId != null && enabled,
        profileId = validProfileId,
        profileSource = if (profileSource == HeadphoneProfileSource.MANUAL) {
            HeadphoneProfileSource.MANUAL
        } else {
            HeadphoneProfileSource.AUTO
        },
    )
}

fun normalizeHeadphoneCorrectionSettings(
    settings: HeadphoneCorrectionSettings,
    catalog: HeadphoneProfileCatalog,
): HeadphoneCorrectionSettings = normalizeHeadphoneCorrectionSettings(
    enabled = settings.enabled,
    profileId = settings.profileId,
    profileSource = settings.profileSource,
    catalog = catalog,
)

fun normalizeHeadphoneCorrectionSettings(
    raw: JsonElement?,
    catalog: HeadphoneProfileCatalog,
): HeadphoneCorrectionSettings {
    val obj = raw as? JsonObject ?: return HeadphoneCorrectionSettings()
    val profileId = jsonString(obj["profileId"])
    val enabled = jsonBoolean(obj["enabled"]) ?: false
    val source = if (jsonString(obj["profileSource"]) == "manual") {
        HeadphoneProfileSource.MANUAL
    } else {
        HeadphoneProfileSource.AUTO
    }
    return normalizeHeadphoneCorrectionSettings(
        enabled = enabled,
        profileId = profileId,
        profileSource = source,
        catalog = catalog,
    )
}

private val deviceJson = Json { ignoreUnknownKeys = true }

fun headphoneCorrectionSettingsToJson(settings: HeadphoneCorrectionSettings): JsonObject =
    buildJsonObject {
        put("enabled", JsonPrimitive(settings.enabled))
        put("profileId", settings.profileId?.let { JsonPrimitive(it) } ?: JsonNull)
        put("profileSource", JsonPrimitive(settings.profileSource.value))
    }

fun encodeHeadphoneCorrectionSettings(settings: HeadphoneCorrectionSettings): String =
    deviceJson.encodeToString(JsonElement.serializer(), headphoneCorrectionSettingsToJson(settings))

fun decodeHeadphoneCorrectionSettings(
    raw: String?,
    catalog: HeadphoneProfileCatalog,
): HeadphoneCorrectionSettings {
    if (raw.isNullOrBlank()) return HeadphoneCorrectionSettings()
    return try {
        normalizeHeadphoneCorrectionSettings(deviceJson.parseToJsonElement(raw), catalog)
    } catch (_: Exception) {
        HeadphoneCorrectionSettings()
    }
}

fun readHeadphoneCorrectionSettings(
    storage: KeyValueStorage,
    catalog: HeadphoneProfileCatalog,
): HeadphoneCorrectionSettings =
    decodeHeadphoneCorrectionSettings(storage.getString(HEADPHONE_CORRECTION_KEY), catalog)

fun writeHeadphoneCorrectionSettings(
    storage: KeyValueStorage,
    settings: HeadphoneCorrectionSettings,
    catalog: HeadphoneProfileCatalog,
) {
    val normalized = normalizeHeadphoneCorrectionSettings(settings, catalog)
    storage.putString(HEADPHONE_CORRECTION_KEY, encodeHeadphoneCorrectionSettings(normalized))
}

private fun deviceProfileToJson(profile: DeviceEqualizerProfile): JsonObject = buildJsonObject {
    put("equalizer", equalizerSettingsToJson(profile.equalizer))
    put("headphone", headphoneCorrectionSettingsToJson(profile.headphone))
}

private fun normalizeDeviceProfile(
    raw: JsonElement?,
    catalog: HeadphoneProfileCatalog,
): DeviceEqualizerProfile {
    val obj = raw as? JsonObject ?: return defaultDeviceProfile()
    return DeviceEqualizerProfile(
        equalizer = normalizeEqualizerSettings(obj["equalizer"]),
        headphone = normalizeHeadphoneCorrectionSettings(obj["headphone"], catalog),
    )
}

fun normalizeDeviceEqualizerStore(
    raw: JsonElement?,
    catalog: HeadphoneProfileCatalog,
): DeviceEqualizerStore {
    val obj = raw as? JsonObject ?: return DeviceEqualizerStore()
    val migrated = jsonBoolean(obj["migrated"]) == true
    val devices = LinkedHashMap<String, DeviceEqualizerProfile>()
    val rawDevices = obj["devices"] as? JsonObject
    if (rawDevices != null) {
        for ((key, value) in rawDevices) {
            if (key.isEmpty()) continue
            devices[key] = normalizeDeviceProfile(value, catalog)
        }
    }
    return DeviceEqualizerStore(migrated = migrated, devices = devices)
}

fun readDeviceEqualizerStore(
    storage: KeyValueStorage,
    catalog: HeadphoneProfileCatalog,
): DeviceEqualizerStore {
    val raw = storage.getString(EQUALIZER_DEVICES_KEY) ?: return DeviceEqualizerStore()
    return try {
        normalizeDeviceEqualizerStore(deviceJson.parseToJsonElement(raw), catalog)
    } catch (_: Exception) {
        DeviceEqualizerStore()
    }
}

fun writeDeviceEqualizerStore(storage: KeyValueStorage, store: DeviceEqualizerStore) {
    val root = buildJsonObject {
        put("migrated", JsonPrimitive(store.migrated))
        putJsonObject("devices") {
            for ((key, profile) in store.devices) {
                if (key.isEmpty()) continue
                put(key, deviceProfileToJson(profile))
            }
        }
    }
    storage.putString(
        EQUALIZER_DEVICES_KEY,
        deviceJson.encodeToString(JsonElement.serializer(), root),
    )
}

fun legacyEqualizerProfile(
    storage: KeyValueStorage,
    catalog: HeadphoneProfileCatalog,
): DeviceEqualizerProfile = DeviceEqualizerProfile(
    equalizer = readEqualizerSettings(storage),
    headphone = readHeadphoneCorrectionSettings(storage, catalog),
)

/**
 * Returns the stored profile, seeding the very first device from the legacy
 * global settings once so an existing setup survives the upgrade. Devices seen
 * later start from defaults instead of inheriting the headphones' curve.
 */
fun ensureDeviceEqualizerProfile(
    storage: KeyValueStorage,
    store: DeviceEqualizerStore,
    key: String,
    catalog: HeadphoneProfileCatalog,
): Pair<DeviceEqualizerStore, DeviceEqualizerProfile> {
    val existing = store.devices[key]
    if (existing != null) return store to existing
    val profile = if (store.migrated) defaultDeviceProfile() else legacyEqualizerProfile(storage, catalog)
    val updated = store.copy(
        migrated = true,
        devices = store.devices + (key to profile),
    )
    return updated to profile
}

fun readDeviceEqualizerProfile(
    storage: KeyValueStorage,
    key: String?,
    catalog: HeadphoneProfileCatalog,
): DeviceEqualizerProfile {
    if (key == null) return legacyEqualizerProfile(storage, catalog)
    val store = readDeviceEqualizerStore(storage, catalog)
    val existing = store.devices[key]
    if (existing != null) return existing
    return if (store.migrated) defaultDeviceProfile() else legacyEqualizerProfile(storage, catalog)
}

fun ensureDeviceEqualizerProfile(
    storage: KeyValueStorage,
    key: String?,
    catalog: HeadphoneProfileCatalog,
): DeviceEqualizerProfile {
    if (key == null) return legacyEqualizerProfile(storage, catalog)
    val store = readDeviceEqualizerStore(storage, catalog)
    val existed = store.devices.containsKey(key)
    val (updated, profile) = ensureDeviceEqualizerProfile(storage, store, key, catalog)
    if (!existed) writeDeviceEqualizerStore(storage, updated)
    return profile
}

fun saveDeviceEqualizerProfile(
    storage: KeyValueStorage,
    key: String?,
    profile: DeviceEqualizerProfile,
    catalog: HeadphoneProfileCatalog,
) {
    if (key == null) {
        writeEqualizerSettings(storage, profile.equalizer)
        writeHeadphoneCorrectionSettings(storage, profile.headphone, catalog)
        return
    }
    val store = readDeviceEqualizerStore(storage, catalog)
    val (ensuredStore, _) = ensureDeviceEqualizerProfile(storage, store, key, catalog)
    val updated = ensuredStore.copy(
        devices = ensuredStore.devices + (key to DeviceEqualizerProfile(
            equalizer = normalizeEqualizerSettings(profile.equalizer),
            headphone = normalizeHeadphoneCorrectionSettings(profile.headphone, catalog),
        )),
    )
    writeDeviceEqualizerStore(storage, updated)
}

fun updateEqualizerForDevice(
    storage: KeyValueStorage,
    key: String?,
    catalog: HeadphoneProfileCatalog,
    transform: (EqualizerSettings) -> EqualizerSettings,
): DeviceEqualizerProfile {
    val current = if (key == null) {
        legacyEqualizerProfile(storage, catalog)
    } else {
        ensureDeviceEqualizerProfile(storage, key, catalog)
    }
    val updated = current.copy(
        equalizer = normalizeEqualizerSettings(transform(current.equalizer)),
    )
    saveDeviceEqualizerProfile(storage, key, updated, catalog)
    return updated
}

fun updateHeadphoneForDevice(
    storage: KeyValueStorage,
    key: String?,
    catalog: HeadphoneProfileCatalog,
    transform: (HeadphoneCorrectionSettings) -> HeadphoneCorrectionSettings,
): DeviceEqualizerProfile {
    val current = if (key == null) {
        legacyEqualizerProfile(storage, catalog)
    } else {
        ensureDeviceEqualizerProfile(storage, key, catalog)
    }
    val updated = current.copy(
        headphone = normalizeHeadphoneCorrectionSettings(transform(current.headphone), catalog),
    )
    saveDeviceEqualizerProfile(storage, key, updated, catalog)
    return updated
}

/**
 * Effective curve sent to the DSP. Headphone correction replaces the graphic
 * curve while enabled with a valid profile; otherwise the graphic curve applies
 * only when enabled; otherwise flat.
 */
fun effectiveEqualizerDspConfig(
    equalizer: EqualizerSettings,
    headphone: HeadphoneCorrectionSettings,
    catalog: HeadphoneProfileCatalog,
): EqualizerDspConfig {
    if (headphone.enabled) {
        val profile = headphone.profileId?.let { catalog.byId[it] }
        if (profile != null) {
            return EqualizerDspConfig(
                gains = profile.gains,
                preampDb = profile.preampDb,
            )
        }
    }
    if (equalizer.enabled) {
        return EqualizerDspConfig(
            gains = equalizer.gains,
            preampDb = equalizer.preampDb,
        )
    }
    return flatDspConfig
}

/**
 * Applies the desktop auto-detection rules to a device profile: a unique match
 * only replaces an auto-selected profile, manual choices are never overwritten,
 * and a concrete unmatched output clears an auto-selected profile.
 */
fun applyAutoHeadphoneMatch(
    profile: DeviceEqualizerProfile,
    output: AudioOutputDevice?,
    catalog: HeadphoneProfileCatalog,
): DeviceEqualizerProfile {
    if (output == null) return profile
    if (profile.headphone.profileSource == HeadphoneProfileSource.MANUAL) return profile
    val match = catalog.matchForDevice(output.name)
    val detected = match.profile
    val updated = if (detected != null) {
        if (profile.headphone.profileId == detected.id) {
            profile
        } else {
            profile.copy(
                headphone = normalizeHeadphoneCorrectionSettings(
                    profile.headphone.copy(
                        profileId = detected.id,
                        profileSource = HeadphoneProfileSource.AUTO,
                    ),
                    catalog,
                ),
            )
        }
    } else if (profile.headphone.profileId != null &&
        profile.headphone.profileSource == HeadphoneProfileSource.AUTO
    ) {
        profile.copy(
            headphone = normalizeHeadphoneCorrectionSettings(
                profile.headphone.copy(profileId = null, profileSource = HeadphoneProfileSource.AUTO),
                catalog,
            ),
        )
    } else {
        profile
    }
    return updated
}

