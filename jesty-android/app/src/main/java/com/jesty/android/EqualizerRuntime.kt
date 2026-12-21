package com.jesty.android

import android.content.Context
import android.content.SharedPreferences
import android.media.AudioDeviceCallback
import android.media.AudioDeviceInfo
import android.media.AudioManager
import android.os.Build
import android.os.Handler
import android.os.Looper
import java.util.concurrent.CopyOnWriteArraySet

class SharedPreferencesStorage(private val prefs: SharedPreferences) : KeyValueStorage {
    override fun getString(key: String): String? = prefs.getString(key, null)

    override fun putString(key: String, value: String) {
        prefs.edit().putString(key, value).apply()
    }
}

data class EqualizerUiState(
    val output: AudioOutputDevice? = null,
    val deviceKey: String? = null,
    val equalizer: EqualizerSettings = defaultEqualizerSettings(),
    val headphone: HeadphoneCorrectionSettings = HeadphoneCorrectionSettings(),
    val customPresets: List<CustomEqualizerPreset> = emptyList(),
    val detectedProfile: HeadphoneProfile? = null,
    val detectedCandidates: List<HeadphoneProfile> = emptyList(),
    val selectedProfile: HeadphoneProfile? = null,
    val catalog: HeadphoneProfileCatalog = HeadphoneProfileCatalog(emptyList()),
)

/**
 * Process-wide equalizer state shared by the UI, PlaybackService and the
 * Media3 AudioProcessor. Persists per-output device profiles in plain app
 * preferences (available before the UI is created) and exposes an immutable
 * DSP snapshot read on the audio thread without locking.
 */
object EqualizerRuntime {
    private const val PREFS_NAME = "jesty_equalizer"

    private val lock = Any()
    private val listeners = CopyOnWriteArraySet<() -> Unit>()
    private val mainHandler by lazy { Handler(Looper.getMainLooper()) }

    private var initialized = false
    private var appContext: Context? = null
    private var storage: KeyValueStorage? = null
    private var catalog: HeadphoneProfileCatalog = HeadphoneProfileCatalog(emptyList())
    private var outputDevice: AudioOutputDevice? = null
    private var deviceCallback: AudioDeviceCallback? = null
    private var callbackManager: AudioManager? = null

    @Volatile
    private var dspSnapshot: EqualizerDspConfig = flatDspConfig

    @Volatile
    private var uiSnapshot: EqualizerUiState? = null

    fun initialize(context: Context) {
        if (initialized) return
        var didInitialize = false
        synchronized(lock) {
            if (!initialized) {
                val app = context.applicationContext
                appContext = app
                HeadphoneProfileStore.initialize(app)
                catalog = HeadphoneProfileStore.catalog()
                val prefs = app.getSharedPreferences(PREFS_NAME, Context.MODE_PRIVATE)
                storage = SharedPreferencesStorage(prefs)
                registerAudioDeviceCallback(app)
                applyDeviceLocked(detectOutputDevice(app))
                initialized = true
                didInitialize = true
            }
        }
        if (didInitialize) notifyListeners()
    }

    fun state(): EqualizerUiState =
        uiSnapshot ?: EqualizerUiState(catalog = catalog)

    fun dspConfig(): EqualizerDspConfig = dspSnapshot

    fun addListener(listener: () -> Unit) {
        listeners.add(listener)
    }

    fun removeListener(listener: () -> Unit) {
        listeners.remove(listener)
    }

    /** Re-checks the active output device; safe to call from the UI on open. */
    fun refreshOutputDevice() {
        var changed = false
        synchronized(lock) {
            if (!initialized) return
            val app = appContext ?: return
            val next = detectOutputDevice(app)
            if (next == outputDevice) return
            applyDeviceLocked(next)
            changed = true
        }
        if (changed) notifyListeners()
    }

    fun updateEqualizer(transform: (EqualizerSettings) -> EqualizerSettings) {
        var changed = false
        synchronized(lock) {
            if (!initialized) return
            val store = storage ?: return
            val key = outputDeviceKey(outputDevice)
            val current = currentProfileLocked(store, key)
            val updated = current.copy(
                equalizer = normalizeEqualizerSettings(transform(current.equalizer)),
            )
            if (updated != current) {
                saveDeviceEqualizerProfile(store, key, updated, catalog)
                updateSnapshotLocked(outputDevice, key, updated)
                changed = true
            }
        }
        if (changed) notifyListeners()
    }

    fun updateHeadphone(transform: (HeadphoneCorrectionSettings) -> HeadphoneCorrectionSettings) {
        var changed = false
        synchronized(lock) {
            if (!initialized) return
            val store = storage ?: return
            val key = outputDeviceKey(outputDevice)
            val current = currentProfileLocked(store, key)
            val candidate = current.copy(
                headphone = normalizeHeadphoneCorrectionSettings(transform(current.headphone), catalog),
            )
            val auto = applyAutoHeadphoneMatch(candidate, outputDevice, catalog)
            val updated = auto.copy(
                // Turning correction on also enables the equalizer, matching the UI toggle.
                equalizer = normalizeEqualizerSettings(
                    if (auto.headphone.enabled) auto.equalizer.copy(enabled = true) else auto.equalizer,
                ),
                headphone = normalizeHeadphoneCorrectionSettings(auto.headphone, catalog),
            )
            if (updated != current) {
                saveDeviceEqualizerProfile(store, key, updated, catalog)
                updateSnapshotLocked(outputDevice, key, updated)
                changed = true
            }
        }
        if (changed) notifyListeners()
    }

    fun saveCustomPreset(name: String, gains: List<Double>, preampDb: Double): String? {
        var result: String? = null
        var changed = false
        synchronized(lock) {
            val store = storage
            if (store != null) {
                val id = saveCustomEqualizerPreset(store, name, gains, preampDb)
                if (id != null) {
                    refreshCustomPresetsLocked(store)
                    result = id
                    changed = true
                }
            }
        }
        if (changed) notifyListeners()
        return result
    }

    fun deleteCustomPreset(id: String) {
        var changed = false
        synchronized(lock) {
            val store = storage
            if (store != null) {
                deleteCustomEqualizerPreset(store, id)
                refreshCustomPresetsLocked(store)
                changed = true
            }
        }
        if (changed) notifyListeners()
    }

    private fun refreshCustomPresetsLocked(store: KeyValueStorage) {
        val current = uiSnapshot
        if (current != null) {
            uiSnapshot = current.copy(customPresets = readCustomEqualizerPresets(store))
        } else {
            val key = outputDeviceKey(outputDevice)
            val profile = currentProfileLocked(store, key)
            updateSnapshotLocked(outputDevice, key, profile)
        }
    }

    private fun currentProfileLocked(store: KeyValueStorage, key: String?): DeviceEqualizerProfile =
        if (key == null) {
            legacyEqualizerProfile(store, catalog)
        } else {
            ensureDeviceEqualizerProfile(store, key, catalog)
        }

    private fun applyDeviceLocked(detected: AudioOutputDevice?) {
        outputDevice = detected
        val key = outputDeviceKey(detected)
        val store = storage
        val base = if (store == null) {
            defaultDeviceProfile()
        } else {
            ensureDeviceEqualizerProfile(store, key, catalog)
        }
        val profile = if (detected != null) {
            val updated = applyAutoHeadphoneMatch(base, detected, catalog)
            if (store != null && updated != base) {
                saveDeviceEqualizerProfile(store, key, updated, catalog)
            }
            updated
        } else {
            base
        }
        updateSnapshotLocked(detected, key, profile)
    }

    private fun updateSnapshotLocked(
        output: AudioOutputDevice?,
        key: String?,
        profile: DeviceEqualizerProfile,
    ) {
        val store = storage
        val custom = if (store != null) readCustomEqualizerPresets(store) else emptyList()
        val match = if (output != null) {
            catalog.matchForDevice(output.name)
        } else {
            HeadphoneDeviceMatch(null, emptyList())
        }
        val selected = profile.headphone.profileId?.let { catalog.byId[it] }
        dspSnapshot = effectiveEqualizerDspConfig(profile.equalizer, profile.headphone, catalog)
        uiSnapshot = EqualizerUiState(
            output = output,
            deviceKey = key,
            equalizer = profile.equalizer,
            headphone = profile.headphone,
            customPresets = custom,
            detectedProfile = match.profile,
            detectedCandidates = match.candidates,
            selectedProfile = selected,
            catalog = catalog,
        )
    }

    private fun notifyListeners() {
        val current = listeners.toList()
        if (current.isEmpty()) return
        val dispatch = Runnable {
            for (listener in current) {
                try {
                    listener()
                } catch (_: Exception) {
                    // A listener must not break state updates for others.
                }
            }
        }
        if (Looper.myLooper() == Looper.getMainLooper()) {
            dispatch.run()
        } else {
            mainHandler.post(dispatch)
        }
    }

    private fun registerAudioDeviceCallback(context: Context) {
        try {
            val manager = context.getSystemService(Context.AUDIO_SERVICE) as? AudioManager ?: return
            val callback = object : AudioDeviceCallback() {
                override fun onAudioDevicesAdded(addedDevices: Array<out AudioDeviceInfo>?) {
                    refreshOutputDevice()
                }

                override fun onAudioDevicesRemoved(removedDevices: Array<out AudioDeviceInfo>?) {
                    refreshOutputDevice()
                }
            }
            manager.registerAudioDeviceCallback(callback, Handler(Looper.getMainLooper()))
            deviceCallback = callback
            callbackManager = manager
        } catch (_: Exception) {
            // Detection is best effort; the UI still works with the fallback profile.
        }
    }

    internal fun detectOutputDevice(context: Context): AudioOutputDevice? {
        return try {
            val manager = context.getSystemService(Context.AUDIO_SERVICE) as? AudioManager ?: return null
            val devices = manager.getDevices(AudioManager.GET_DEVICES_OUTPUTS)
            if (devices.isEmpty()) return null
            val best = devices.withIndex()
                .minWithOrNull(
                    compareBy<IndexedValue<AudioDeviceInfo>> { outputPriority(it.value.type) }
                        .thenBy { it.index },
                )
                ?.value ?: return null
            val productName = best.productName?.toString()?.trim().orEmpty()
            val name = productName.ifEmpty { fallbackOutputName(best.type) }
            val address = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.P) {
                try {
                    best.address?.trim().orEmpty()
                } catch (_: Exception) {
                    ""
                }
            } else {
                ""
            }
            val id = address.ifEmpty { best.id.toString() }
            AudioOutputDevice(id = id, name = name)
        } catch (_: Exception) {
            null
        }
    }

    private fun outputPriority(type: Int): Int = when (type) {
        AudioDeviceInfo.TYPE_BLUETOOTH_A2DP,
        AudioDeviceInfo.TYPE_BLUETOOTH_SCO,
        AudioDeviceInfo.TYPE_BLE_HEADSET,
        AudioDeviceInfo.TYPE_BLE_SPEAKER,
        AudioDeviceInfo.TYPE_BLE_BROADCAST,
        AudioDeviceInfo.TYPE_HEARING_AID,
        -> 0
        AudioDeviceInfo.TYPE_WIRED_HEADSET,
        AudioDeviceInfo.TYPE_WIRED_HEADPHONES,
        AudioDeviceInfo.TYPE_USB_HEADSET,
        AudioDeviceInfo.TYPE_USB_DEVICE,
        AudioDeviceInfo.TYPE_USB_ACCESSORY,
        AudioDeviceInfo.TYPE_LINE_ANALOG,
        AudioDeviceInfo.TYPE_LINE_DIGITAL,
        AudioDeviceInfo.TYPE_AUX_LINE,
        AudioDeviceInfo.TYPE_HDMI,
        AudioDeviceInfo.TYPE_HDMI_ARC,
        AudioDeviceInfo.TYPE_HDMI_EARC,
        -> 1
        AudioDeviceInfo.TYPE_BUILTIN_SPEAKER,
        AudioDeviceInfo.TYPE_BUILTIN_SPEAKER_SAFE,
        -> 2
        AudioDeviceInfo.TYPE_BUILTIN_EARPIECE -> 3
        AudioDeviceInfo.TYPE_TELEPHONY -> 4
        else -> 5
    }

    private fun fallbackOutputName(type: Int): String = when (type) {
        AudioDeviceInfo.TYPE_BLUETOOTH_A2DP,
        AudioDeviceInfo.TYPE_BLUETOOTH_SCO,
        AudioDeviceInfo.TYPE_BLE_HEADSET,
        AudioDeviceInfo.TYPE_HEARING_AID,
        -> "Bluetooth headphones"
        AudioDeviceInfo.TYPE_BLE_SPEAKER,
        AudioDeviceInfo.TYPE_BLE_BROADCAST,
        -> "Bluetooth speaker"
        AudioDeviceInfo.TYPE_WIRED_HEADSET,
        AudioDeviceInfo.TYPE_WIRED_HEADPHONES,
        -> "Wired headphones"
        AudioDeviceInfo.TYPE_USB_HEADSET -> "USB headset"
        AudioDeviceInfo.TYPE_USB_DEVICE,
        AudioDeviceInfo.TYPE_USB_ACCESSORY,
        -> "USB audio"
        AudioDeviceInfo.TYPE_BUILTIN_SPEAKER,
        AudioDeviceInfo.TYPE_BUILTIN_SPEAKER_SAFE,
        -> "Built-in speaker"
        AudioDeviceInfo.TYPE_BUILTIN_EARPIECE -> "Built-in earpiece"
        else -> "Audio output"
    }
}
