import { describe, expect, it } from 'vitest'
import type { Song } from './api'
import {
  matchPlaylistSongs,
  normalizePlaylistText,
  parsePlaylistFile,
  playlistFileName,
  serializePlaylistFile,
} from './playlistFile'

const song = (id: string, title: string, artist: string | null): Song => ({
  id,
  title,
  artist,
  album: null,
  filePath: `/music/${id}.wav`,
  format: 'wav',
  durationSeconds: 60,
  sizeBytes: 1000,
  modifiedAt: '2026-12-01T12:00:00Z',
  indexedAt: '2026-12-01T12:00:00Z',
})

describe('portable playlist files', () => {
  it('writes the name and every song as plain JSON', () => {
    const text = serializePlaylistFile({
      name: 'Evening mix',
      songs: [song('song-1', 'First Train', 'City Lights')],
    })

    expect(JSON.parse(text)).toEqual({
      name: 'Evening mix',
      songs: [{ title: 'First Train', artist: 'City Lights', album: null }],
    })
  })

  it('builds a download name that keeps the playlist recognizable', () => {
    expect(playlistFileName('Evening mix — Vol. 2')).toBe('evening-mix-vol-2.jesty-playlist.json')
    expect(playlistFileName('   ')).toBe('playlist.jesty-playlist.json')
  })

  it('reads its own JSON back', () => {
    const file = parsePlaylistFile(JSON.stringify({
      name: 'Road trip',
      songs: [{ title: 'First Train', artist: 'City Lights' }, 'Quiet Orbit'],
    }))

    expect(file.name).toBe('Road trip')
    expect(file.songs).toEqual([
      { title: 'First Train', artist: 'City Lights', album: null },
      { title: 'Quiet Orbit', artist: null, album: null },
    ])
  })

  it('reads a plain-text file one song per line and uses the file name as the playlist name', () => {
    const file = parsePlaylistFile('City Lights - First Train\nQuiet Orbit\n', 'road-trip')

    expect(file.name).toBe('road-trip')
    expect(file.songs).toEqual([
      { title: 'First Train', artist: 'City Lights', album: null },
      { title: 'Quiet Orbit', artist: null, album: null },
    ])
  })

  it('reads an Exportify-style CSV and keeps quoted commas', () => {
    const csv = [
      '"Track URI","Track Name","Artist Name(s)","Album Name","Added At"',
      '"spotify:track:1","First Train","City Lights","Night Lines, Vol. 1","2026-01-01"',
      '"spotify:track:2","Quiet Orbit","Soft Circuits","","2026-01-02"',
    ].join('\n')

    expect(parsePlaylistFile(csv, 'road-trip')).toEqual({
      name: 'road-trip',
      songs: [
        { title: 'First Train', artist: 'City Lights', album: 'Night Lines, Vol. 1' },
        { title: 'Quiet Orbit', artist: 'Soft Circuits', album: null },
      ],
    })
  })

  it('reads a semicolon-separated CSV', () => {
    const file = parsePlaylistFile('Title;Artist\nFirst Train;City Lights\n', 'mix')

    expect(file.songs).toEqual([
      { title: 'First Train', artist: 'City Lights', album: null },
    ])
  })

  it('reads an M3U playlist and keeps its EXTINF titles and playlist name', () => {
    const m3u = [
      '#EXTM3U',
      '#PLAYLIST:Evening mix',
      '#EXTINF:123,City Lights - First Train',
      '/music/City Lights - First Train.mp3',
      '#EXTINF:-1,Quiet Orbit',
      '/music/Soft Circuits - Quiet Orbit.flac',
    ].join('\n')

    expect(parsePlaylistFile(m3u)).toEqual({
      name: 'Evening mix',
      songs: [
        { title: 'First Train', artist: 'City Lights', album: null },
        { title: 'Quiet Orbit', artist: 'Soft Circuits', album: null },
      ],
    })
  })

  it('reads a PLS playlist and falls back to the file name for a missing title', () => {
    const pls = [
      '[playlist]',
      'NumberOfEntries=2',
      'File1=/music/City Lights - First Train.mp3',
      'Title1=First Train',
      'Artist1=City Lights',
      'File2=/music/Soft Circuits - Quiet Orbit.flac',
      'Length2=200',
    ].join('\n')

    expect(parsePlaylistFile(pls, 'road-trip')).toEqual({
      name: 'road-trip',
      songs: [
        { title: 'First Train', artist: 'City Lights', album: null },
        { title: 'Quiet Orbit', artist: 'Soft Circuits', album: null },
      ],
    })
  })

  it('rejects an empty file and bad JSON', () => {
    expect(() => parsePlaylistFile('  ')).toThrow('The file is empty.')
    expect(() => parsePlaylistFile('{ "songs": [')).toThrow('The file is not valid JSON.')
    expect(() => parsePlaylistFile('{ "name": "x", "songs": [] }')).toThrow('does not list any songs')
  })

  it('matches ignoring case and accents and skips the songs this library lacks', () => {
    const library = [
      song('song-1', 'Café del Mar', 'Ólafur'),
      song('song-2', 'Quiet Orbit', 'Soft Circuits'),
    ]
    const file = parsePlaylistFile(JSON.stringify({
      name: 'Mix',
      songs: [
        { title: 'cafe del mar', artist: 'olafur' },
        { title: 'Missing Track', artist: 'Nobody' },
        { title: 'Quiet Orbit', artist: 'Soft Circuits' },
      ],
    }))

    const result = matchPlaylistSongs(file, library)

    expect(result.songs.map((entry) => entry.id)).toEqual(['song-1', 'song-2'])
    expect(result.missing).toHaveLength(1)
    expect(result.missing[0]?.title).toBe('Missing Track')
  })

  it('accepts "Title - Artist" lines as well as "Artist - Title"', () => {
    const library = [song('song-1', 'First Train', 'City Lights')]
    const file = parsePlaylistFile('First Train - City Lights')

    const result = matchPlaylistSongs(file, library)

    expect(result.songs.map((entry) => entry.id)).toEqual(['song-1'])
    expect(result.missing).toEqual([])
  })

  it('matches a title-only line when only one library song carries that title', () => {
    const library = [
      song('song-1', 'First Train', 'City Lights'),
      song('song-2', 'Quiet Orbit', 'Soft Circuits'),
    ]
    const file = parsePlaylistFile('quiet orbit')

    expect(matchPlaylistSongs(file, library).songs.map((entry) => entry.id)).toEqual(['song-2'])
  })

  it('normalizes punctuation and spacing', () => {
    expect(normalizePlaylistText('  Don’t Stop — Me! ')).toBe('don t stop me')
  })
})
