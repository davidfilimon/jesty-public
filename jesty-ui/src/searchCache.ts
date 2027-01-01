import type { UnifiedSearchResponse } from './api'
import { normalizeSearchText } from './songSearch'

export const SEARCH_CACHE_LIMIT = 50
export const SEARCH_DEBOUNCE_MS = 75

export function searchCacheKey(query: string, likedOnly = false): string {
  return `${normalizeSearchText(query)}\u0001${likedOnly ? '1' : '0'}`
}

export function emptySearchResponse(query = ''): UnifiedSearchResponse {
  return {
    query,
    topResult: null,
    songs: [],
    hasMoreSongs: false,
    artists: [],
    albums: [],
    accounts: [],
  }
}

export function normalizeSearchResponse(
  value: Partial<UnifiedSearchResponse> | null | undefined,
  query = '',
): UnifiedSearchResponse {
  const empty = emptySearchResponse(query)
  if (!value) return empty
  return {
    query: typeof value.query === 'string' ? value.query : query,
    topResult: value.topResult ?? null,
    songs: Array.isArray(value.songs) ? value.songs : [],
    hasMoreSongs: value.hasMoreSongs === true,
    artists: Array.isArray(value.artists) ? value.artists : [],
    albums: Array.isArray(value.albums) ? value.albums : [],
    accounts: Array.isArray(value.accounts) ? value.accounts : [],
  }
}

/**
 * True when the new query extends the previous one, so the previous response
 * can be filtered locally while the server request is in flight.
 */
export function isPrefixExtension(previousQuery: string, nextQuery: string): boolean {
  const previous = normalizeSearchText(previousQuery)
  const next = normalizeSearchText(nextQuery)
  return previous.length > 0
    && next.length > previous.length
    && next.startsWith(previous)
}

/**
 * A narrower query can only return a subset of the previous categories, so
 * filtering locally is safe. An empty category keeps the previous rows instead
 * of flashing an empty state while the real response is on its way.
 */
export function narrowSearchResponse(
  previous: UnifiedSearchResponse,
  query: string,
): UnifiedSearchResponse {
  const normalized = normalizeSearchText(query)
  const tokens = normalized ? normalized.split(' ') : []
  const songs = tokens.length === 0
    ? previous.songs
    : previous.songs.filter((song) => {
      const haystack = [
        normalizeSearchText(song.title),
        normalizeSearchText(song.artist ?? ''),
        normalizeSearchText(song.album ?? ''),
      ].join(' ')
      return tokens.every((token) => haystack.includes(token))
    })
  const artists = normalized
    ? previous.artists.filter((artist) => normalizeSearchText(artist.name).includes(normalized))
    : previous.artists
  const albums = normalized
    ? previous.albums.filter((album) => (
      normalizeSearchText(album.name).includes(normalized)
      || normalizeSearchText(album.artist ?? '').includes(normalized)
    ))
    : previous.albums
  const accounts = normalized
    ? previous.accounts.filter((account) => (
      normalizeSearchText(account.username).includes(normalized)
    ))
    : previous.accounts
  return {
    ...previous,
    query,
    songs: songs.length > 0 ? songs : previous.songs,
    artists: artists.length > 0 ? artists : previous.artists,
    albums: albums.length > 0 ? albums : previous.albums,
    accounts: accounts.length > 0 ? accounts : previous.accounts,
  }
}

export class SearchCache {
  private entries = new Map<string, UnifiedSearchResponse>()
  private libraryVersion: string | null = null
  private offline: boolean | null = null

  /** Drops cached results when the library version changes or offline mode toggles. */
  syncScope(libraryVersion: string, offline: boolean): boolean {
    if (this.libraryVersion === libraryVersion && this.offline === offline) return false
    this.libraryVersion = libraryVersion
    this.offline = offline
    this.entries.clear()
    return true
  }

  get(query: string, likedOnly = false): UnifiedSearchResponse | null {
    const key = searchCacheKey(query, likedOnly)
    const value = this.entries.get(key)
    if (!value) return null
    // Re-insert so the most recently read entry is evicted last.
    this.entries.delete(key)
    this.entries.set(key, value)
    return value
  }

  set(query: string, likedOnly: boolean, response: UnifiedSearchResponse): void {
    const key = searchCacheKey(query, likedOnly)
    this.entries.delete(key)
    this.entries.set(key, response)
    while (this.entries.size > SEARCH_CACHE_LIMIT) {
      const oldest = this.entries.keys().next().value
      if (oldest === undefined) break
      this.entries.delete(oldest)
    }
  }

  clear(): void {
    this.entries.clear()
  }

  get size(): number {
    return this.entries.size
  }
}
