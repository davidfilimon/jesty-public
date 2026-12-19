import { describe, expect, it } from 'vitest'
import {
  buildSongSearchText,
  matchesSongSearch,
  normalizeSearchText,
  searchTokens,
} from './songSearch'

describe('song search', () => {
  it('folds accents and punctuation', () => {
    expect(normalizeSearchText('Acasă')).toBe('acasa')
    expect(searchTokens('  J. Balvin — X! ')).toEqual(['j', 'balvin', 'x'])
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
})
