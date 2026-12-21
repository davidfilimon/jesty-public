package com.jesty.android

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class HeadphoneCorrectionTest {
    private val catalog = loadTestHeadphoneCatalog()

    @Test
    fun startsWithoutSelectedProfileAndDisabled() {
        val storage = MemoryStorage()
        assertEquals(
            HeadphoneCorrectionSettings(),
            readHeadphoneCorrectionSettings(storage, catalog),
        )
    }

    @Test
    fun dropsUnknownProfilesAndNeverEnablesCorrectionWithoutOne() {
        val storage = MemoryStorage()
        storage.putString(
            HEADPHONE_CORRECTION_KEY,
            """{"enabled":true,"profileId":"missing-model","profileSource":"manual"}""",
        )
        assertEquals(
            HeadphoneCorrectionSettings(
                enabled = false,
                profileId = null,
                profileSource = HeadphoneProfileSource.MANUAL,
            ),
            readHeadphoneCorrectionSettings(storage, catalog),
        )
    }

    @Test
    fun roundTripsValidProfileAndSource() {
        val storage = MemoryStorage()
        val profile = catalog.profiles.first()
        writeHeadphoneCorrectionSettings(
            storage,
            HeadphoneCorrectionSettings(
                enabled = true,
                profileId = profile.id,
                profileSource = HeadphoneProfileSource.MANUAL,
            ),
            catalog,
        )
        assertEquals(
            HeadphoneCorrectionSettings(
                enabled = true,
                profileId = profile.id,
                profileSource = HeadphoneProfileSource.MANUAL,
            ),
            readHeadphoneCorrectionSettings(storage, catalog),
        )
    }

    @Test
    fun matchesBrandPrefixedAndBareBluetoothOutputNames() {
        assertEquals("Sony WH-1000XM5", catalog.findForDevice("Sony WH-1000XM5")?.name)
        assertEquals("Sony WH-1000XM5", catalog.findForDevice("WH-1000XM5")?.name)
        assertEquals("Sony WH-1000XM4", catalog.findForDevice("WH-1000XM4")?.name)
        assertEquals("Bose QuietComfort 45", catalog.findForDevice("Bose QuietComfort 45")?.name)
        assertEquals("Sennheiser HD 650", catalog.findForDevice("HD 650")?.name)
        assertEquals("Sennheiser HD 650", catalog.findForDevice("Sennheiser HD 650")?.name)
        assertEquals("Samsung Galaxy Buds2 Pro", catalog.findForDevice("Galaxy Buds2 Pro")?.name)
    }

    @Test
    fun distinguishesAirPodsGenerationsAndToleratesNickname() {
        assertEquals(
            "Apple AirPods Pro (1st generation)",
            catalog.findForDevice("AirPods Pro")?.name,
        )
        assertEquals("Apple AirPods Pro 2", catalog.findForDevice("AirPods Pro 2")?.name)
        assertEquals(
            "Apple AirPods Pro (1st generation)",
            catalog.findForDevice("David's AirPods Pro")?.name,
        )
        assertEquals(
            "Apple AirPods (3rd generation)",
            catalog.findForDevice("AirPods 3")?.name,
        )
        assertEquals("Apple AirPods Max", catalog.findForDevice("AirPods Max")?.name)
        assertEquals(
            "Sennheiser Momentum 4 Wireless",
            catalog.findForDevice("Momentum 4 Wireless")?.name,
        )
    }

    @Test
    fun doesNotForceMatchForGenericOutputs() {
        assertNull(catalog.findForDevice("MacBook Pro Speakers"))
        assertNull(catalog.findForDevice("USB Audio Device"))
        assertNull(catalog.findForDevice("External Headphones"))
        assertNull(catalog.findForDevice(""))
        assertNull(catalog.findForDevice("David's AirPods"))

        val ambiguous = catalog.matchForDevice("David's AirPods")
        assertNull(ambiguous.profile)
        assertEquals(
            listOf(
                "Apple AirPods (1st generation)",
                "Apple AirPods (2nd generation)",
                "Apple AirPods (3rd generation)",
            ),
            ambiguous.candidates.map { it.name },
        )
    }

    @Test
    fun tokenizationHandlesDiacriticsPossessivesOrdinalsAndSuffixes() {
        assertEquals(listOf("sennheiser", "hd", "650"), tokenizeHeadphoneText("Sennheiser HD 650"))
        assertEquals(listOf("wh", "1000", "xm", "5"), tokenizeHeadphoneText("WH-1000XM5"))
        assertEquals(listOf("airpods", "3"), tokenizeHeadphoneText("AirPods (3rd generation)"))
        assertEquals(listOf("david", "airpods"), tokenizeHeadphoneText("David's AirPods"))
        assertEquals(listOf("beyerdynamic"), tokenizeHeadphoneText("Beyerdynamic"))
        assertEquals(listOf("sennheiser"), tokenizeHeadphoneText("Sennheiser Wireless Bluetooth"))
    }

    @Test
    fun searchesByCompactModelTextAndReturnsWholeListWhenEmpty() {
        assertEquals(catalog.profiles.size, catalog.filter("").size)
        assertTrue(catalog.filter("hd650").any { it.name == "Sennheiser HD 650" })
        assertTrue(catalog.filter("wh1000xm5").any { it.name == "Sony WH-1000XM5" })
        assertTrue(catalog.filter("airpods pro 2").any { it.name == "Apple AirPods Pro 2" })
        assertTrue(catalog.filter("airpods 2nd").any { it.name == "Apple AirPods (2nd generation)" })
        assertTrue(catalog.filter("no-such-headphone").isEmpty())
    }

    @Test
    fun loadsTheBundledProfileSet() {
        assertEquals(741, catalog.profiles.size)
        assertFalse(catalog.profiles.any { it.gains.size != EQ_BAND_FREQUENCIES.size })
        assertEquals(catalog.profiles.size, catalog.byId.size)
    }
}
