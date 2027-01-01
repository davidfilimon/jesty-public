package com.jesty.android

/// Keystroke debounce shared by the search screens, short enough to feel instant
/// while still collapsing fast typing into one request.
const val SEARCH_DEBOUNCE_MS = 75L

const val SEARCH_CACHE_MAX_ENTRIES = 50
const val SEARCH_MAX_LIMIT = 50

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
            normalizedQuery = normalizeSearchText(query),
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
    val before = normalizeSearchText(previous)
    val after = normalizeSearchText(next)
    return before.isNotEmpty() && after.startsWith(before)
}

/// Narrows an existing response to the stricter query. Returns [previous]
/// unchanged when the local filter yields nothing, keeping stale results on
/// screen until the server answers (stale-while-revalidate).
fun narrowSearchResults(previous: UnifiedSearchResponse, query: String): UnifiedSearchResponse {
    val prepared = prepareSearchQuery(query)
    if (prepared.isEmpty) return previous
    val songs = previous.songs.filter { song ->
        matchesSongSearch(searchTextForSong(song, broad = false), prepared.tokens)
    }
    val accounts = previous.accounts.filter { matchesFolded(it.username, prepared.normalized) }
    val artists = previous.artists.filter { matchesFolded(it.name, prepared.normalized) }
    val albums = previous.albums.filter { matchesFolded(it.name, prepared.normalized) }
    val top = previous.topResult?.takeIf { result ->
        matchesSongSearch(
            normalizeSearchText("${result.title} ${result.subtitle.orEmpty()}"),
            prepared.tokens,
        )
    }
    if (songs.isEmpty() && artists.isEmpty() && albums.isEmpty() && accounts.isEmpty()) {
        return previous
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

private fun matchesFolded(value: String, needle: String): Boolean {
    if (needle.isEmpty()) return true
    return normalizeSearchText(value).contains(needle)
}
