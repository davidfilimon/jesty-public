package com.jesty.android

import java.text.Normalizer

/// Keystroke debounce shared by the search screens, short enough to feel instant
/// while still collapsing fast typing into one request.
const val SEARCH_DEBOUNCE_MS = 75L

const val SEARCH_CACHE_MAX_ENTRIES = 50
const val SEARCH_MAX_LIMIT = 50

private val searchKeyCombiningMarks = Regex("\\p{M}+")
private val searchKeyPunctuation = Regex("[^\\p{L}\\p{N}\\s]+")
private val searchKeyWhitespace = Regex("\\s+")

/// Mirrors the server's `jesty_search_normalize`: folds accents and case and
/// drops punctuation without expanding feature abbreviations, so cache keys and
/// prefix narrowing agree with what the server actually matched. Full-mode
/// local search keeps using [normalizeSearchText], which also treats
/// "feat"/"ft" as the same credit marker.
fun normalizeSearchKey(value: String): String =
    Normalizer.normalize(value, Normalizer.Form.NFD)
        .replace(searchKeyCombiningMarks, "")
        .lowercase()
        .replace(searchKeyPunctuation, "")
        .replace(searchKeyWhitespace, " ")
        .trim()

data class SearchCacheKey(
    val normalizedQuery: String,
    val likedOnly: Boolean = false,
    val limit: Int? = null,
)

/// Access-ordered LRU cache of unified search responses. Queries are normalized
/// so "Drake" and "drake " share one entry, and the whole cache is dropped when
/// the library version moves so stale rows never outlive a rescan.
class SearchCache(private val maxEntries: Int = SEARCH_CACHE_MAX_ENTRIES) {
    private val entries = object : LinkedHashMap<SearchCacheKey, UnifiedSearchResponse>(maxEntries, 0.75f, true) {
        override fun removeEldestEntry(
            eldest: MutableMap.MutableEntry<SearchCacheKey, UnifiedSearchResponse>?,
        ): Boolean = size > maxEntries
    }
    private var libraryVersion: String? = null

    fun keyFor(query: String, likedOnly: Boolean = false, limit: Int? = null): SearchCacheKey =
        SearchCacheKey(
            normalizedQuery = normalizeSearchKey(query),
            likedOnly = likedOnly,
            limit = limit?.coerceIn(1, SEARCH_MAX_LIMIT),
        )

    @Synchronized
    fun get(query: String, likedOnly: Boolean = false, limit: Int? = null): UnifiedSearchResponse? =
        entries[keyFor(query, likedOnly, limit)]

    @Synchronized
    fun put(
        query: String,
        response: UnifiedSearchResponse,
        likedOnly: Boolean = false,
        limit: Int? = null,
    ) {
        val key = keyFor(query, likedOnly, limit)
        if (key.normalizedQuery.isEmpty()) return
        entries[key] = response
    }

    /// Drops every entry only when the library version actually changed, so a
    /// background meta refresh with the same stamp keeps the cache warm.
    @Synchronized
    fun invalidateForVersion(version: String?) {
        if (version != libraryVersion) {
            entries.clear()
            libraryVersion = version
        }
    }

    @Synchronized
    fun clear() {
        entries.clear()
        libraryVersion = null
    }

    @Synchronized
    fun size(): Int = entries.size

    @Synchronized
    fun keys(): List<SearchCacheKey> = entries.keys.toList()
}

/// True when [next] only extends the previous query (e.g. "dra" -> "drak"), so
/// the displayed results can be filtered locally while the request is in flight.
fun isQueryPrefix(previous: String, next: String): Boolean {
    val before = normalizeSearchKey(previous)
    val after = normalizeSearchKey(next)
    return before.isNotEmpty() && after != before && after.startsWith(before)
}

/// Narrows an existing response to the stricter query. A category whose local
/// filter yields nothing keeps the previous rows instead of flashing an empty
/// state while the server answers (stale-while-revalidate). The response is
/// returned unchanged when no category narrowed.
fun narrowSearchResults(previous: UnifiedSearchResponse, query: String): UnifiedSearchResponse {
    val normalized = normalizeSearchKey(query)
    if (normalized.isEmpty()) return previous
    val tokens = normalized.split(' ')
    val songs = previous.songs.filter { song ->
        val haystack = normalizeSearchKey(
            listOfNotNull(song.title, song.artist, song.album).joinToString(" "),
        )
        tokens.all { haystack.contains(it) }
    }.ifEmpty { previous.songs }
    val artists = previous.artists.filter { normalizeSearchKey(it.name).contains(normalized) }
        .ifEmpty { previous.artists }
    val albums = previous.albums.filter { album ->
        normalizeSearchKey(album.name).contains(normalized) ||
            normalizeSearchKey(album.artist.orEmpty()).contains(normalized)
    }.ifEmpty { previous.albums }
    val accounts = previous.accounts.filter { normalizeSearchKey(it.username).contains(normalized) }
        .ifEmpty { previous.accounts }
    if (songs == previous.songs && artists == previous.artists &&
        albums == previous.albums && accounts == previous.accounts
    ) {
        return previous
    }
    val top = previous.topResult?.takeIf { result ->
        val haystack = normalizeSearchKey("${result.title} ${result.subtitle.orEmpty()}")
        tokens.all { haystack.contains(it) }
    }
    return previous.copy(
        query = query.trim(),
        topResult = top,
        songs = songs,
        artists = artists,
        albums = albums,
        accounts = accounts,
    )
}
