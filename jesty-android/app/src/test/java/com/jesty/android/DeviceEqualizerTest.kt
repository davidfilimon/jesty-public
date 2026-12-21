package com.jesty.android

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class DeviceEqualizerTest {
    private val catalog = loadTestHeadphoneCatalog()

    @Test
    fun keysDevicesByStableIdFirstAndFallsBackToName() {
        assertNull(outputDeviceKey(null))
        assertEquals("id:uid-1", outputDeviceKey(AudioOutputDevice("uid-1", "AirPods")))
        assertEquals("name:airpods pro", outputDeviceKey(AudioOutputDevice(null, " AirPods Pro ")))
        assertNull(outputDeviceKey(AudioOutputDevice("", "   ")))
    }

    @Test
    fun seedsFirstDeviceFromLegacyAndKeepsLaterDevicesSeparate() {
        val storage = MemoryStorage()
        writeEqualizerSettings(
            storage,
            EqualizerSettings(
                enabled = true,
                preset = "rock",
                gains = listOf(3.0, 2.5, 1.0, -1.0, -1.0, 0.5, 1.5, 2.5, 3.0, 3.0),
                preampDb = -3.0,
            ),
        )
        writeHeadphoneCorrectionSettings(
            storage,
            HeadphoneCorrectionSettings(
                enabled = false,
                profileId = "oratory1990-over-ear-sony-wh-1000xm5",
                profileSource = HeadphoneProfileSource.AUTO,
            ),
            catalog,
        )

        updateEqualizerForDevice(storage, "id:headphones", catalog) {
            it.copy(preset = "custom", gains = List(10) { 1.0 })
        }
        val first = readDeviceEqualizerProfile(storage, "id:headphones", catalog)
        assertTrue(first.equalizer.enabled)
        assertEquals("custom", first.equalizer.preset)
        assertEquals(List(10) { 1.0 }, first.equalizer.gains)
        assertEquals("oratory1990-over-ear-sony-wh-1000xm5", first.headphone.profileId)

        val second = readDeviceEqualizerProfile(storage, "id:speakers", catalog)
        assertEquals(defaultEqualizerSettings(), second.equalizer)
        assertEquals(HeadphoneCorrectionSettings(), second.headphone)

        updateHeadphoneForDevice(storage, "id:speakers", catalog) {
            it.copy(
                profileId = "oratory1990-over-ear-sennheiser-hd-650",
                profileSource = HeadphoneProfileSource.MANUAL,
            )
        }
        assertEquals(
            "oratory1990-over-ear-sennheiser-hd-650",
            readDeviceEqualizerProfile(storage, "id:speakers", catalog).headphone.profileId,
        )
        assertEquals(
            "oratory1990-over-ear-sony-wh-1000xm5",
            readDeviceEqualizerProfile(storage, "id:headphones", catalog).headphone.profileId,
        )
    }

    @Test
    fun keepsUsingLegacyKeysWhenNoOutputDeviceDetected() {
        val storage = MemoryStorage()
        updateEqualizerForDevice(storage, null, catalog) { it.copy(enabled = true) }
        updateHeadphoneForDevice(storage, null, catalog) {
            it.copy(
                enabled = true,
                profileId = "oratory1990-over-ear-sennheiser-hd-650",
            )
        }
        assertTrue(readEqualizerSettings(storage).enabled)
        assertEquals(
            HeadphoneCorrectionSettings(
                enabled = true,
                profileId = "oratory1990-over-ear-sennheiser-hd-650",
                profileSource = HeadphoneProfileSource.AUTO,
            ),
            readHeadphoneCorrectionSettings(storage, catalog),
        )
    }

    @Test
    fun effectiveDspConfigPrefersHeadphoneCorrectionThenGraphicThenFlat() {
        val profile = catalog.byId.getValue("oratory1990-over-ear-sennheiser-hd-650")
        val graphic = EqualizerSettings(
            enabled = true,
            preset = "custom",
            gains = List(10) { 1.0 },
            preampDb = -2.0,
        )

        assertEquals(
            flatDspConfig,
            effectiveEqualizerDspConfig(
                EqualizerSettings(enabled = false),
                HeadphoneCorrectionSettings(),
                catalog,
            ),
        )

        assertEquals(
            EqualizerDspConfig(graphic.gains, graphic.preampDb),
            effectiveEqualizerDspConfig(
                graphic,
                HeadphoneCorrectionSettings(),
                catalog,
            ),
        )

        assertEquals(
            EqualizerDspConfig(profile.gains, profile.preampDb),
            effectiveEqualizerDspConfig(
                graphic,
                HeadphoneCorrectionSettings(
                    enabled = true,
                    profileId = profile.id,
                    profileSource = HeadphoneProfileSource.AUTO,
                ),
                catalog,
            ),
        )

        // Invalid/missing profile falls back to the graphic settings.
        assertEquals(
            EqualizerDspConfig(graphic.gains, graphic.preampDb),
            effectiveEqualizerDspConfig(
                graphic,
                HeadphoneCorrectionSettings(
                    enabled = true,
                    profileId = "missing",
                    profileSource = HeadphoneProfileSource.AUTO,
                ),
                catalog,
            ),
        )

        // Disabled equalizer with no correction is flat.
        assertEquals(
            flatDspConfig,
            effectiveEqualizerDspConfig(
                EqualizerSettings(enabled = false),
                HeadphoneCorrectionSettings(),
                catalog,
            ),
        )

        // Headphone correction still applies even if the graphic toggle is off.
        assertEquals(
            EqualizerDspConfig(profile.gains, profile.preampDb),
            effectiveEqualizerDspConfig(
                EqualizerSettings(enabled = false),
                HeadphoneCorrectionSettings(
                    enabled = true,
                    profileId = profile.id,
                    profileSource = HeadphoneProfileSource.AUTO,
                ),
                catalog,
            ),
        )
    }

    @Test
    fun autoMatchSelectsUniqueModelButNeverOverwritesManualChoice() {
        val output = AudioOutputDevice("addr", "WH-1000XM5")
        val base = defaultDeviceProfile()
        val auto = applyAutoHeadphoneMatch(base, output, catalog)
        assertEquals("oratory1990-over-ear-sony-wh-1000xm5", auto.headphone.profileId)
        assertEquals(HeadphoneProfileSource.AUTO, auto.headphone.profileSource)
        assertFalse(auto.headphone.enabled)

        val manual = base.copy(
            headphone = HeadphoneCorrectionSettings(
                enabled = false,
                profileId = "oratory1990-over-ear-sennheiser-hd-650",
                profileSource = HeadphoneProfileSource.MANUAL,
            ),
        )
        assertEquals(manual, applyAutoHeadphoneMatch(manual, output, catalog))

        val sameAuto = manual.copy(
            headphone = manual.headphone.copy(profileSource = HeadphoneProfileSource.AUTO),
        )
        assertEquals(
            "oratory1990-over-ear-sony-wh-1000xm5",
            applyAutoHeadphoneMatch(sameAuto, output, catalog).headphone.profileId,
        )
    }

    @Test
    fun concreteUnmatchedOutputClearsAutoSelectedProfile() {
        val withAuto = defaultDeviceProfile().copy(
            headphone = HeadphoneCorrectionSettings(
                enabled = true,
                profileId = "oratory1990-over-ear-sennheiser-hd-650",
                profileSource = HeadphoneProfileSource.AUTO,
            ),
        )
        val cleared = applyAutoHeadphoneMatch(
            withAuto,
            AudioOutputDevice(null, "MacBook Pro Speakers"),
            catalog,
        )
        assertNull(cleared.headphone.profileId)
        assertFalse(cleared.headphone.enabled)
        assertEquals(HeadphoneProfileSource.AUTO, cleared.headphone.profileSource)

        // Manual choice survives switching to an unmatched output.
        val manual = withAuto.copy(
            headphone = withAuto.headphone.copy(profileSource = HeadphoneProfileSource.MANUAL),
        )
        assertEquals(
            manual,
            applyAutoHeadphoneMatch(manual, AudioOutputDevice(null, "MacBook Pro Speakers"), catalog),
        )
    }
}
