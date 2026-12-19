package com.jesty.android

import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class SearchIndexTest {
    @Test
    fun matchesArtistAndTitleWordsAcrossFields() {
        val songs = listOf(
            Song(id = "1", title = "X", artist = "J Balvin", album = "Vibras"),
            Song(id = "2", title = "X", artist = "Other Artist", album = "Other"),
            Song(id = "3", title = "Acasă", artist = "Smiley", album = "Acasă"),
        )
        val entries = buildSongSearchIndex(songs)

        assertTrue(matchesSongSearch(entries[0].haystack, searchTokens("j balvin x")))
        assertFalse(matchesSongSearch(entries[1].haystack, searchTokens("j balvin x")))
        assertTrue(matchesSongSearch(entries[2].haystack, searchTokens("smiley acasa")))
        assertTrue(matchesSongSearch(entries[2].haystack, searchTokens("acasa")))
        assertFalse(matchesSongSearch(entries[2].haystack, searchTokens("acasa other")))
    }
}
