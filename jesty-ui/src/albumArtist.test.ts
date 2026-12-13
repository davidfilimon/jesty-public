import { describe, expect, it } from 'vitest'
import type { Song } from './api'
import { resolveAlbumArtist } from './albumArtist'

let sequence = 0

function song(artist: string | null): Song {
  sequence += 1
  return {
    id: `song-${sequence}`,
    title: `Song ${sequence}`,
    artist,
    album: 'Album',
    filePath: `/music/${sequence}.mp3`,
    format: 'mp3',
    durationSeconds: 200,
    sizeBytes: 1024,
    modifiedAt: '2026-01-01T00:00:00Z',
    indexedAt: '2026-01-01T00:00:00Z',
  }
}

describe('resolveAlbumArtist', () => {
  it('keeps the artist that is on every track and drops a featured guest', () => {
    expect(resolveAlbumArtist([
      song('City Lights'),
      song('City Lights feat. Guest'),
      song('City Lights'),
    ])).toBe('City Lights')
  })

  it('names both artists of a split release', () => {
    expect(resolveAlbumArtist([
      song('Artist A'),
      song('Artist B'),
    ])).toBe('Artist A & Artist B')
  })

  it('keeps Various artists when no artist spans the album', () => {
    expect(resolveAlbumArtist([
      song('Artist A'),
      song('Artist B'),
      song('Artist C'),
    ])).toBe('Various artists')
  })

  it('preserves the original spelling of a multi-name band', () => {
    expect(resolveAlbumArtist([
      song('Earth, Wind & Fire'),
      song('Earth, Wind & Fire'),
    ])).toBe('Earth, Wind & Fire')
  })

  it('keeps the lead artist punctuation when a guest is on one track', () => {
    expect(resolveAlbumArtist([
      song('Tyler, The Creator feat. Guest'),
      song('Tyler, The Creator'),
    ])).toBe('Tyler, The Creator')
  })

  it('returns null when no track has an artist', () => {
    expect(resolveAlbumArtist([song(null), song('  ')])).toBeNull()
  })
})
