package com.jesty.android

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class SearchCacheTest {
    private fun response(vararg songs: Song): UnifiedSearchResponse =
        UnifiedSearchResponse(query = "x", songs = songs.toList())

    @Test
    fun cachesNormalizedQueriesAndHonorsLruOrder() {
        val cache = SearchCache(maxEntries = 3)
        val a = response(Song(id = "1", title = "A"))
        val b = response(Song(id = "2", title = "B"))
        val c = response(Song(id = "3", title = "C"))
        val d = response(Song(id = "4", title = "D"))
        cache.put("Drake", a)
        cache.put("kendrick", b)
        cache.put("rihanna", c)

        // Normalized key hits the same entry.
        assertEquals(a, cache.get(" drake "))

        // Accessing "kendrick" leaves "rihanna" as the least recently used entry.
        assertEquals(b, cache.get("Kendrick"))
        cache.put("tyler", d)
        assertEquals(3, cache.size())
        assertNull(cache.get("rihanna"))
        assertNotNull(cache.get("drake"))
        assertNotNull(cache.get("kendrick"))
        assertNotNull(cache.get("tyler"))
    }

    @Test
    fun separatesLikedOnlyAndLimitKeys() {
        val cache = SearchCache(maxEntries = 5)
        val all = response(Song(id = "1", title = "A"))
        val liked = response(Song(id = "2", title = "B"))
        val limited = response(Song(id = "3", title = "C"))
        cache.put("a", all)
        cache.put("a", liked, likedOnly = true)
        cache.put("a", limited, limit = 50)
        assertEquals(all, cache.get("a"))
        assertEquals(liked, cache.get("a", likedOnly = true))
        assertEquals(limited, cache.get("a", limit = 50))
        assertEquals(3, cache.size())
    }

    @Test
    fun invalidatesOnlyWhenLibraryVersionChanges() {
        val cache = SearchCache(maxEntries = 5)
        cache.invalidateForVersion("v1")
        cache.put("drake", response(Song(id = "1", title = "One")))
        cache.invalidateForVersion("v1")
        assertNotNull(cache.get("drake"))

        cache.invalidateForVersion("v2")
        assertNull(cache.get("drake"))
        assertEquals(0, cache.size())
    }

    @Test
    fun detectsPrefixExtensions() {
        assertTrue(isQueryPrefix("dra", "drak"))
        assertTrue(isQueryPrefix("Dra", "drake "))
        assertFalse(isQueryPrefix("drake", "drake"))
        assertFalse(isQueryPrefix("drake ", "DRAKE"))
        assertFalse(isQueryPrefix("drake", "drak"))
        assertFalse(isQueryPrefix("", "drak"))
        assertFalse(isQueryPrefix("drak", "kendrick"))
    }

    @Test
    fun keepsFeatureAbbreviationsDistinctInCacheKeys() {
        val cache = SearchCache(maxEntries = 5)
        val feat = response(Song(id = "1", title = "Feat"))
        val ft = response(Song(id = "2", title = "Ft"))
        val featuring = response(Song(id = "3", title = "Featuring"))
        cache.put("feat", feat)
        cache.put("ft", ft)
        cache.put("featuring", featuring)
        assertEquals(feat, cache.get("feat"))
        assertEquals(ft, cache.get("ft"))
        assertEquals(featuring, cache.get("featuring"))
        assertEquals(3, cache.size())
        assertEquals(
            3,
            setOf(cache.keyFor("feat"), cache.keyFor("ft"), cache.keyFor("featuring")).size,
        )
    }

    @Test
    fun normalizesPunctuationAndDiacriticsToTheSameKey() {
        val cache = SearchCache(maxEntries = 5)
        val key = cache.keyFor("Beyoncé, Part 2!")
        assertEquals("beyonce part 2", key.normalizedQuery)
        assertEquals(cache.keyFor("beyonce part 2"), key)
        assertEquals(cache.keyFor("drake"), cache.keyFor(" D.R.A.K.E. "))
    }

    @Test
    fun narrowsSongsArtistsAlbumsAndAccounts() {
        val previous = UnifiedSearchResponse(
            query = "dra",
            songs = listOf(
                Song(id = "1", title = "Hotline Bling", artist = "Drake"),
                Song(id = "2", title = "Still D.R.E.", artist = "Dr. Dre"),
            ),
            artists = listOf(
                ArtistSearchResult(name = "Drake", songCount = 10),
                ArtistSearchResult(name = "Dr. Dre", songCount = 5),
            ),
            albums = listOf(
                AlbumSearchResult(name = "Drake Views", artist = "Drake"),
                AlbumSearchResult(name = "2001", artist = "Dr. Dre"),
            ),
            accounts = listOf(
                UserSearchResult(userId = "u1", username = "drakefan"),
                UserSearchResult(userId = "u2", username = "other"),
            ),
        )
        val narrowed = narrowSearchResults(previous, "drak")
        assertEquals(listOf("1"), narrowed.songs.map { it.id })
        assertEquals(listOf("Drake"), narrowed.artists.map { it.name })
        assertEquals(listOf("Drake Views"), narrowed.albums.map { it.name })
        assertEquals(listOf("u1"), narrowed.accounts.map { it.userId })
        assertEquals("drak", narrowed.query)
    }

    @Test
    fun keepsPreviousResultsWhenNarrowingFindsNothing() {
        val previous = UnifiedSearchResponse(
            songs = listOf(Song(id = "1", title = "Hotline Bling", artist = "Drake")),
            artists = listOf(ArtistSearchResult(name = "Drake", songCount = 1)),
        )
        val narrowed = narrowSearchResults(previous, "drakzzz")
        assertEquals(previous, narrowed)
    }

    @Test
    fun keepsCategoriesWhoseLocalFilterIsEmpty() {
        val previous = UnifiedSearchResponse(
            query = "dra",
            songs = listOf(
                Song(id = "1", title = "Hotline Bling", artist = "Drake"),
                Song(id = "2", title = "Still D.R.E.", artist = "Dr. Dre"),
            ),
            artists = listOf(ArtistSearchResult(name = "Other Artist", songCount = 1)),
            albums = listOf(AlbumSearchResult(name = "Unrelated Album", artist = "Nobody")),
            accounts = listOf(UserSearchResult(userId = "u1", username = "other")),
        )
        val narrowed = narrowSearchResults(previous, "drak")
        assertEquals(listOf("1"), narrowed.songs.map { it.id })
        assertEquals(previous.artists, narrowed.artists)
        assertEquals(previous.albums, narrowed.albums)
        assertEquals(previous.accounts, narrowed.accounts)
    }

    @Test
    fun narrowsOnTheLiteralFeatureToken() {
        val previous = UnifiedSearchResponse(
            songs = listOf(
                Song(id = "1", title = "Song (feat. Drake)", artist = "Drake"),
                Song(id = "2", title = "Soft Spot", artist = "Drake"),
            ),
        )
        val narrowed = narrowSearchResults(previous, "ft")
        assertEquals(listOf("2"), narrowed.songs.map { it.id })
    }

    @Test
    fun parsesUnifiedSearchResponseFromServerJson() {
        val json = """
            {
              "query": "kendrick",
              "topResult": {
                "kind": "song",
                "title": "Humble",
                "subtitle": "Kendrick Lamar",
                "songId": "11111111-1111-1111-1111-111111111111",
                "artistName": null,
                "userId": null
              },
              "songs": [
                {"id": "11111111-1111-1111-1111-111111111111", "title": "Humble", "artist": "Kendrick Lamar"}
              ],
              "hasMoreSongs": true,
              "artists": [
                {
                  "name": "Kendrick Lamar",
                  "songCount": 3,
                  "coverSongId": null,
                  "pictureUrl": null,
                  "popularity": 12345
                }
              ],
              "albums": [
                {
                  "name": "DAMN.",
                  "artist": "Kendrick Lamar",
                  "songCount": 3,
                  "coverSongId": null,
                  "popularity": 123
                }
              ],
              "accounts": [
                {
                  "userId": "22222222-2222-2222-2222-222222222222",
                  "username": "kdot",
                  "role": "user",
                  "hasAvatar": false,
                  "isOnline": true
                }
              ]
            }
        """.trimIndent()
        val parsed = JestyJson.decodeFromString<UnifiedSearchResponse>(json)
        assertEquals("kendrick", parsed.query)
        assertEquals("Humble", parsed.topResult?.title)
        assertEquals(1, parsed.songs.size)
        assertTrue(parsed.hasMoreSongs)
        assertEquals("Kendrick Lamar", parsed.artists.single().name)
        assertEquals(12345L, parsed.artists.single().popularity)
        assertEquals("DAMN.", parsed.albums.single().name)
        assertEquals("kdot", parsed.accounts.single().username)
    }
}
