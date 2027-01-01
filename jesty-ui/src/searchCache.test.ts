import { describe, expect, it } from 'vitest'
import type { UnifiedSearchResponse } from './api'
import {
  SEARCH_CACHE_LIMIT,
  SearchCache,
  emptySearchResponse,
  isPrefixExtension,
  narrowSearchResponse,
  searchCacheKey,
} from './searchCache'

function responseWith(
  songs: string[],
  accounts: string[] = [],
  artists: string[] = [],
): UnifiedSearchResponse {
  return {
    ...emptySearchResponse('test'),
    songs: songs.map((title, index) => ({
      id: `song-${index}`,
      title,
      artist: 'City Lights',
      album: 'Weekend Synth',
      filePath: `/music/${index}.wav`,
      format: 'wav',
      durationSeconds: 60,
      sizeBytes: 1000,
      modifiedAt: '2026-12-01T12:00:00Z',
      indexedAt: '2026-12-02T12:00:00Z',
    })),
    accounts: accounts.map((username, index) => ({
      userId: `user-${index}`,
      username,
      role: 'user' as const,
      hasAvatar: false,
      isOnline: false,
    })),
    artists: artists.map((name, index) => ({
      name,
      songCount: 1,
      coverSongId: `song-${index}`,
      pictureUrl: null,
      popularity: 0,
    })),
  }
}

describe('search cache', () => {
  it('normalizes the key and keeps liked searches apart', () => {
    expect(searchCacheKey('  DraKé ', false)).toBe('drake\u00010')
    expect(searchCacheKey('Drake!', false)).toBe(searchCacheKey('drake', false))
    expect(searchCacheKey('drake', true)).toBe('drake\u00011')
  })

  it('keeps feature abbreviations apart the way the server does', () => {
    const feat = searchCacheKey('feat', false)
    const ft = searchCacheKey('ft', false)
    const featuring = searchCacheKey('featuring', false)
    expect(new Set([feat, ft, featuring]).size).toBe(3)
    expect(isPrefixExtension('feat', 'featu')).toBe(true)
    expect(isPrefixExtension('ft', 'feat')).toBe(false)
  })

  it('narrows on the literal feature token instead of expanding it', () => {
    const previous = responseWith(['Feat Song', 'Ft Song', 'Featuring Song'])
    const narrowed = narrowSearchResponse(previous, 'feat')
    expect(narrowed.songs.map((song) => song.title)).toEqual(['Feat Song', 'Featuring Song'])
  })

  it('evicts the least recently used entry past 50 searches', () => {
    const cache = new SearchCache()
    for (let index = 0; index < SEARCH_CACHE_LIMIT; index += 1) {
      cache.set(`q${index}`, false, responseWith([`Song ${index}`]))
    }
    expect(cache.size).toBe(SEARCH_CACHE_LIMIT)

    // Reading an entry makes it recent, so the second oldest is evicted next.
    expect(cache.get('q0', false)).not.toBeNull()
    cache.set('overflow', false, responseWith(['Song']))

    expect(cache.size).toBe(SEARCH_CACHE_LIMIT)
    expect(cache.get('q0', false)).not.toBeNull()
    expect(cache.get('q1', false)).toBeNull()
    expect(cache.get('overflow', false)).not.toBeNull()
  })

  it('clears cached entries when the library version changes or offline toggles', () => {
    const cache = new SearchCache()
    cache.syncScope('v1', false)
    cache.set('drake', false, responseWith(['Drake Song']))

    cache.syncScope('v1', false)
    expect(cache.get('drake', false)).not.toBeNull()

    cache.syncScope('v2', false)
    expect(cache.get('drake', false)).toBeNull()

    cache.set('drake', false, responseWith(['Drake Song']))
    cache.syncScope('v2', true)
    expect(cache.get('drake', false)).toBeNull()

    cache.set('drake', false, responseWith(['Drake Song']))
    expect(cache.syncScope('v2', true, 1)).toBe(true)
    expect(cache.get('drake', false)).toBeNull()
    cache.set('drake', false, responseWith(['Drake Song']))
    expect(cache.syncScope('v2', true, 1)).toBe(false)
    expect(cache.get('drake', false)).not.toBeNull()
  })

  it('narrows songs, artists and accounts to a longer prefix query', () => {
    const previous = responseWith(
      ['Drakeford Nights', 'Drake - Best Of', 'Other Song', 'City Weekend'],
      ['drakefan', 'maria'],
      ['Drake', 'Drake & Friends', 'City Lights'],
    )
    expect(isPrefixExtension('dra', 'drak')).toBe(true)
    expect(isPrefixExtension('drak', 'dra')).toBe(false)
    expect(isPrefixExtension('dra', 'other')).toBe(false)

    const narrowed = narrowSearchResponse(previous, 'drake')
    expect(narrowed.songs.map((song) => song.title)).toEqual([
      'Drakeford Nights',
      'Drake - Best Of',
    ])
    expect(narrowed.artists.map((artist) => artist.name)).toEqual(['Drake', 'Drake & Friends'])
    expect(narrowed.accounts.map((account) => account.username)).toEqual(['drakefan'])

    // Matching every token across artist and album keeps the song.
    const multiToken = narrowSearchResponse(
      {
        ...emptySearchResponse('city weekend'),
        songs: [
          { ...previous.songs[0]!, title: 'City Weekend', artist: 'City Lights', album: 'Weekend Synth' },
          { ...previous.songs[0]!, id: 'song-other', title: 'Other Song', artist: 'Nobody', album: 'Nothing' },
        ],
      },
      'city weekend',
    )
    expect(multiToken.songs.map((song) => song.title)).toEqual(['City Weekend'])
  })

  it('keeps the previous rows for a category when narrowing finds nothing', () => {
    const previous = responseWith(['Drakeford Nights'], ['drakefan'], ['Drake'])
    const narrowed = narrowSearchResponse(previous, 'drakez')

    expect(narrowed.songs).toEqual(previous.songs)
    expect(narrowed.artists).toEqual(previous.artists)
    expect(narrowed.accounts).toEqual(previous.accounts)
  })
})
