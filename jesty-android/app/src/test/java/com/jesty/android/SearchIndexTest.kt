package com.jesty.android

import org.junit.Assert.assertEquals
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

    @Test
    fun ignoresApostrophesAndPunctuationInQueries() {
        val entries = buildSongSearchIndex(
            listOf(
                Song(id = "1", title = "Wouldn't Stop", artist = "Guns N' Roses", album = "Hello, World!"),
            ),
        )
        val haystack = entries.first().haystack

        assertTrue(matchesSongSearch(haystack, searchTokens("wouldnt stop")))
        assertTrue(matchesSongSearch(haystack, searchTokens("guns n roses")))
        assertTrue(matchesSongSearch(haystack, searchTokens("hello world")))
        assertEquals("wouldnt stop", normalizeSearchText("Wouldn't Stop"))
    }

    @Test
    fun ranksExactTitleAbovePrefixAndAcceptsFeatOrFt() {
        val exact = buildSongSearchIndex(listOf(Song(id = "1", title = "X", artist = "J Balvin"))).first()
        val prefix = buildSongSearchIndex(listOf(Song(id = "2", title = "Xylophone", artist = "J Balvin"))).first()
        val query = prepareSearchQuery("x")
        assertTrue(scoreSongSearch(exact, query) > scoreSongSearch(prefix, query))

        val credit = buildSongSearchIndex(listOf(Song(id = "3", title = "Song", artist = "Smiley feat. Guest"))).first()
        assertTrue(matchesSongSearch(credit.haystack, searchTokens("smiley ft guest")))
        assertTrue(matchesSongSearch(credit.haystack, searchTokens("smiley featuring guest")))
    }
}
