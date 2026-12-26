package com.jesty.android

import org.junit.Assert.assertEquals
import org.junit.Test

class UiFormattingTest {
    @Test
    fun formatsCompactCountsAndPromotesRoundedUnits() {
        assertEquals("850", formatCompactCount(850))
        assertEquals("9.5K", formatCompactCount(9_500))
        assertEquals("912K", formatCompactCount(912_345))
        assertEquals("1.2M", formatCompactCount(1_234_567))
        assertEquals("1M", formatCompactCount(999_700))
        assertEquals("1B", formatCompactCount(999_700_000))
    }
}
