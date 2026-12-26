import { describe, expect, it } from 'vitest'
import {
  buildSongSearchRecord,
  buildSongSearchText,
  matchesSongSearch,
  normalizeSearchText,
  prepareSearchQuery,
  scoreSongSearch,
  searchTokens,
} from './songSearch'

describe('song search', () => {
  it('folds accents and ignores punctuation inside words', () => {
    expect(normalizeSearchText('Acasă')).toBe('acasa')
    expect(searchTokens('  J. Balvin — X! ')).toEqual(['j', 'balvin', 'x'])
    expect(normalizeSearchText("Wouldn't Stop")).toBe('wouldnt stop')
    expect(normalizeSearchText('Don’t, Stop!')).toBe('dont stop')
  })

  it('finds songs with apostrophes and punctuation when they are omitted', () => {
    const song = buildSongSearchText(["Wouldn't Stop", 'Guns N’ Roses', 'Hello, World!'])
    expect(matchesSongSearch(song, searchTokens('wouldnt stop'))).toBe(true)
    expect(matchesSongSearch(song, searchTokens('guns n roses'))).toBe(true)
    expect(matchesSongSearch(song, searchTokens('hello world'))).toBe(true)
  })

  it('matches artist and title words in any order', () => {
    const song = buildSongSearchText(['X', 'J Balvin', 'Album', 'mp3'])
    expect(matchesSongSearch(song, searchTokens('j balvin x'))).toBe(true)
    expect(matchesSongSearch(song, searchTokens('x balvin'))).toBe(true)
    expect(matchesSongSearch(song, searchTokens('j balvin y'))).toBe(false)
  })

  it('finds a song using its artist and a title without diacritics', () => {
    const song = buildSongSearchText(['Acasă', 'Smiley', 'Album'])
    expect(matchesSongSearch(song, searchTokens('smiley acasa'))).toBe(true)
    expect(matchesSongSearch(song, searchTokens('acasa'))).toBe(true)
    expect(matchesSongSearch(song, searchTokens('acasa alt artist'))).toBe(false)
  })

  it('keeps the same title apart by the artist name', () => {
    const first = buildSongSearchText(['X', 'J Balvin'])
    const second = buildSongSearchText(['X', 'Artist B'])
    expect(matchesSongSearch(first, searchTokens('j balvin x'))).toBe(true)
    expect(matchesSongSearch(second, searchTokens('j balvin x'))).toBe(false)
  })

  it('treats feat and ft as the same credit marker', () => {
    const song = buildSongSearchText(['Song', 'Smiley feat. Guest'])
    expect(matchesSongSearch(song, searchTokens('smiley ft guest'))).toBe(true)
    expect(matchesSongSearch(song, searchTokens('smiley featuring guest'))).toBe(true)
  })

  it('ranks exact title and prefix matches above partial matches', () => {
    const exact = buildSongSearchRecord({ title: 'X', artist: 'J Balvin' })
    const prefix = buildSongSearchRecord({ title: 'Xylophone', artist: 'J Balvin' })
    const query = prepareSearchQuery('x')
    expect(scoreSongSearch(exact, query)).toBeGreaterThan(scoreSongSearch(prefix, query))
  })
})
