package com.jesty.android

import org.junit.Assert.assertEquals
import org.junit.Test

class ServerAddressTest {
    @Test
    fun addsHttpSchemeToBareAddresses() {
        assertEquals("http://192.168.1.10:5080", normalizeServerAddress("192.168.1.10:5080"))
        assertEquals("http://jesty.local", normalizeServerAddress("  jesty.local/  "))
        assertEquals("http://home.example.com:5080", normalizeServerAddress("home.example.com:5080"))
    }

    @Test
    fun keepsExistingSchemes() {
        assertEquals("https://music.example.com", normalizeServerAddress("https://music.example.com/"))
        assertEquals("http://127.0.0.1:5080", normalizeServerAddress("http://127.0.0.1:5080"))
        assertEquals("", normalizeServerAddress("   "))
    }
}
