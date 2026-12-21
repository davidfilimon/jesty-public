package com.jesty.android

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class EqualizerSettingsTest {
    @Test
    fun startsDisabledOnFlatCurve() {
        val storage = MemoryStorage()
        val settings = readEqualizerSettings(storage)
        assertEquals(defaultEqualizerSettings, settings)
        assertFalse(settings.enabled)
        assertEquals("flat", settings.preset)
        assertEquals(EQ_BAND_FREQUENCIES.size, settings.gains.size)
        assertTrue(settings.gains.all { it == 0.0 })
        assertEquals(0.0, settings.preampDb, 0.0)
    }

    @Test
    fun exposesTenLabelledBandsAndValidPresets() {
        assertEquals(
            listOf(
                "Sub-bass", "Bass", "Upper bass", "Low mids", "Mids",
                "High mids", "Presence", "Clarity", "Brilliance", "Air",
            ),
            EQ_BANDS.map { it.label },
        )
        assertEquals(
            listOf(
                "31 Hz", "62 Hz", "125 Hz", "250 Hz", "500 Hz",
                "1 kHz", "2 kHz", "4 kHz", "8 kHz", "16 kHz",
            ),
            EQ_BANDS.map { it.frequencyLabel },
        )
        assertEquals(EQ_BAND_FREQUENCIES, EQ_BANDS.map { it.frequency })
        for (preset in equalizerPresets) {
            assertEquals(EQ_BAND_FREQUENCIES.size, preset.gains.size)
            assertTrue(preset.preampDb <= 0.0)
            assertTrue(preset.preampDb >= -12.0)
            assertEquals(preset, equalizerPresetById(preset.id))
        }
        assertNull(equalizerPresetById("missing"))
    }

    @Test
    fun builtInPresetDefinitionsMatchDesktop() {
        val expected = mapOf(
            "flat" to (listOf(0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0) to 0.0),
            "bassBoost" to (listOf(5.0, 4.0, 3.0, 1.5, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0) to -4.0),
            "bassCut" to (listOf(-4.0, -3.0, -2.0, -1.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0) to 0.0),
            "trebleBoost" to (listOf(0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 1.0, 2.0, 3.0, 4.0) to -3.0),
            "vocal" to (listOf(-2.0, -1.0, 0.0, 1.0, 3.0, 3.0, 2.0, 1.0, 0.0, 0.0) to -2.0),
            "rock" to (listOf(3.0, 2.5, 1.0, -1.0, -1.0, 0.5, 1.5, 2.5, 3.0, 3.0) to -3.0),
            "jazz" to (listOf(3.0, 2.0, 1.0, 2.0, -1.0, -1.0, 0.0, 1.0, 2.0, 3.0) to -3.0),
            "electronic" to (listOf(4.0, 3.0, 1.0, 0.0, -1.0, 1.0, 2.0, 3.0, 4.0, 4.0) to -4.0),
        )
        assertEquals(expected.keys, equalizerPresets.map { it.id }.toSet())
        for ((id, value) in expected) {
            val preset = equalizerPresetById(id)!!
            assertEquals(value.first, preset.gains)
            assertEquals(value.second, preset.preampDb, 0.0)
        }
    }

    @Test
    fun usesPresetDefinitionEvenWhenStoredGainsTamperedWith() {
        val storage = MemoryStorage()
        writeEqualizerSettings(
            storage,
            EqualizerSettings(
                enabled = true,
                preset = "rock",
                gains = List(10) { 12.0 },
                preampDb = 0.0,
            ),
        )
        val rock = equalizerPresetById("rock")!!
        assertEquals(
            EqualizerSettings(
                enabled = true,
                preset = "rock",
                gains = rock.gains,
                preampDb = rock.preampDb,
            ),
            readEqualizerSettings(storage),
        )
    }

    @Test
    fun clampsAndRoundsCustomBandsAndPreampIntoRange() {
        val settings = normalizeEqualizerSettings(
            enabled = true,
            preset = "custom",
            gains = listOf(99.0, -99.0, 1.26, -1.26, 0.3, -0.3, 4.75, -4.75, 3.0, -3.0),
            preampDb = 5.0,
        )
        assertEquals(
            EqualizerSettings(
                enabled = true,
                preset = "custom",
                gains = listOf(12.0, -12.0, 1.5, -1.5, 0.5, -0.5, 5.0, -5.0, 3.0, -3.0),
                preampDb = 0.0,
            ),
            settings,
        )
    }

    @Test
    fun keepsSavedCustomPresetReferenceAndCurve() {
        val settings = normalizeEqualizerSettings(
            enabled = true,
            preset = "custom:warm-1",
            gains = listOf(1.0, 2.0, 3.0, 4.0, 5.0, 6.0, 7.0, 8.0, 9.0, 10.0),
            preampDb = -2.0,
        )
        assertEquals(
            EqualizerSettings(
                enabled = true,
                preset = "custom:warm-1",
                gains = listOf(1.0, 2.0, 3.0, 4.0, 5.0, 6.0, 7.0, 8.0, 9.0, 10.0),
                preampDb = -2.0,
            ),
            settings,
        )
    }

    @Test
    fun repairsMalformedStorageAndMissingBandValues() {
        val storage = MemoryStorage()
        storage.putString(EQUALIZER_SETTINGS_KEY, "{not json")
        assertEquals(defaultEqualizerSettings, readEqualizerSettings(storage))

        storage.putString(
            EQUALIZER_SETTINGS_KEY,
            """{"enabled":true,"preset":"custom","gains":[2,"bad",null],"preampDb":-99}""",
        )
        assertEquals(
            EqualizerSettings(
                enabled = true,
                preset = "custom",
                gains = listOf(2.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0),
                preampDb = -12.0,
            ),
            readEqualizerSettings(storage),
        )
    }

    @Test
    fun formatsGainsAndMapsSliderFillsAroundCentre() {
        assertEquals("0 dB", formatEqualizerGain(0.0))
        assertEquals("+3 dB", formatEqualizerGain(3.0))
        assertEquals("-4.5 dB", formatEqualizerGain(-4.5))
        assertEquals(SliderFill(50.0, 50.0), bandFillPercent(0.0))
        assertEquals(SliderFill(50.0, 100.0), bandFillPercent(12.0))
        assertEquals(SliderFill(0.0, 50.0), bandFillPercent(-12.0))
        assertEquals(100.0, preampFillPercent(0.0), 0.0)
        assertEquals(0.0, preampFillPercent(-12.0), 0.0)
        assertEquals(50.0, preampFillPercent(-6.0), 0.0)
    }

    @Test
    fun customPresetsSaveNormallyAndReuseExistingName() {
        val storage = MemoryStorage()
        val id = saveCustomEqualizerPreset(storage, "  Warm  ", listOf(99.0, -99.0) + List(8) { 0.0 }, -4.0)
        assertEquals(
            listOf(
                CustomEqualizerPreset(
                    id = id!!,
                    name = "Warm",
                    gains = listOf(12.0, -12.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0),
                    preampDb = -4.0,
                ),
            ),
            readCustomEqualizerPresets(storage),
        )

        val updatedId = saveCustomEqualizerPreset(storage, "warm", List(10) { 2.0 }, 0.0)
        assertEquals(id, updatedId)
        assertEquals(
            listOf(
                CustomEqualizerPreset(
                    id = id,
                    name = "warm",
                    gains = List(10) { 2.0 },
                    preampDb = 0.0,
                ),
            ),
            readCustomEqualizerPresets(storage),
        )
        assertNull(saveCustomEqualizerPreset(storage, "   ", List(10) { 0.0 }, 0.0))
        assertNull(saveCustomEqualizerPreset(storage, "bass boost", List(10) { 0.0 }, 0.0))
        assertEquals(40, saveCustomEqualizerPreset(storage, "x".repeat(60), List(10) { 0.0 }, 0.0)?.let {
            readCustomEqualizerPresets(storage).first { preset -> preset.id == it }.name.length
        })
    }

    @Test
    fun deletesCustomPresetsAndRepairsMalformedStorage() {
        val storage = MemoryStorage()
        val first = saveCustomEqualizerPreset(storage, "Rock-ish", List(10) { 1.0 }, 0.0)!!
        val second = saveCustomEqualizerPreset(storage, "Vocal-ish", List(10) { -1.0 }, 0.0)!!
        deleteCustomEqualizerPreset(storage, first)
        assertEquals(listOf(second), readCustomEqualizerPresets(storage).map { it.id })

        storage.putString(
            CUSTOM_EQUALIZER_PRESETS_KEY,
            """[{"id":"bad"},{"id":"ok","name":"OK","gains":[1],"preampDb":5},{"id":"ok","name":"Duplicate","gains":[],"preampDb":0}]""",
        )
        assertEquals(
            listOf(
                CustomEqualizerPreset(
                    id = "ok",
                    name = "OK",
                    gains = listOf(1.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0),
                    preampDb = 0.0,
                ),
            ),
            readCustomEqualizerPresets(storage),
        )
        writeCustomEqualizerPresets(storage, listOf(CustomEqualizerPreset("x", "  ", emptyList(), 0.0)))
        assertTrue(readCustomEqualizerPresets(storage).isEmpty())
    }

    @Test
    fun convertsBetweenPresetIdsAndSelectValues() {
        assertEquals("custom:abc", customPresetValue("abc"))
        assertEquals("abc", customPresetIdFromValue("custom:abc"))
        assertNull(customPresetIdFromValue("bassBoost"))
        assertTrue(isBuiltInPresetName("bass boost"))
        assertFalse(isBuiltInPresetName("Warm"))
    }
}
