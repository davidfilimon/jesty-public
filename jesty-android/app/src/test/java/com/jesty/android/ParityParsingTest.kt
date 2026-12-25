package com.jesty.android

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class ParityParsingTest {
    @Test
    fun parsesJsonPlaylistAndMatchesLibrary() {
        val json = """
            {
              "name": "Road trip",
              "songs": [
                {"title": "Quiet Orbit", "artist": "Nova Lane", "album": "Night Drive"},
                {"title": "Café Blue", "artist": "Mira"},
                {"title": "Missing Song", "artist": "Nobody"}
              ]
            }
        """.trimIndent()
        val parsed = parsePlaylistFile(json, "fallback").getOrThrow()
        assertEquals("Road trip", parsed.name)
        assertEquals(3, parsed.songs.size)

        val library = listOf(
            Song(id = "1", title = "Quiet Orbit", artist = "Nova Lane", album = "Night Drive"),
            Song(id = "2", title = "Cafe Blue", artist = "Mira"),
            Song(id = "3", title = "Another Song", artist = "Nova Lane"),
        )
        val match = matchPlaylistFile(parsed, library)
        assertEquals(listOf("1", "2"), match.songs.map { it.id })
        assertEquals(1, match.missing.size)
    }

    @Test
    fun parsesM3uPlaylist() {
        val m3u = """
            #EXTM3U
            #PLAYLIST:Workout
            #EXTINF:123,Artist One - Song One
            /music/artist one - song one.mp3
            #EXTINF:200,Solo Title
            track.mp3
        """.trimIndent()
        val parsed = parsePlaylistFile(m3u, "fallback").getOrThrow()
        assertEquals("Workout", parsed.name)
        assertEquals(2, parsed.songs.size)
        assertEquals("Song One", parsed.songs[0].title)
        assertEquals("Artist One", parsed.songs[0].artist)
        assertEquals("Solo Title", parsed.songs[1].title)
    }

    @Test
    fun parsesCsvExport() {
        val csv = """
            Track Name,Artist Name,Album Name
            Quiet Orbit,Nova Lane,Night Drive
            "Blue, Skies",Mira,Midnight
        """.trimIndent()
        val parsed = parsePlaylistFile(csv, "Exportify").getOrThrow()
        assertEquals(2, parsed.songs.size)
        assertEquals("Blue, Skies", parsed.songs[1].title)
        assertEquals("Mira", parsed.songs[1].artist)
    }

    @Test
    fun parsesPlsPlaylist() {
        val pls = """
            [playlist]
            File1=song.mp3
            Title1=Song One
            Artist1=Band
            NumberOfEntries=1
        """.trimIndent()
        val parsed = parsePlaylistFile(pls, "List").getOrThrow()
        assertEquals(1, parsed.songs.size)
        assertEquals("Song One", parsed.songs[0].title)
        assertEquals("Band", parsed.songs[0].artist)
    }

    @Test
    fun parsesSyncedLyricsWithOffset() {
        val lrc = """
            [offset:500]
            [00:01.00]First line
            [00:03.50][00:05.00]<i>Second line</i>
        """.trimIndent()
        val lines = LyricsParser.parse(lrc)
        assertEquals(3, lines.size)
        assertEquals(1.5, lines[0].time, 0.001)
        assertEquals("First line", lines[0].text)
        assertEquals(4.0, lines[1].time, 0.001)
        assertEquals("Second line", lines[1].text)
    }

    @Test
    fun stripsFeaturedArtists() {
        assertEquals("Nova Lane", primaryArtistName("Nova Lane feat. Mira"))
        assertEquals("Nova Lane", primaryArtistName("Nova Lane, Mira"))
        assertEquals("Simon & Garfunkel", primaryArtistName("Simon & Garfunkel"))
    }

    @Test
    fun childrenOfTheCornKeepsCommaName() {
        assertEquals("Tyler, The Creator", primaryArtistName("Tyler, The Creator"))
        assertEquals("Earth, Wind & Fire", primaryArtistName("Earth, Wind & Fire"))
        assertEquals(
            "The Weeknd",
            primaryArtistName("The Weeknd, Travis Scott, Florence + The Machine"),
        )
    }

    @Test
    fun libraryAlbumGroupsLibrarySongs() {
        val song = Song(id = "1", title = "One", artist = "Band", album = "Record")
        val songs = listOf(
            song,
            Song(id = "2", title = "Two", artist = "Band", album = "Record"),
            Song(id = "3", title = "Three", artist = "Band", album = "Other"),
        )
        val album = albumFromLibrary(song, songs)!!
        assertEquals("Record", album.album)
        assertEquals(2, album.songs.size)
        assertEquals("Band", album.artist)
    }

    @Test
    fun updateVersionComparisonHandlesPrereleases() {
        assertTrue(GitHubUpdates.isNewer("v1.0.0", "1.0.0-rc.2"))
        assertTrue(GitHubUpdates.isNewer("v1.0.0-rc.2", "1.0.0-rc.1"))
        assertTrue(GitHubUpdates.isNewer("v1.0.1", "1.0.0"))
        assertTrue(GitHubUpdates.isNewer("v1.0.0-rc.10", "1.0.0-rc.2"))
        assertFalse(GitHubUpdates.isNewer("v1.0.0", "1.0.0"))
        assertFalse(GitHubUpdates.isNewer("v1.0.0-rc.1", "1.0.0-rc.2"))
        assertFalse(GitHubUpdates.isNewer("v1.0.0", "1.0"))
        assertFalse(GitHubUpdates.isNewer("v1.0.0", "1.0.1"))
    }

    @Test
    fun homeFiltersCountActiveControls() {
        assertTrue(HomeFilters().activeCount == 0)
        assertTrue(
            HomeFilters(
                preset = HomePreset.Fresh,
                hideRecent = true,
                genre = "Jazz",
            ).activeCount == 3
        )
    }
}
